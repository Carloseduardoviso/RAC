using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Text.Json;

namespace RAC.Infrastructure;

public sealed class DanielDiscoveryStore(IDbContextFactory<RacDbContext> factory)
{
    public async Task<bool> SaveAsync(Guid taskId,Guid leaseId,IReadOnlyList<DanielMarketObservation> observations,DateTimeOffset observedUtc,CancellationToken ct,DanielMarketCoverage? coverage=null)
    {
        var now=DateTimeOffset.UtcNow;
        if(taskId==Guid.Empty || leaseId==Guid.Empty || observedUtc>now || now-observedUtc>TimeSpan.FromMinutes(2))
            throw new ArgumentException("Invalid discovery context.");
        if(coverage is not null)
        {
            // Validate the input partition before reclassifying. A market can expire
            // between the provider parser and this snapshot; keep its original time
            // and expected-universe identity, never count it as accepted coverage.
            var rows=observations.ToArray();
            var symbols=rows.Select(x=>x.Symbol).Concat(coverage.MissingTickers).Concat(coverage.RejectedTickers).ToArray();
            if(!rows.SequenceEqual(coverage.Observations) || symbols.Length!=coverage.ExpectedMarkets || symbols.Distinct(StringComparer.Ordinal).Count()!=symbols.Length || !coverage.RejectedTickers.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(coverage.RejectionReasons.Keys.OrderBy(x=>x,StringComparer.Ordinal))) throw new ArgumentException("Inconsistent market coverage.");
            var accepted=new List<DanielMarketObservation>();
            var reasons=coverage.RejectionReasons.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
            foreach(var row in rows)
            {
                var decision=DanielMarketDiscovery.Evaluate(row,observedUtc);
                switch(decision.Reason)
                {
                    case "STALE_OR_FUTURE_DATA":
                        reasons.Add(row.Symbol,"STALE_OR_FUTURE_DATA"); break;
                    case "INVALID_DATA":
                        reasons.Add(row.Symbol,"MISSING_OR_INVALID_FIELD"); break;
                    case "UNSUPPORTED_MARKET":
                        throw new ArgumentException("Unsupported market in accepted coverage.");
                    case "RESEARCH_ONLY":
                    case "LOW_QUOTE_VOLUME":
                    case "WIDE_SPREAD":
                    case "RANGE_OUTSIDE_RESEARCH_SCREEN":
                        accepted.Add(row); break;
                    default:
                        throw new ArgumentException("Unknown market decision in accepted coverage.");
                }
            }
            observations=accepted.AsReadOnly();
            coverage=new DanielMarketCoverage(observations,coverage.MissingTickers.ToArray(),reasons.Keys.ToArray(),coverage.ExpectedMarkets)
                { RejectionReasons=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(reasons) };
        }
        var candidates=DanielCandidateRanking.Rank(observations,observedUtc);
        var json=JsonSerializer.Serialize(candidates);
        var snapshot=observations.Count==0 && coverage is not null && coverage.ExpectedMarkets>0 ? new DanielResearchSnapshot(observedUtc.ToUniversalTime(),Array.Empty<DanielResearchDecision>()) : DanielResearchSnapshot.Create(observations,observedUtc);
        var snapshotJson=JsonSerializer.Serialize(snapshot);
        if(coverage is not null)
        {
            snapshotJson=JsonSerializer.Serialize(new { Schema="DANIEL_COVERAGE_V1", Snapshot=snapshot, coverage.ExpectedMarkets, MissingTickers=coverage.MissingTickers.OrderBy(x=>x,StringComparer.Ordinal), RejectedTickers=coverage.RejectedTickers.OrderBy(x=>x,StringComparer.Ordinal), RejectionReasons=coverage.RejectionReasons.OrderBy(x=>x.Key,StringComparer.Ordinal), TradingAuthorized=false });
        }
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var task=await db.AgentTasks.SingleAsync(x=>x.Id==taskId,ct);
        if(task.Specialist!="daniel" || task.Leader!="rebeca" || task.Status!="Running" ||
            task.LeaseId!=leaseId || task.LeaseUntilUtc is null || task.LeaseUntilUtc<=DateTimeOffset.UtcNow)
            throw new InvalidOperationException("Invalid discovery lease.");
        var existing=await db.DanielDiscoveries.SingleOrDefaultAsync(x=>x.TaskId==taskId,ct);
        if(existing is not null)
        {
            if(existing.CandidatesJson!=json || existing.ObservedUtc!=observedUtc || (existing.ResearchSnapshotJson is not null && existing.ResearchSnapshotJson!=snapshotJson))
                throw new InvalidOperationException("Discovery already recorded.");
            return false;
        }
        db.DanielDiscoveries.Add(new DanielDiscoveryRecord
        {
            TaskId=taskId,ObservedUtc=observedUtc.ToUniversalTime(),CandidatesJson=json,CandidateCount=candidates.Count,ResearchSnapshotJson=snapshotJson
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<DanielDiscoveryRecord>> ReadRecentAsync(int limit,CancellationToken ct)
    {
        if(limit is <1 or >100) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.DanielDiscoveries.AsNoTracking().OrderByDescending(x=>x.ObservedUtc)
            .ThenBy(x=>x.TaskId).Take(limit).ToListAsync(ct);
    }
}
