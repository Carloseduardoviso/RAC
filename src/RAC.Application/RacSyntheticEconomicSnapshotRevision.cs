using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Retrospective comparison of two explicitly declared fictional economic snapshots.
/// Values are integer minor units, not forecasts, advice, or actual balances.</summary>
public static class RacSyntheticEconomicSnapshotRevision
{
    private const long Max=1000000000000L;
    public sealed record Snapshot(string Id,int Version,string Currency,DateOnly PeriodStart,DateOnly PeriodEnd,
        long Assets,long Liabilities,long Income,long Expenses,string SourceId)
    {
        public long NetAssets=>Assets-Liabilities;
        public long NetFlow=>Income-Expenses;
    }
    public sealed record Report(Snapshot Previous,Snapshot Revised,string EvidenceSha256)
    {
        public long AssetDifference=>Revised.Assets-Previous.Assets;
        public long LiabilityDifference=>Revised.Liabilities-Previous.Liabilities;
        public long IncomeDifference=>Revised.Income-Previous.Income;
        public long ExpenseDifference=>Revised.Expenses-Previous.Expenses;
        public long NetAssetsDifference=>Revised.NetAssets-Previous.NetAssets;
        public long NetFlowDifference=>Revised.NetFlow-Previous.NetFlow;
        public bool LiveDataVerified=>false;
        public bool PredictionProvided=>false;
        public bool RecommendationProvided=>false;
    }
    public static Report Compare(string mode,Snapshot previous,Snapshot revised,DateOnly asOf)
    {
        if(mode!="SYNTHETIC_ONLY")throw new ArgumentException("Fictional declarations only.");
        Validate(previous,asOf);Validate(revised,asOf);
        if(previous.Id!=revised.Id||previous.Currency!=revised.Currency||
            previous.PeriodStart!=revised.PeriodStart||previous.PeriodEnd!=revised.PeriodEnd||
            revised.Version!=previous.Version+1)
            throw new ArgumentException("Consecutive revisions of the same fictional period required.");
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_ECONOMIC_SNAPSHOT_REVISION_V1",AsOf=asOf,Previous=previous,Revised=revised})));
        return new(previous,revised,digest);
    }
    private static void Validate(Snapshot s,DateOnly asOf)
    {
        if(s is null||!DemoId(s.Id)||!DemoId(s.SourceId)||s.Version is <1 or >1000000||
            s.Currency is not {Length:3}||s.Currency.Any(c=>c is <'A' or >'Z')||
            s.PeriodStart==default||s.PeriodStart>s.PeriodEnd||s.PeriodEnd>asOf||
            s.PeriodEnd.DayNumber-s.PeriodStart.DayNumber>365||
            s.Assets is <0 or >Max||s.Liabilities is <0 or >Max||s.Income is <0 or >Max||
            s.Expenses is <0 or >Max)
            throw new ArgumentException("Invalid bounded fictional snapshot.");
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
