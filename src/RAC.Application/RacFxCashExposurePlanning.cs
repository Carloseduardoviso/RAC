using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// All amounts/rates/proofs are supplied by the caller for isolated planning.
// Rate means reporting-currency units per one native-currency unit.
public sealed record RacFxQuote(string Id,string SourceId,string FromCurrency,string ReportingCurrency,
    decimal Rate,decimal? CostRate,DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc,string SourceEvidenceSha256);
public sealed record RacFxShock(string Currency,decimal RateChange);
public sealed record RacFxScenario(string Id,IReadOnlyList<RacFxShock> Shocks);
public sealed record RacFxCurrencyExposure(string Currency,decimal SettledCash,decimal PlanningHeadroom,
    decimal? Rate,RacFxQuote? Quote,decimal? GrossReportingValue,decimal? EstimatedConversionCost,decimal? NetReportingValue);
public sealed record RacFxScenarioProjection(string Id,IReadOnlyList<RacFxShock> Shocks,decimal? TotalGrossReportingValue,
    decimal? TotalEstimatedConversionCost,decimal? TotalNetReportingValue);
public sealed record RacFxCashExposureReport(string Status,string ReportingCurrency,DateTimeOffset AsOfUtc,TimeSpan MaxEvidenceAge,
    IReadOnlyList<RacTreasuryAccountPlan> NativeAccounts,
    IReadOnlyList<RacFxCurrencyExposure> Currencies,decimal? TotalGrossReportingValue,
    decimal? TotalEstimatedConversionCost,decimal? TotalNetReportingValue,
    IReadOnlyList<RacFxScenarioProjection> Scenarios,IReadOnlyList<string> Findings,
    string TreasuryEvidenceSha256,string EvidenceSha256)
{
    public string Scope => "SETTLED_CASH_ONLY";
    public bool TradingAuthorized => false;
    public bool TransferAuthorized => false;
    public bool CurrencyExchangeAuthorized => false;
}

// No price lookup, FX order, actual quote authentication, or capital transfer.
// Native treasury balances remain segregated; reporting totals are estimates.
public static class RacFxCashExposurePlanning
{
    public static RacFxCashExposureReport Evaluate(IReadOnlyList<RacTreasuryAccount> accounts,
        IReadOnlyList<RacTreasuryCommitment> commitments,IReadOnlyList<RacFxQuote> quotes,
        string reportingCurrency,DateTimeOffset asOf,TimeSpan maxAge,
        IReadOnlyList<RacFxScenario>? scenarios=null)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        if (!RacTreasuryPlanning.ValidCurrency(reportingCurrency) || quotes.Count>10000)
            throw new ArgumentException("Invalid FX reporting boundary.");
        asOf=asOf.ToUniversalTime();
        // Treasury remains the authoritative reconciliation gate; never value
        // conflicting account balances or create a pooled spendable headroom.
        var treasury=RacTreasuryPlanning.Evaluate(accounts,commitments,asOf,maxAge);
        var foreigns=treasury.Accounts.Select(x=>x.Currency).Where(x=>x!=reportingCurrency)
            .ToHashSet(StringComparer.Ordinal);
        if(quotes.Any(x=>x is null||!RacTreasuryPlanning.ValidId(x.Id)||
            !RacTreasuryPlanning.ValidId(x.SourceId)||!foreigns.Contains(x.FromCurrency)||
            x.ReportingCurrency!=reportingCurrency||x.Rate<.000000001m||x.Rate>1_000_000_000m||
            x.CostRate is <0 or >1||x.SourceEvidenceSha256 is not {Length:64}||
            x.SourceEvidenceSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'A' and <= 'F'))))
            throw new ArgumentException("Invalid direct FX quote or source evidence.");

        var canonicalQuotes=quotes.Select(x=>x with {
            ObservedUtc=x.ObservedUtc.ToUniversalTime(),AvailableUtc=x.AvailableUtc.ToUniversalTime()})
            .Distinct().OrderBy(x=>x.Id,StringComparer.Ordinal).ThenBy(x=>x.SourceId,StringComparer.Ordinal)
            .ThenBy(x=>x.FromCurrency,StringComparer.Ordinal).ThenBy(x=>x.Rate).ThenBy(x=>x.CostRate)
            .ThenBy(x=>x.ObservedUtc).ThenBy(x=>x.AvailableUtc)
            .ThenBy(x=>x.SourceEvidenceSha256,StringComparer.Ordinal).ToArray();
        var inputs=scenarios??[];
        if(inputs.Count>12||inputs.Any(x=>x is null||!RacTreasuryPlanning.ValidId(x.Id)||
            x.Shocks is null||x.Shocks.Count!=foreigns.Count||
            x.Shocks.Any(s=>s is null||!foreigns.Contains(s.Currency)||s.RateChange is <-1 or >1)||
            x.Shocks.Select(s=>s.Currency).Distinct(StringComparer.Ordinal).Count()!=foreigns.Count)||
            inputs.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=inputs.Count)
            throw new ArgumentException("Scenarios require one explicit shock per foreign currency.");

        var canonicalScenarios=inputs.OrderBy(x=>x.Id,StringComparer.Ordinal).Select(x=>new RacFxScenario(x.Id,
            Array.AsReadOnly(x.Shocks.OrderBy(s=>s.Currency,StringComparer.Ordinal).ToArray()))).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_FX_CASH_EXPOSURE_V1",TreasuryEvidenceSha256=treasury.EvidenceSha256,
            ReportingCurrency=reportingCurrency,AsOfUtc=asOf,MaxAgeTicks=maxAge.Ticks,
            Quotes=canonicalQuotes.Select(x=>new {x.Id,x.SourceId,x.FromCurrency,x.ReportingCurrency,
                Rate=Canonical(x.Rate),CostRate=x.CostRate.HasValue?Canonical(x.CostRate.Value):null,
                x.ObservedUtc,x.AvailableUtc,x.SourceEvidenceSha256}),
            Scenarios=canonicalScenarios.Select(x=>new {x.Id,Shocks=x.Shocks.Select(s=>new {
                s.Currency,RateChange=Canonical(s.RateChange)})})
        })));
        var findings=new SortedSet<string>(treasury.Findings,StringComparer.Ordinal);
        var rows=new List<RacFxCurrencyExposure>();

        if(treasury.Status!="PLANNING_ONLY")
            return new("RECONCILIATION_REQUIRED",reportingCurrency,asOf,maxAge,Array.Empty<RacTreasuryAccountPlan>(),rows.AsReadOnly(),null,null,null,
                Array.AsReadOnly(canonicalScenarios.Select(x=>new RacFxScenarioProjection(x.Id,x.Shocks,null,null,null)).ToArray()),
                Array.AsReadOnly(findings.ToArray()),treasury.EvidenceSha256,digest);

        var collision=canonicalQuotes.GroupBy(x=>x.Id,StringComparer.Ordinal).Any(g=>g.Count()!=1);
        if(collision)findings.Add("CONFLICTING_QUOTE_ID");
        var byCurrency=canonicalQuotes.ToLookup(x=>x.FromCurrency,StringComparer.Ordinal);
        foreach(var group in treasury.Accounts.GroupBy(x=>x.Currency,StringComparer.Ordinal).OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            var currency=group.Key;
            var amount=group.Sum(x=>x.SettledCash);
            var headroom=group.Sum(x=>x.PlanningHeadroom);
            if(currency==reportingCurrency)
            {
                rows.Add(new(currency,amount,headroom,1m,null,amount,0m,amount));
                continue;
            }

            var candidates=byCurrency[currency].ToArray();
            RacFxQuote? quote=null;
            decimal? rate=null,gross=null,cost=null,net=null;
            if(candidates.Length==0)findings.Add("MISSING_QUOTE:"+currency);
            else if(candidates.Length!=1)findings.Add("AMBIGUOUS_QUOTE:"+currency);
            else if(!collision)
            {
                var candidate=candidates[0];
                // Availability must precede or equal the as-of instant and
                // cannot precede observation; age refers to observation itself.
                if(candidate.ObservedUtc>candidate.AvailableUtc||candidate.AvailableUtc>asOf||asOf-candidate.ObservedUtc>maxAge)
                    findings.Add("QUOTE_UNUSABLE_AT_ASOF:"+currency);
                else
                {
                    // Keep unusable/future quote payloads out of the point-in-time report.
                    quote=candidate;
                    rate=quote.Rate;
                    gross=amount*rate;
                    if(quote.CostRate is null)findings.Add("MISSING_COST:"+currency);
                    else
                    {
                        cost=gross*quote.CostRate.Value;
                        net=gross-cost;
                    }
                }
            }
            rows.Add(new(currency,amount,headroom,rate,quote,gross,cost,net));
        }
        var totalGross=SumComplete(rows.Select(x=>x.GrossReportingValue));
        var totalCost=SumComplete(rows.Select(x=>x.EstimatedConversionCost));
        var projections=canonicalScenarios.Select(s=>
        {
            var shocks=s.Shocks.ToDictionary(x=>x.Currency,x=>x.RateChange,StringComparer.Ordinal);
            var amounts=rows.Select(row=>
            {
                // A reporting-currency balance does not undergo FX shock/cost.
                if(row.Currency==reportingCurrency)return (Gross:row.GrossReportingValue,Cost:row.EstimatedConversionCost);
                var gross=row.GrossReportingValue*(1m+shocks[row.Currency]);
                var cost=gross*row.Quote?.CostRate;
                return (Gross:gross,Cost:cost);
            }).ToArray();
            var gross=SumComplete(amounts.Select(x=>x.Gross));
            var cost=SumComplete(amounts.Select(x=>x.Cost));
            return new RacFxScenarioProjection(s.Id,s.Shocks,gross,cost,gross-cost);
        }).ToArray();
        return new(findings.Count==0?"ESTIMATE_ONLY":"INCOMPLETE_EVIDENCE",reportingCurrency,asOf,maxAge,treasury.Accounts,rows.AsReadOnly(),
            totalGross,totalCost,totalGross-totalCost,Array.AsReadOnly(projections),Array.AsReadOnly(findings.ToArray()),
            treasury.EvidenceSha256,digest);
    }

    private static decimal? SumComplete(IEnumerable<decimal?> values)
    {
        decimal total=0;
        foreach(var value in values)
        {
            if(value is null)return null;
            total+=value.Value;
        }
        return total;
    }

    private static string Canonical(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
}
