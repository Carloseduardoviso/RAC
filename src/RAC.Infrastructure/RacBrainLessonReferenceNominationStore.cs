using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Domain;

namespace RAC.Infrastructure;

// A human owner's nomination of an existing persisted reference for further
// review. This is not consent to redistribute source content, current packet
// content verification, independent approval, a validated lesson or a grant.
internal sealed class RacBrainLessonReferenceNominationRecord
{
    public Guid DecisionId {get;set;}
    public Guid MemoryId {get;set;}
    public Guid OwnerId {get;set;}
    public string PacketDigest {get;set;}="";
    public string SourceMetadataSha256 {get;set;}="";
    public DateTimeOffset NominatedUtc {get;set;}
}

public static class RacBrainLessonReferenceNominationAccess
{
    public sealed record View(string Status,string SourceMetadataSha256,DateTimeOffset? NominatedUtc,bool NominationChanged);

    public static Task<View?> InspectAsync(IDbContextFactory<RacDbContext> factory,ClaimsPrincipal owner,
        Guid decisionId,string packetDigest,CancellationToken ct)=>
        new RacBrainLessonReferenceNominationStore(factory).InspectAsync(owner,decisionId,packetDigest,null,ct);

    // Read-only bridge: share the Serializable curriculum snapshot.
    public static async Task<bool> InspectCurrentNominationAsync(RacDbContext db,ClaimsPrincipal owner,
        Guid decisionId,string packetDigest,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var result=await RacBrainLessonReferenceNominationStore.InspectWithinTransactionAsync(db,owner,
            decisionId,packetDigest,null,ct);
        return result is {Status:"OWNER_NOMINATED_REFERENCE_ONLY",NominationChanged:false};
    }

    public static Task<View?> NominateAsync(IDbContextFactory<RacDbContext> factory,ClaimsPrincipal owner,
        Guid decisionId,string packetDigest,string sourceMetadataSha256,CancellationToken ct)=>
        new RacBrainLessonReferenceNominationStore(factory).InspectAsync(owner,decisionId,packetDigest,sourceMetadataSha256,ct);
}

internal sealed class RacBrainLessonReferenceNominationStore(IDbContextFactory<RacDbContext> factory)
{
    private const string Migration="20261223143414_BrainLessonReferenceNomination";
    private const int MaximumNominations=500;
    private const int MaximumDecisions=100;

    internal async Task<RacBrainLessonReferenceNominationAccess.View?> InspectAsync(ClaimsPrincipal principal,
        Guid decisionId,string packetDigest,string? previewMetadataDigest,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(principal);
        var capture=previewMetadataDigest is not null;
        if(decisionId==Guid.Empty||!Digest(packetDigest)||(capture&&!Digest(previewMetadataDigest)))
            throw new ArgumentException("Invalid bounded lesson reference request.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var result=await InspectWithinTransactionAsync(db,principal,decisionId,packetDigest,previewMetadataDigest,ct);
        if(result is not null)await tx.CommitAsync(ct);
        return result;
    }

    internal static async Task<RacBrainLessonReferenceNominationAccess.View?> InspectWithinTransactionAsync(
        RacDbContext db,ClaimsPrincipal principal,Guid decisionId,string packetDigest,string? previewMetadataDigest,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(principal);
        var capture=previewMetadataDigest is not null;
        if(decisionId==Guid.Empty||!Digest(packetDigest)||(capture&&!Digest(previewMetadataDigest)))
            throw new ArgumentException("Invalid bounded lesson reference request.");
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=IsolationLevel.Serializable)
            throw new InvalidOperationException("Serializable lesson reference transaction required.");
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(Migration,StringComparer.Ordinal))
            throw new InvalidOperationException("Lesson reference nomination schema unavailable.");
        if(capture)
            await db.Database.ExecuteSqlRawAsync(
                "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_BRAIN_LESSON_NOMINATION', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Lesson nomination lock unavailable', 1;",ct);

        // Only explicit reference metadata. Never load a source entity, source
        // text, author/title, justification, assessments or private memory body.
        var selected=await db.HumanScientificDecisions.AsNoTracking().Where(x=>x.Id==decisionId)
            .Select(x=>new{x.Id,x.MemoryId,x.EvidenceId,x.PacketDigest,x.HumanReviewerId,x.Decision,x.RecordedUtc}).SingleOrDefaultAsync(ct);
        var now=DateTimeOffset.UtcNow;
        if(selected is null||selected.Id!=decisionId||selected.PacketDigest!=packetDigest||
            selected.Decision!="ACCEPT_FOR_FURTHER_REVIEW"||selected.MemoryId==Guid.Empty||!Utc(selected.RecordedUtc,now))
            return null;
        var decisions=await db.HumanScientificDecisions.AsNoTracking().Where(x=>x.MemoryId==selected.MemoryId)
            .OrderByDescending(x=>x.RecordedUtc).ThenByDescending(x=>x.Id).Take(MaximumDecisions+1)
            .Select(x=>new{x.Id,x.EvidenceId,x.PacketDigest,x.HumanReviewerId,x.Decision,x.RecordedUtc}).ToArrayAsync(ct);
        if(decisions.Length is <1 or >MaximumDecisions||decisions[0].Id!=decisionId||
            decisions.Any(x=>x.EvidenceId!=selected.EvidenceId||x.PacketDigest!=packetDigest||
                x.Decision!="ACCEPT_FOR_FURTHER_REVIEW"||!Utc(x.RecordedUtc,now)))
            return null;

        // A persisted human reviewer identifier is not proof of independent
        // review. Revalidate current role, enabled state, and non-agent identity.
        var reviewers=new HashSet<Guid>();
        foreach(var row in decisions)
            if(!Guid.TryParseExact(row.HumanReviewerId,"D",out var reviewer)||reviewer==Guid.Empty||
                reviewer.ToString("D")!=row.HumanReviewerId||!reviewers.Add(reviewer))return null;
        var ids=reviewers.ToArray();
        var humanRows=await db.Users.AsNoTracking().Where(x=>ids.Contains(x.Id))
            .Select(x=>new{x.Id,x.Role,x.Enabled}).ToArrayAsync(ct);
        if(humanRows.Length!=ids.Length||humanRows.Any(x=>!x.Enabled||x.Role is not (RacRoles.Administrator or RacRoles.RiskReviewer)))
            return null;
        var humanStrings=ids.Select(x=>x.ToString("D")).ToArray();
        if(await db.OrganizationMembers.AsNoTracking().AnyAsync(x=>humanStrings.Contains(x.Id),ct))return null;

        var memory=await db.CollectiveMemory.AsNoTracking().Where(x=>x.Id==selected.MemoryId)
            .Select(x=>new{x.Id,x.KnowledgeId,x.ExecutionId,x.CreatedUtc}).SingleOrDefaultAsync(ct);
        if(memory is null||memory.Id!=selected.MemoryId||memory.KnowledgeId is not >0||
            memory.ExecutionId is not null||!Utc(memory.CreatedUtc,selected.RecordedUtc))
            return null;
        var canonical="knowledge:"+memory.KnowledgeId.Value.ToString(CultureInfo.InvariantCulture);
        if(selected.EvidenceId!=canonical)return null;
        var source=await db.ResearchKnowledge.AsNoTracking().Where(x=>x.Id==memory.KnowledgeId.Value)
            .Select(x=>new{x.Id,x.Doi,x.Category,x.EvidenceLevel,x.ExtractorVersion,x.ExtractedUtc}).SingleOrDefaultAsync(ct);
        if(source is null||source.Id!=memory.KnowledgeId.Value||!Doi(source.Doi)||!Category(source.Category)||
            source.EvidenceLevel!="TITLE_MENTION"||source.ExtractorVersion!="1"||!Utc(source.ExtractedUtc,memory.CreatedUtc))
            return null;
        var publication=await db.ResearchPublications.AsNoTracking().Where(x=>x.Doi==source.Doi)
            .Select(x=>new{x.Doi,x.DiscoveredUtc}).SingleOrDefaultAsync(ct);
        if(publication is null||publication.Doi!=source.Doi||!Utc(publication.DiscoveredUtc,source.ExtractedUtc))
            return null;

        // Digest only the currently observed metadata, not the source bytes or
        // content of the historical review packet. The caller must explicitly
        // nominate the exact preview hash; mutable content remains unverified.
        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_BRAIN_LESSON_REFERENCE_METADATA_V1",Decision=selected,Memory=memory,Source=source,Publication=publication
        })));
        if(capture&&hash!=previewMetadataDigest)return null;

        var previous=await db.BrainLessonReferenceNominations.AsNoTracking()
            .SingleOrDefaultAsync(x=>x.MemoryId==memory.Id,ct);
        if(previous is not null&&(previous.DecisionId!=decisionId||previous.OwnerId!=owner.OwnerId||
            previous.PacketDigest!=packetDigest||previous.SourceMetadataSha256!=hash||
            !Utc(previous.NominatedUtc,now)||previous.NominatedUtc<selected.RecordedUtc))
            return null;

        var changed=false;
        if(capture&&previous is null)
        {
            var population=await db.BrainLessonReferenceNominations.Take(MaximumNominations+1).CountAsync(ct);
            if(population>=MaximumNominations)throw new InvalidOperationException("Lesson nomination capacity exceeded.");
            previous=new RacBrainLessonReferenceNominationRecord{DecisionId=decisionId,MemoryId=memory.Id,
                OwnerId=owner.OwnerId,PacketDigest=packetDigest,SourceMetadataSha256=hash,NominatedUtc=now};
            db.BrainLessonReferenceNominations.Add(previous);
            if(await db.SaveChangesAsync(ct)!=1)throw new InvalidOperationException("Nomination persistence failed.");
            changed=true;
        }
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        return new(previous is null?"REFERENCE_REVIEW_CANDIDATE":"OWNER_NOMINATED_REFERENCE_ONLY",hash,previous?.NominatedUtc,changed);
    }

    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool Utc(DateTimeOffset value,DateTimeOffset maximum)=>value!=default&&value.Offset==TimeSpan.Zero&&value<=maximum;
    private static bool Category(string? value)=>value is {Length:>0 and <=30}&&value.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
    private static bool Doi(string? value)
    {
        if(value is not {Length:>8 and <=255}||!value.StartsWith("10.",StringComparison.Ordinal)||
            value.Any(c=>c<33||c>126))return false;
        var slash=value.IndexOf('/');
        return slash is >=7 and <=12&&slash<value.Length-1&&value[3..slash].All(char.IsAsciiDigit);
    }
}
