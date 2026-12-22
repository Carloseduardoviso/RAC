using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Read-only capital provenance for the automatic Ana cycle.
// The automatic review never generates research allocations or authorizes trading.
public sealed class RacAnaPersistedCapitalReview(
    IDbContextFactory<RacDbContext> factory, RafaelCapitalReader capital)
{
    public async Task<RacAnaAdvisoryResult> ReviewAsync(RacAnaAdvisoryResult input,
        DateTimeOffset now, TimeSpan maxAge, CancellationToken ct)
    {
        if(maxAge<=TimeSpan.Zero || maxAge>TimeSpan.FromDays(1))
            throw new ArgumentException("Invalid review window.");
        await using var db=await factory.CreateDbContextAsync(ct);
        var since=now-maxAge;
        var rows=await db.AgentMessages.AsNoTracking().Where(x=>
            x.Sender=="carlos" && x.Recipient=="ana" &&
            (x.Kind=="Report" || x.Kind=="RiskNotice") &&
            x.CreatedUtc>=since && x.CreatedUtc<=now)
            .OrderBy(x=>x.CreatedUtc).ThenBy(x=>x.Id).Take(501).ToListAsync(ct);
        if(rows.Count>500) throw new InvalidOperationException("Capital evidence overflow.");
        var reasons=new List<string>();
        var invalid=false;
        var locked=false;
        var stored=await capital.ReadAsync(ct);
        var health=CarlosFinancialConsolidation.Evaluate(stored,now,maxAge,.01m); if(health.Status!="HUMAN_REVIEW_REQUIRED") { invalid=true; reasons.Add("CAPITAL:CURRENT_HEALTH_REVIEW_REQUIRED"); } locked=stored?.Snapshot.RiskLocked==true;
        foreach(var row in rows)
        {
            if(!input.EvidenceIds.Contains(row.Id))
            {
                reasons.Add("CAPITAL:CARLOS_EVIDENCE_NOT_IN_ADVISORY");
                invalid=true;
            }
            var message=new RacAgentMessage(row.Id,row.CorrelationId,row.Sender,row.Recipient,
                row.Kind=="Report"?RacMessageKind.Report:RacMessageKind.RiskNotice,
                row.Content,row.CreatedUtc);
            var financial=RacAnaFinancialReportReview.Review(message);
            if(financial.Status=="INVALID_FINANCIAL_REPORT")
            {
                reasons.Add("CAPITAL:INVALID_CARLOS_REPORT");
                invalid=true;
                continue;
            }
            // Financial provenance is verified by RacAnaRecentReview before this check.
            // For every Carlos report, inspect exactly the Rafael evidence that it cites.
            var ids=financial.EvidenceIds;
            var rafael=ids.Count==0?[]:await db.AgentMessages.AsNoTracking()
                .Where(x=>ids.Contains(x.Id) && x.Sender=="rafael" && x.Recipient=="carlos" &&
                    x.Kind=="Report" && x.CreatedUtc<=row.CreatedUtc &&
                    x.CreatedUtc>=row.CreatedUtc-maxAge)
                .OrderBy(x=>x.CreatedUtc).ThenBy(x=>x.Id).ToArrayAsync(ct);
            if(rafael.Length!=1 || stored is null)
            {
                reasons.Add("CAPITAL:RAFAEL_EVIDENCE_MISSING_OR_AMBIGUOUS");
                invalid=true;
                continue;
            }
            // A recent Carlos report cannot extend the current review window of its older sources.
            // Historical provenance remains auditable; expired evidence cannot match current capital.
            if(rafael[0].CreatedUtc<since)
            {
                reasons.Add("CAPITAL:RAFAEL_EVIDENCE_EXPIRED");
                invalid=true;
                continue;
            }
            var evidence=rafael.Select(x=>new CarlosRafaelEvidence(x.CorrelationId,x.Id,x.CreatedUtc,x.Content)).ToArray();
            var assessment=CarlosRafaelReportReview.Review(evidence[0]);
            if(assessment.Status=="RISK_LOCKED" || stored.Snapshot.RiskLocked)
                locked=true;
            if(!RafaelPersistedCollectiveReview.Matches(stored,evidence) ||
                !ids.Contains(evidence[0].MessageId))
            {
                reasons.Add("CAPITAL:PERSISTED_EVIDENCE_MISMATCH");
                invalid=true;
            }
        }
        if(stored!=await capital.ReadAsync(ct))
        {
            reasons.Add("CAPITAL:SNAPSHOT_CHANGED_DURING_REVIEW");
            invalid=true;
        }
        if(rows.Count==0) { reasons.Add("CAPITAL:NO_CARLOS_REPORT"); invalid=true; }
        else if(!invalid && !locked) reasons.Add("CAPITAL:PERSISTED_EVIDENCE_MATCHED");
        var status=locked?"RISK_REVIEW_REQUIRED":
            invalid?"RISK_REVIEW_REQUIRED":input.Status;
        return input with {Status=status,
            Reasons=Array.AsReadOnly(input.Reasons.Concat(reasons)
                .Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray())};
    }
}
