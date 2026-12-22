using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Caller-supplied evidence for isolated planning; neither a brokerage balance
// assertion nor a new source of financial truth. No order or transfer path.
public sealed record RacTreasuryAccount(string BrokerId,string AccountId,string Currency,
    decimal LedgerSettledCash,decimal StatementSettledCash,DateTimeOffset ObservedUtc);
public sealed record RacTreasuryCommitment(string Id,string BrokerId,string AccountId,string Currency,
    string PortfolioId,decimal Amount,string Kind);
public sealed record RacTreasuryAccountPlan(string BrokerId,string AccountId,string Currency,
    decimal SettledCash,decimal Reserved,decimal Committed,decimal PlanningHeadroom);
public sealed record RacTreasuryPlan(string Status,IReadOnlyList<RacTreasuryAccountPlan> Accounts,
    IReadOnlyList<string> Findings,string EvidenceSha256)
{
    public bool TradingAuthorized=>false;
    public bool TransferAuthorized=>false;
}

public static class RacTreasuryPlanning
{
    private const int MaxRows=10000;
    private const decimal MaxAmount=1_000_000_000_000m;

    public static RacTreasuryPlan Evaluate(IReadOnlyList<RacTreasuryAccount> accounts,
        IReadOnlyList<RacTreasuryCommitment> commitments,DateTimeOffset asOf,TimeSpan maxAge)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commitments);
        if(accounts.Count>MaxRows||commitments.Count>MaxRows||maxAge<=TimeSpan.Zero||maxAge>TimeSpan.FromDays(30))
            throw new ArgumentException("Invalid treasury dimensions or freshness policy.");
        if(accounts.Any(x=>x is null||!ValidId(x.BrokerId)||!ValidId(x.AccountId)||!ValidCurrency(x.Currency)||
            !ValidAmount(x.LedgerSettledCash)||!ValidAmount(x.StatementSettledCash))||
           commitments.Any(x=>x is null||!ValidId(x.Id)||!ValidId(x.BrokerId)||!ValidId(x.AccountId)||
            !ValidCurrency(x.Currency)||!ValidId(x.PortfolioId)||!ValidAmount(x.Amount)||x.Amount==0||
            x.Kind is not ("RESERVE" or "COMMITMENT")))
            throw new ArgumentException("Invalid treasury evidence.");

        asOf=asOf.ToUniversalTime();
        var canonicalAccounts=accounts.Select(x=>x with {ObservedUtc=x.ObservedUtc.ToUniversalTime()})
            .Distinct().OrderBy(x=>x.BrokerId,StringComparer.Ordinal).ThenBy(x=>x.AccountId,StringComparer.Ordinal)
            .ThenBy(x=>x.Currency,StringComparer.Ordinal).ThenBy(x=>x.LedgerSettledCash)
            .ThenBy(x=>x.StatementSettledCash).ThenBy(x=>x.ObservedUtc).ToArray();
        var canonicalCommitments=commitments.Distinct().OrderBy(x=>x.Id,StringComparer.Ordinal)
            .ThenBy(x=>x.BrokerId,StringComparer.Ordinal).ThenBy(x=>x.AccountId,StringComparer.Ordinal)
            .ThenBy(x=>x.Currency,StringComparer.Ordinal).ThenBy(x=>x.PortfolioId,StringComparer.Ordinal)
            .ThenBy(x=>x.Amount).ThenBy(x=>x.Kind,StringComparer.Ordinal).ToArray();

        var findings=new SortedSet<string>(StringComparer.Ordinal);
        var accountGroups=canonicalAccounts.GroupBy(x=>(x.BrokerId,x.AccountId,x.Currency)).ToArray();
        var accountKeys=accountGroups.Select(x=>x.Key).ToHashSet();
        var commitmentGroups=canonicalCommitments.GroupBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        if(accountGroups.Length==0)findings.Add("MISSING_ACCOUNT_EVIDENCE");
        if(accountGroups.Any(x=>x.Count()!=1))findings.Add("CONFLICTING_ACCOUNT");
        if(commitmentGroups.Any(x=>x.Count()!=1))findings.Add("CONFLICTING_COMMITMENT");
        if(canonicalAccounts.Any(x=>x.ObservedUtc>asOf||asOf-x.ObservedUtc>maxAge))
            findings.Add("STALE_OR_FUTURE_EVIDENCE");
        if(canonicalAccounts.Any(x=>x.LedgerSettledCash!=x.StatementSettledCash))
            findings.Add("CASH_MISMATCH");
        if(canonicalCommitments.Any(x=>!accountKeys.Contains((x.BrokerId,x.AccountId,x.Currency))))
            findings.Add("UNKNOWN_ACCOUNT");

        // Exact duplicate evidence is idempotent. An ambiguous identifier is
        // never used to make more cash available: all headroom is cleared below.
        var perAccount=commitmentGroups.Select(x=>x.First())
            .ToLookup(x=>(x.BrokerId,x.AccountId,x.Currency));
        var plans=new List<RacTreasuryAccountPlan>();
        foreach(var group in accountGroups)
        {
            var account=group.First();
            var amounts=perAccount[group.Key];
            var reserved=amounts.Where(x=>x.Kind=="RESERVE").Sum(x=>x.Amount);
            var committed=amounts.Where(x=>x.Kind=="COMMITMENT").Sum(x=>x.Amount);
            var settled=Math.Min(account.LedgerSettledCash,account.StatementSettledCash);
            if(reserved+committed>settled)findings.Add("OVERCOMMITTED_ACCOUNT");
            plans.Add(new(account.BrokerId,account.AccountId,account.Currency,settled,reserved,committed,
                Math.Max(0,settled-reserved-committed)));
        }

        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_TREASURY_PLANNING_V1",AsOfUtc=asOf,MaxAgeTicks=maxAge.Ticks,
            Accounts=canonicalAccounts.Select(x=>new {x.BrokerId,x.AccountId,x.Currency,
                LedgerSettledCash=Canonical(x.LedgerSettledCash),StatementSettledCash=Canonical(x.StatementSettledCash),x.ObservedUtc}),
            Commitments=canonicalCommitments.Select(x=>new {x.Id,x.BrokerId,x.AccountId,x.Currency,x.PortfolioId,
                Amount=Canonical(x.Amount),x.Kind})
        })));
        if(findings.Count>0)
            plans=plans.Select(x=>x with {PlanningHeadroom=0}).ToList();
        return new(findings.Count==0?"PLANNING_ONLY":"RECONCILIATION_REQUIRED",
            plans.AsReadOnly(),Array.AsReadOnly(findings.ToArray()),digest);
    }

    internal static bool ValidId(string? id)=>id is {Length:>0 and <=80} &&
        id[0] is >= 'a' and <= 'z' && id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    internal static bool ValidCurrency(string? currency)=>currency is {Length:3}&&currency.All(c=>c is >= 'A' and <= 'Z');
    internal static bool ValidAmount(decimal amount)=>amount>=0&&amount<=MaxAmount;
    private static string Canonical(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
}
