using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacPatrimonialCashFlowAudit;

namespace RAC.Application;

/// <summary>
/// Composes already-declared synthetic monthly cash audits. Reconciles exact
/// native-account continuity and bounds the report to a fixed UTC month series.
/// No financial advice, real balance, account access, risk or transfer authority.
/// </summary>
public static class RacPatrimonialPeriodContinuity
{
    private const int MaxAccounts=64;
    private const int MaxStatements=10000;
    private const int MaxMovements=10000;

    public sealed record Request(string Mode,string OwnerId,DateTimeOffset StartUtc,int Months,DateTimeOffset EvaluatedUtc,
        IReadOnlyList<Account> ExpectedAccounts);
    public sealed record MonthInput(DateTimeOffset StartUtc,IReadOnlyList<AccountStatement> Statements,
        IReadOnlyList<Movement> Movements);
    public sealed record MonthRow(DateTimeOffset StartUtc,DateTimeOffset EndUtc,string AuditSha256,
        IReadOnlyList<CurrencyRow> Currencies);
    public sealed record Report(string Status,DateTimeOffset StartUtc,DateTimeOffset EndUtc,DateTimeOffset EvaluatedUtc,
        IReadOnlyList<MonthRow> Months,IReadOnlyList<CurrencyRow> Currencies,IReadOnlyList<string> Findings,string? EvidenceSha256)
    {
        public bool Reconciled=>Status=="CONTIGUOUS_DECLARED_CASH_FLOW";
        public bool TradingAuthorized=>false;
        public bool TransferAuthorized=>false;
        public bool SpendingAuthorized=>false;
        public bool CustodyVerified=>false;
        public bool RealBalancesVerified=>false;
        public bool ReturnGuaranteed=>false;
    }

    public static Report Evaluate(Request request,IReadOnlyList<MonthInput> input)
    {
        ArgumentNullException.ThrowIfNull(request);ArgumentNullException.ThrowIfNull(input);
        var start=request.StartUtc.ToUniversalTime();var evaluated=request.EvaluatedUtc.ToUniversalTime();
        if(request.Mode!=RacPatrimonialSimulation.SyntheticMode||!RacTreasuryPlanning.ValidId(request.OwnerId)||
            start==default||start.Year>=9999||start.Day!=1||start.TimeOfDay!=TimeSpan.Zero||
            request.Months is <2 or >12||request.ExpectedAccounts is null||
            request.ExpectedAccounts.Count is <1 or >MaxAccounts||input.Count>12)
            throw new ArgumentException("Invalid synthetic cash continuity scope.");
        var end=start.AddMonths(request.Months);
        if(evaluated<end)throw new ArgumentException("Invalid synthetic cash continuity scope.");

        var scope=new HashSet<Account>();
        foreach(var account in request.ExpectedAccounts)
            if(account is null||account.OwnerId!=request.OwnerId||!RacTreasuryPlanning.ValidId(account.InstitutionId)||
                !RacTreasuryPlanning.ValidId(account.AccountId)||account.Currency is not ("BRL" or "USD" or "EUR")||
                !scope.Add(account))
                throw new ArgumentException("Invalid or duplicate expected cash account.");

        // Check size and every account's membership, even evidence not yet
        // available at the cutoff, before disclosing any accounting result.
        int statementCount=0,movementCount=0;
        var months=new List<MonthInput>();
        foreach(var month in input)
        {
            if(month is null||month.Statements is null||month.Movements is null||
                month.Statements.Count>MaxStatements-statementCount||month.Movements.Count>MaxMovements-movementCount)
                throw new ArgumentException("Invalid cash continuity evidence capacity.");
            statementCount+=month.Statements.Count;movementCount+=month.Movements.Count;
            if(month.Statements.Any(x=>x is null||!scope.Contains(x.Account))||
                month.Movements.Any(x=>x is null||!scope.Contains(x.Account)))
                throw new ArgumentException("Evidence is outside the declared account scope.");
            months.Add(new(month.StartUtc.ToUniversalTime(),month.Statements.ToArray(),month.Movements.ToArray()));
        }

        static IReadOnlyList<T> ReadOnly<T>(IEnumerable<T> rows)=>Array.AsReadOnly(rows.ToArray());
        Report Block(params string[] findings)=>new("RECONCILIATION_REQUIRED",start,end,evaluated,
            Array.Empty<MonthRow>(),Array.Empty<CurrencyRow>(),ReadOnly(findings.Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)),null);
        var ordered=months.OrderBy(x=>x.StartUtc).ToArray();
        if(ordered.Length!=request.Months||ordered.Where((x,i)=>x.StartUtc!=start.AddMonths(i)).Any())
            return Block("MONTH_PARTITION_MISMATCH");

        var audits=new List<RacPatrimonialCashFlowAudit.Report>();
        var seenEvidence=new HashSet<string>(StringComparer.Ordinal);
        var seenLines=new HashSet<(Account Account,string SourceLineId)>();
        var seenTransfers=new HashSet<string>(StringComparer.Ordinal);
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        var expected=scope.OrderBy(x=>x.InstitutionId,StringComparer.Ordinal)
            .ThenBy(x=>x.AccountId,StringComparer.Ordinal).ThenBy(x=>x.Currency,StringComparer.Ordinal).ToArray();

        foreach(var month in ordered)
        {
            // The single-month auditor owns all pricing-free movement,
            // count, transfer, balance and evidence validation. This composer
            // never substitutes its own monthly accounting calculations.
            var audit=RacPatrimonialCashFlowAudit.Evaluate(new(request.OwnerId,month.StartUtc,
                month.StartUtc.AddMonths(1),evaluated,expected),month.Statements,month.Movements);
            if(!audit.Reconciled)return Block("MONTH_RECONCILIATION_REQUIRED");
            var knownStatements=month.Statements.Where(x=>x.AvailableUtc<=evaluated);
            var knownMovements=month.Movements.Where(x=>x.AvailableUtc<=evaluated).ToArray();

            // Exact replays within a month are handled by its audit. Reuse
            // across months (including completed transfer pairs) is not an
            // independent receipt; do not infer an accounting correction.
            foreach(var id in knownStatements.Select(x=>x.EvidenceId).Concat(knownMovements.Select(x=>x.EvidenceId))
                .Distinct(StringComparer.Ordinal))
                if(!seenEvidence.Add(id))findings.Add("EVIDENCE_ID_REUSED");
            foreach(var line in knownMovements.Select(x=>(x.Account,x.SourceLineId)).Distinct())
                if(!seenLines.Add(line))findings.Add("SOURCE_LINE_REUSED");
            foreach(var id in knownMovements.Where(x=>x.TransferId is not null).Select(x=>x.TransferId!)
                .Distinct(StringComparer.Ordinal))
                if(!seenTransfers.Add(id))findings.Add("TRANSFER_ID_REUSED");

            if(audits.Count>0)
            {
                var prior=audits[^1].Accounts.ToDictionary(x=>x.Account);
                foreach(var row in audit.Accounts)
                    if(!prior.TryGetValue(row.Account,out var previous)||previous.StatementClosingMinorUnits!=row.StatementOpeningMinorUnits)
                        findings.Add("ACCOUNT_CONTINUITY_MISMATCH");
            }
            audits.Add(audit);
        }
        if(findings.Count!=0)return Block(findings.ToArray());

        var rows=ReadOnly(audits.Select(a=>new MonthRow(a.StartUtc,a.EndUtc,a.EvidenceSha256,a.Currencies)));
        var totals=new List<CurrencyRow>();
        foreach(var group in audits.SelectMany(x=>x.Currencies).GroupBy(x=>x.Currency,StringComparer.Ordinal)
            .OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            var series=group.ToArray();
            if(series.Length!=request.Months)return Block("CURRENCY_SERIES_MISMATCH");
            // Closing/opening balances are stocks, not monthly flows. Sum
            // only movement categories and preserve one native currency per row.
            var aggregate=new CurrencyRow(group.Key,series[0].OpeningMinorUnits,series[^1].ClosingMinorUnits,
                series.Sum(x=>x.ContributionsMinorUnits),series.Sum(x=>x.WithdrawalsMinorUnits),
                series.Sum(x=>x.DividendsMinorUnits),series.Sum(x=>x.OtherIncomeMinorUnits),
                series.Sum(x=>x.ExpensesMinorUnits),series.Sum(x=>x.FeesMinorUnits),
                series.Sum(x=>x.NetExternalMinorUnits),series.Sum(x=>x.InternalTransferredMinorUnits));
            if(aggregate.OpeningMinorUnits+aggregate.NetExternalMinorUnits!=aggregate.ClosingMinorUnits)
                return Block("CURRENCY_CONTINUITY_MISMATCH");
            totals.Add(aggregate);
        }

        var currencyRows=ReadOnly(totals);
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema="RAC_PATRIMONIAL_PERIOD_CONTINUITY_V1",request.Mode,request.OwnerId,
            StartUtc=start,EndUtc=end,EvaluatedUtc=evaluated,ExpectedAccounts=expected,
            Months=rows,Currencies=currencyRows})));
        return new("CONTIGUOUS_DECLARED_CASH_FLOW",start,end,evaluated,rows,currencyRows,Array.Empty<string>(),digest);
    }
}