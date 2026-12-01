using Microsoft.EntityFrameworkCore;
using RAC.Application;
using System.Text.Json;
namespace RAC.Infrastructure;

// Explicit bounded collection cycle. No trading or account access.
public sealed class IndependentResearchCollector(IDbContextFactory<RacDbContext> factory,IndependentResearchFreezeStore freezes,IndependentResearchEvidenceStore evidence,GabrielPublicArchiveClient archives,TimeProvider clock)
{
    public async Task<int> CollectAsync(CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        ct=deadline.Token;
        var now=clock.GetUtcNow();
        var today=DateOnly.FromDateTime(now.UtcDateTime);
        var window=freezes.Window;
        if(today<window.Start.AddMonths(1))return 0;
        await using var db=await factory.CreateDbContextAsync(ct);
        var frozen=await db.IndependentResearchFreezes.AsNoTracking().Where(x=>x.WindowVersion==window.Version).OrderBy(x=>x.FreezeId).Take(481).ToListAsync(ct);
        if(frozen.Count>480)throw new InvalidOperationException("Research cohort exceeds collection bound.");
        var ids=frozen.Select(x=>x.FreezeId).ToArray();
        var existing=await db.IndependentResearchEvidence.AsNoTracking().Where(x=>ids.Contains(x.FreezeId)).Select(x=>new {x.FreezeId,x.Month}).Take(2881).ToListAsync(ct);
        if(existing.Count>2880)throw new InvalidOperationException("Evidence exceeds collection bound.");
        var completed=existing.Select(x=>(x.FreezeId,x.Month)).ToHashSet();
        var saved=0;
        for(var month=window.Start;month<window.End && month.AddMonths(1)<=today;month=month.AddMonths(1))
        {
            foreach(var group in frozen.GroupBy(x=>x.Symbol,StringComparer.Ordinal))
            {
                var pending=group.Where(x=>!completed.Contains((x.FreezeId,month))).ToArray();
                if(pending.Length==0)continue;
                var archive=await archives.ReadIndependentAsync(group.Key,month,window,now,ct);
                foreach(var item in pending)
                {
                    ct.ThrowIfCancellationRequested();
                    var parameters=JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(item.ParametersJson) ?? throw new InvalidOperationException("Missing frozen parameters.");
                    var row=new ResearchExperimentPlan.Row(item.Symbol,parameters);
                    if(ResearchExperimentIdentity.Create(row)!=item.ConfigurationId)throw new InvalidOperationException("Frozen configuration mismatch.");
                    await evidence.SaveAsync(row,month,archive.Bytes,archive.Sha256,ct);
                    if(++saved>=24)return saved;
                }
            }
        }
        return saved;
    }
}
