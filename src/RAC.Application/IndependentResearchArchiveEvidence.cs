using System.Security.Cryptography;
using System.Text;
namespace RAC.Application;

// Integrity binding only; archive origin and freeze registration require independent audit.
public static class IndependentResearchArchiveEvidence
{
    public sealed record Record(string ExecutionId,string FreezeId,string SourceSha256,
        IndependentResearchGate.Evidence Evidence,string Digest)
    {
        public bool TradingAuthorized=>false;
    }
    public static Record Replay(ResearchExperimentPlan.Row row,DateOnly month,byte[] archive,string sha256,
        string historicalManifestId,DateTimeOffset frozenAt,DateTimeOffset asOf,CancellationToken ct=default,IndependentResearchWindow? window=null)
    {
        window ??= IndependentResearchWindow.V1;
        if(!window.ContainsMonth(month) ||
            month.AddMonths(1)>DateOnly.FromDateTime(asOf.UtcDateTime))
            throw new ArgumentException("Independent month is not complete.");
        var freeze=IndependentResearchFreeze.Create(row,ResearchExperimentReplay.HistoricalEngineVersion,historicalManifestId,frozenAt,window ?? IndependentResearchWindow.V1);
        var execution=ExecutionIdentity(row,sha256,month,freeze,window ?? IndependentResearchWindow.V1);
        ct.ThrowIfCancellationRequested();
        var data=GabrielHistoricalArchiveReader.Read(row.Symbol,month.Year,month.Month,archive,sha256);
        var evidence=IndependentResearchGate.ReplayMonth(month,row,data,ct,window);
        return new(execution,freeze,sha256.ToUpperInvariant(),evidence,Digest(execution,freeze,evidence));
    }
    // Checks the record against its expected configuration and frozen identity.
    // Does not substitute for replaying an independently sourced archive.
    public static bool Verify(Record record,ResearchExperimentPlan.Row row,string historicalManifestId,DateTimeOffset frozenAt,IndependentResearchWindow? window=null)
    {
        try
        {
            var freeze=IndependentResearchFreeze.Create(row,ResearchExperimentReplay.HistoricalEngineVersion,historicalManifestId,frozenAt,window ?? IndependentResearchWindow.V1);
            var e=record.Evidence;
            var execution=ExecutionIdentity(row,record.SourceSha256,e.Month,freeze,window ?? IndependentResearchWindow.V1);
            return (window ?? IndependentResearchWindow.V1).ContainsMonth(e.Month)
                && e.Cost==(row.Parameters.FeePctPerSide+row.Parameters.SlippagePctPerSide)/100
                && e.Trades>=0 && e.Profit>=0 && e.Loss>=0 && e.DrawdownPct>=0 && e.DrawdownPct<=100
                && (e.Trades!=0 || (e.Profit==0 && e.Loss==0))
                && string.Equals(record.FreezeId,freeze,StringComparison.Ordinal)
                && string.Equals(record.ExecutionId,execution,StringComparison.Ordinal)
                && string.Equals(record.Digest,Digest(execution,freeze,e),StringComparison.Ordinal);
        }
        catch(ArgumentException){return false;}
    }
    public static string ExecutionIdentity(ResearchExperimentPlan.Row row,string sha256,DateOnly month,string freeze,IndependentResearchWindow window)
    {
        var legacy=ResearchExperimentExecutionIdentity.Create(row,sha256,month,ResearchExperimentReplay.HistoricalEngineVersion);
        if(window==IndependentResearchWindow.V1)return legacy;
        if(window!=IndependentResearchWindow.V2 || freeze.Length!=64 || !freeze.All(Uri.IsHexDigit))throw new ArgumentException("Invalid versioned identity.");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"RAC:INDEPENDENT:EXECUTION:V2|{legacy}|{freeze.ToUpperInvariant()}")));
    }
    public static string Digest(string execution,string freeze,IndependentResearchGate.Evidence evidence)
    {
        if(new[]{execution,freeze}.Any(x=>x is null||x.Length!=64||!x.All(Uri.IsHexDigit)))
            throw new ArgumentException("Invalid evidence identity.");
        var canonical=FormattableString.Invariant($"RAC:INDEPENDENT:V1|{execution.ToUpperInvariant()}|{freeze.ToUpperInvariant()}|{evidence.Month:yyyy-MM-dd}|{evidence.Cost:G29}|{evidence.Trades}|{evidence.Profit:G29}|{evidence.Loss:G29}|{evidence.DrawdownPct:G29}|{(evidence.Unresolved?1:0)}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
