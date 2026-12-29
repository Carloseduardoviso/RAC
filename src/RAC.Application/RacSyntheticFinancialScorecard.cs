using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Arithmetic comparison of declared fictional financial summaries.
/// No aggregation across portfolios or currencies, custody assertion, recommendation or execution.</summary>
public static class RacSyntheticFinancialScorecard
{
    private const long Max=1_000_000_000_000L;
    public sealed record Scope(string Environment,string Portfolio,string Strategy,string Currency);
    public sealed record Observation(Scope Scope,RacExecutiveReportPeriods.Window Period,long OpeningMinorUnits,
        long ContributionsMinorUnits,long WithdrawalsMinorUnits,long GrossResultMinorUnits,long CostsMinorUnits,
        long ClosingMinorUnits,bool Reconciled,string EvidenceSha256);
    public sealed record Row(Scope Scope,long OpeningMinorUnits,long ContributionsMinorUnits,long WithdrawalsMinorUnits,
        long GrossResultMinorUnits,long CostsMinorUnits,long NetExternalMinorUnits,long NetResultMinorUnits,
        long ClosingMinorUnits,string EvidenceSha256);
    public sealed record Report(string Status,RacExecutiveReportPeriods.Window Period,IReadOnlyList<Row> Rows,
        IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool RealBalancesVerified=>false;
        public bool TradingAuthorized=>false;
        public bool RecommendationProvided=>false;
        public bool TransferAuthorized=>false;
    }
    public static Report Build(string mode,RacExecutiveReportPeriods.Window period,IReadOnlyList<Scope> expected,
        IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(observations);
        if(mode!="SYNTHETIC_ONLY"||period.StartInclusive==default||period.EndExclusive<=period.StartInclusive||
            period.EndExclusive.DayNumber-period.StartInclusive.DayNumber>366||
            expected.Count is <1 or >100||observations.Count>1000)
            throw new ArgumentException("Invalid fictional scorecard period.");
        var roster=expected.ToArray();
        if(roster.Any(s=>s is null||s.Environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||
            !DemoId(s.Portfolio)||!DemoId(s.Strategy)||s.Currency is not {Length:3}||
            s.Currency.Any(c=>c is <'A' or >'Z'))||roster.Distinct().Count()!=roster.Length)
            throw new ArgumentException("Invalid fictional scorecard scope.");
        roster=roster.OrderBy(x=>x.Environment,StringComparer.Ordinal).ThenBy(x=>x.Portfolio,StringComparer.Ordinal)
            .ThenBy(x=>x.Strategy,StringComparer.Ordinal).ThenBy(x=>x.Currency,StringComparer.Ordinal).ToArray();
        var known=new List<Observation>();
        foreach(var o in observations)
        {
            if(o is null||!roster.Contains(o.Scope)||o.Period!=period||!Digest(o.EvidenceSha256)||
                o.OpeningMinorUnits is <0 or >Max||o.ClosingMinorUnits is <0 or >Max||
                o.ContributionsMinorUnits is <0 or >Max||o.WithdrawalsMinorUnits is <0 or >Max||
                o.GrossResultMinorUnits is <-Max or >Max||o.CostsMinorUnits is <0 or >Max)
                throw new ArgumentException("Invalid declared financial observation.");
            known.Add(o);
        }
        var canonical=known.Distinct().OrderBy(x=>x.Scope.Environment,StringComparer.Ordinal)
            .ThenBy(x=>x.Scope.Portfolio,StringComparer.Ordinal).ThenBy(x=>x.Scope.Strategy,StringComparer.Ordinal)
            .ThenBy(x=>x.Scope.Currency,StringComparer.Ordinal).ThenBy(x=>x.OpeningMinorUnits)
            .ThenBy(x=>x.ContributionsMinorUnits).ThenBy(x=>x.WithdrawalsMinorUnits).ThenBy(x=>x.GrossResultMinorUnits)
            .ThenBy(x=>x.CostsMinorUnits).ThenBy(x=>x.ClosingMinorUnits).ThenBy(x=>x.Reconciled)
            .ThenBy(x=>x.EvidenceSha256,StringComparer.Ordinal).ToArray();
        var rows=new List<Row>();var findings=new List<string>();
        foreach(var scope in roster)
        {
            string label=string.Join(":",scope.Environment,scope.Portfolio,scope.Strategy,scope.Currency);
            var matches=canonical.Where(x=>x.Scope==scope).ToArray();
            if(matches.Length!=1){findings.Add((matches.Length==0?"MISSING_SCOPE:":"CONFLICTING_SCOPE:")+label);continue;}
            var o=matches[0];
            if(!o.Reconciled){findings.Add("UNRECONCILED:"+label);continue;}
            long external=o.ContributionsMinorUnits-o.WithdrawalsMinorUnits;
            long net=o.GrossResultMinorUnits-o.CostsMinorUnits;
            if(o.OpeningMinorUnits+external+net!=o.ClosingMinorUnits){findings.Add("BALANCE_MISMATCH:"+label);continue;}
            rows.Add(new(scope,o.OpeningMinorUnits,o.ContributionsMinorUnits,o.WithdrawalsMinorUnits,
                o.GrossResultMinorUnits,o.CostsMinorUnits,external,net,o.ClosingMinorUnits,o.EvidenceSha256));
        }
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_FINANCIAL_SCORECARD_V1",Period=period,Roster=roster,Known=canonical
        })));
        return new(findings.Count==0?"DECLARED_SCORECARD_ONLY":"EVIDENCE_INCOMPLETE",period,
            Array.AsReadOnly(findings.Count==0?rows.ToArray():Array.Empty<Row>()),
            Array.AsReadOnly(findings.ToArray()),digest);
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
    private static bool Digest(string? s)=>s is {Length:64}&&s.All(c=>c is >='A' and <='F' or >='0' and <='9');
}
