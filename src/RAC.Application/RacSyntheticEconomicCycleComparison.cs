using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacMacroVintageSnapshot;

namespace RAC.Application;

/// <summary>Descriptive comparison of two declared, equally sized fictional economic windows.
/// Reuses point-in-time vintage selection; past window similarity is not a forecast.</summary>
public static class RacSyntheticEconomicCycleComparison
{
    public sealed record Cycle(string Id,DateOnly StartPeriod,int PeriodCount);
    public sealed record Summary(string Id,DateOnly StartPeriod,DateOnly LastPeriod,string Unit,int SampleSize,
        decimal StartValue,decimal EndValue,decimal Change,decimal Minimum,decimal Maximum,decimal Mean);
    public sealed record Report(string Status,Summary? Earlier,Summary? Later,decimal? ChangeDifference,
        IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool PredictionProvided => false;
        public bool RecurrenceAssumed => false;
        public bool IndependentDataVerified => false;
        public bool TradingAuthorized => false;
        public bool RecommendationProvided => false;
    }

    public static Report Compare(string mode,Series series,Cycle first,Cycle second,
        IReadOnlyList<Vintage> vintages,DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(vintages);
        if(mode!="SYNTHETIC_ONLY"||asOf==default||!DemoId(series.Id)||!DemoId(series.Region)||
            !DemoId(series.SourceId)||!DemoId(first.Id)||!DemoId(second.Id)||first.Id==second.Id||
            first.PeriodCount is <3 or >120||first.PeriodCount!=second.PeriodCount||
            series.Frequency is not ("MONTHLY" or "QUARTERLY")||
            first.StartPeriod==default||second.StartPeriod==default||vintages.Count>10000)
            throw new ArgumentException("Invalid fictional economic cycle scope.");
        var a=first.StartPeriod<=second.StartPeriod?first:second;
        var b=ReferenceEquals(a,first)?second:first;
        int months=series.Frequency=="MONTHLY"?1:3;
        DateOnly endA,endB;
        try
        {
            endA=a.StartPeriod.AddMonths(a.PeriodCount*months);
            endB=b.StartPeriod.AddMonths(b.PeriodCount*months);
        }
        catch(ArgumentOutOfRangeException ex)
        {
            throw new ArgumentException("Cycle exceeds supported calendar.",ex);
        }
        if(endA>b.StartPeriod||new DateTimeOffset(endB.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero)>asOf)
            throw new ArgumentException("Cycle windows must be closed and disjoint.");
        var snapshotA=Build([new Requirement(series,a.StartPeriod,a.PeriodCount)],vintages,asOf);
        var snapshotB=Build([new Requirement(series,b.StartPeriod,b.PeriodCount)],vintages,asOf);
        var findings=snapshotA.Findings.Select(x=>a.Id+":"+x).Concat(snapshotB.Findings.Select(x=>b.Id+":"+x))
            .Order(StringComparer.Ordinal).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_CYCLE_COMPARISON_V1",Earlier=a,Later=b,
            EarlierEvidence=snapshotA.EvidenceSha256,LaterEvidence=snapshotB.EvidenceSha256
        })));
        if(!snapshotA.Complete||!snapshotB.Complete)
            return new("EVIDENCE_INCOMPLETE",null,null,null,Array.AsReadOnly(findings),digest);
        Summary Summarize(Cycle c,Snapshot s)
        {
            var rows=s.Values.OrderBy(x=>x.PeriodStart).ToArray();
            var values=rows.Select(x=>x.Value).ToArray();
            return new(c.Id,c.StartPeriod,rows[^1].PeriodStart,series.Unit,values.Length,
                values[0],values[^1],values[^1]-values[0],values.Min(),values.Max(),values.Average());
        }
        var earlier=Summarize(a,snapshotA); var later=Summarize(b,snapshotB);
        return new("DECLARED_CYCLE_COMPARISON_ONLY",earlier,later,later.Change-earlier.Change,
            Array.AsReadOnly(findings),digest);
    }

    private static bool DemoId(string? value)=>value is {Length:>5 and <=80}&&
        value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
