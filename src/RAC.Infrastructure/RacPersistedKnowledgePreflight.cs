using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Internal consultative diagnostic for an already-authenticated RacSession owner.
// No endpoint or permission grant. Existing collective records have no per-source ACL,
// authenticated reviewer evidence, abstract-specific rights or embedding receipt.
internal sealed class RacPersistedKnowledgePreflight(IDbContextFactory<RacDbContext> factory)
{
    private const int MaximumLicenseRows=16;
    private const string Cc0="https://creativecommons.org/publicdomain/zero/1.0/";
    internal sealed record Result(string SourceKind,string RecordedReviewState,string LicenseMetadataState,
        IReadOnlyList<string> Blockers)
    {
        public bool ScopeVerified=>false;
        public bool LicenseVerified=>false;
        public bool ReviewerIdentityVerified=>false;
        public bool CanPersistEmbedding=>false;
        public bool CanRetrieve=>false;
        public bool TradingAuthorized=>false;
    }

    internal async Task<Result> InspectAsync(ClaimsPrincipal authenticatedOwner,Guid memoryId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(authenticatedOwner);
        if(memoryId==Guid.Empty)throw new ArgumentException("Invalid collective memory identity.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var now=DateTimeOffset.UtcNow;
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,now,ct);

        var blockers=new List<string>
        {
            "SCOPE_ACL_REQUIRED","ABSTRACT_RIGHTS_REQUIRED","AUTHENTICATED_REVIEW_REQUIRED","EMBEDDING_RECEIPT_REQUIRED"
        };
        string kind="UNAVAILABLE", recordedReview="UNAVAILABLE", license="UNAVAILABLE";
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
        if(memory is null||origin is null||origin.MemoryId!=memoryId||origin.RegisteredUtc>now||
            origin.SourceUtc>origin.RegisteredUtc||origin.SourceUtc==default||origin.RegisteredUtc==default)
        {
            blockers.Add("SOURCE_METADATA_UNAVAILABLE");
        }
        else
        {
            kind=origin.SourceType;
            // The canonical history reader materializes existing review identifiers but
            // never returns them to this consumer. Bound its input first in the same tx.
            var reviewCount=await db.CollectiveMemoryReviews.AsNoTracking()
                .Where(x=>x.MemoryId==memoryId).Take(4).CountAsync(ct);
            if(reviewCount>3)
                recordedReview="INVALID_REVIEW";
            else
            {
                var history=await RacCollectiveMemoryHistoryReader.ReadWithinTransactionAsync(db,memory,ct);
                recordedReview=history.Reviews.Any(r=>r.RecordedUtc<memory.CreatedUtc||r.RecordedUtc>now)
                    ?"INVALID_REVIEW":history.RecordedState;
            }
            if(recordedReview!="REVIEW_COMPLETE")blockers.Add("RECORDED_COUNCIL_NOT_COMPLETE");

            if(kind=="KNOWLEDGE" && origin.PublicationDoi is {Length:>0 and <=255} doi)
                license=await InspectLicenseAsync(db,doi,origin.SourceUtc,now,ct);
            else
                license=kind=="QUANTITATIVE_EXECUTION"?"NOT_ABSTRACT_LICENSE_EVIDENCE":"LICENSE_METADATA_REJECTED";
            if(license!="DECLARED_CC0_METADATA")blockers.Add("LICENSE_METADATA_NOT_CANDIDATE");
        }

        // No post-transaction requery, mutation, text, raw hashes, IDs or graph scope.
        // Owner expiry/revocation and read consistency hold at the transaction boundary.
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return new(kind,recordedReview,license,Array.AsReadOnly(blockers.ToArray()));
    }

    private static async Task<string> InspectLicenseAsync(RacDbContext db,string doi,DateTimeOffset sourceUtc,
        DateTimeOffset now,CancellationToken ct)
    {
        var publication=await db.ResearchPublications.AsNoTracking().Where(p=>p.Doi==doi)
            .Select(p=>new{p.Doi,p.DiscoveredUtc}).SingleOrDefaultAsync(ct);
        if(publication is null||publication.Doi!=doi||publication.DiscoveredUtc==default||
            publication.DiscoveredUtc>sourceUtc)
            return "LICENSE_METADATA_REJECTED";
        var rows=await db.ResearchLicenses.AsNoTracking().Where(l=>l.Doi==doi)
            .Select(l=>new{l.Doi,l.Url,l.ContentVersion,l.EvidenceHash,l.ObservedUtc})
            .Take(MaximumLicenseRows+1).ToArrayAsync(ct);
        if(rows.Length==0)return "LICENSE_METADATA_MISSING";
        if(rows.Length>MaximumLicenseRows)return "LICENSE_METADATA_REJECTED";
        var hashes=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            if(row.Doi!=doi||row.ObservedUtc<publication.DiscoveredUtc||row.ObservedUtc>now||
                row.ObservedUtc<now.AddDays(-30)||row.Url!=Cc0||row.ContentVersion is not {Length:>0 and <=100}||
                row.ContentVersion.Any(c=>c<' '||c>'~'))
                return "LICENSE_METADATA_REJECTED";
            var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[]{row.Url,row.ContentVersion})));
            if(!string.Equals(hash,row.EvidenceHash,StringComparison.Ordinal)||!hashes.Add(hash))
                return "LICENSE_METADATA_REJECTED";
            // The existing abstract policy rejects publication-level declarations;
            // we explicitly never claim abstractScopeVerified.
            if(ResearchAbstractUsagePolicy.Evaluate(row.Url,false).PersistentStorageAllowed)
                return "LICENSE_METADATA_REJECTED";
        }
        return hashes.Count==1?"DECLARED_CC0_METADATA":"LICENSE_METADATA_REJECTED";
    }
}
