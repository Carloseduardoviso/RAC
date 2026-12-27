using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

// Consultative SQL snapshot. Does not deactivate, move positions, cancel tasks,
// revoke credentials or certify live trading safety.
public sealed class RacOrganizationDrainReader(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Snapshot(string MemberId,string State,int PendingTasks,int? OpenPositions,
        int DirectReports,RacOrganizationDrainPolicy.Decision Decision)
    {
        public bool DeactivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<Snapshot> ReadAsync(string memberId,CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var result=await ReadWithinTransactionAsync(db,memberId,ct);
        await tx.CommitAsync(ct);
        return result;
    }

    internal static async Task<Snapshot> ReadWithinTransactionAsync(RacDbContext db,string memberId,CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=System.Data.IsolationLevel.Serializable)
            throw new InvalidOperationException("A serializable organization drain transaction is required.");
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null||member.Id!=memberId)throw new InvalidOperationException("Unknown organization member.");
        // Count anything not provably terminal as outstanding, including
        // malformed status casing/padding and terminal rows with a lease.
        // Status is nvarchar; DATALENGTH disambiguates SQL padded equality.
        var tasks=await db.AgentTasks.AsNoTracking().CountAsync(x=>(x.Leader==memberId||x.Specialist==memberId)&&
            (!((EF.Functions.Collate(x.Status,"Latin1_General_100_BIN2")=="Completed"&&EF.Functions.DataLength(x.Status)==18)||
               (EF.Functions.Collate(x.Status,"Latin1_General_100_BIN2")=="Failed"&&EF.Functions.DataLength(x.Status)==12))||
             x.LeaseId!=null||x.LeaseUntilUtc!=null),ct);
        var direct=await db.OrganizationMembers.AsNoTracking().CountAsync(x=>x.ReportsTo==memberId,ct);
        int? open=null;
        if(member.Role=="PAPER_TRADING")
        {
            // The simulated ledger is per supported asset. Missing account or
            // ambiguous ownership is incomplete evidence, never zero positions.
            var paperSymbol=RacOrganizationPaperAsset.Resolve(member.Asset);
            if(paperSymbol is not null&&
                await db.PaperAccounts.AsNoTracking().CountAsync(ct)==1)
                open=await db.PaperPositions.AsNoTracking().CountAsync(x=>x.Symbol==paperSymbol,ct);
        }
        else if(member.Asset is null&&RacOrganization.Specialists.Any(x=>x.Role==member.Role))open=0;
        var decision=RacOrganizationDrainPolicy.Evaluate(memberId,member.Essential,tasks,open);
        if(direct>0&&decision.EligibleForReview)
            decision=new("DIRECT_REPORTS_REQUIRE_SUCCESSION",false,false);
        return new(member.Id,member.State,tasks,open,direct,decision);
    }
}
