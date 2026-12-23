using System.Globalization;
using System.Text.RegularExpressions;

namespace RAC.Api;

/// <summary>Immutable operator-declared local model registry for the fixed
/// Ana checklist task, not measured quality, licensing or runtime attestation.
/// No socket, configuration write, dynamic prompt or automatic failover.</summary>
internal sealed class RacLocalChecklistModelRegistry
{
    private const string Prefix=RacAnaLocalChecklistEndpoints.Prefix;
    private static readonly Regex NamePattern=new(
        @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}:[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex DigestPattern=new(@"\A[a-f0-9]{64}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly HashSet<string> Keys=new(StringComparer.Ordinal)
        { "Name","Digest","Task","QualityBasisPoints","LatencyMilliseconds","ContextTokens","CapacitySlots" };
    private sealed record Candidate(string Name,string Digest,int Quality,int Latency,int Context,int Slots);
    private readonly Candidate[] candidates;
    private readonly bool legacy;

    private RacLocalChecklistModelRegistry(bool legacy,Candidate[] candidates,Candidate selected)
    {
        this.legacy=legacy;
        this.candidates=candidates;
        SelectedModel=selected.Name;
    }

    internal string SelectedModel { get; }
    internal IReadOnlyDictionary<string,string> Pins() =>
        candidates.Where(x=>x.Name==SelectedModel).ToDictionary(x=>x.Name,x=>x.Digest,StringComparer.Ordinal);

    private static bool Eligible(Candidate candidate) =>
        candidate.Quality>0&&candidate.Latency<=10000&&candidate.Context>=1024&&candidate.Slots==1;

    internal object Projection() => new
    {
        Source=legacy?"LEGACY_PIN":"OPERATOR_DECLARED",
        SelectedModel,
        Models=candidates.Select(x=>new
        {
            Model=x.Name,
            Task="ANA_CHECKLIST",
            QualityBasisPoints=legacy?(int?)null:x.Quality,
            LatencyMilliseconds=legacy?(int?)null:x.Latency,
            ContextTokens=legacy?(int?)null:x.Context,
            CapacitySlots=legacy?(int?)null:x.Slots,
            Eligible=legacy||Eligible(x),
            Selected=x.Name==SelectedModel
        }).ToArray(),
        ExternalTokens=0,
        MeasurementsVerified=false,
        LicenseVerified=false,
        ServerAttested=false,
        ExecutionAuthorized=false,
        TradingAuthorized=false
    };

    internal bool Equivalent(RacLocalChecklistModelRegistry? other) =>
        other is not null&&legacy==other.legacy&&SelectedModel==other.SelectedModel&&
        candidates.SequenceEqual(other.candidates);

    private static bool ValidPin(string? name,string? digest) =>
        name is not null&&NamePattern.IsMatch(name)&&
        !name.Contains("cloud",StringComparison.OrdinalIgnoreCase)&&
        digest is not null&&DigestPattern.IsMatch(digest);

    private static bool Integer(string? text,int min,int max,out int value)
    {
        return int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out value)&&
            value>=min&&value<=max&&text==value.ToString(CultureInfo.InvariantCulture);
    }

    internal static RacLocalChecklistModelRegistry? Read(IConfiguration config)
    {
        var name=config[Prefix+"Model"];
        var digest=config[Prefix+"ModelDigest"];
        var section=config.GetSection(Prefix+"Models");
        var entries=section.GetChildren().Take(17).ToArray();
        if(section.Value is not null)return null;
        if(entries.Length==0)
        {
            if(!ValidPin(name,digest))return null;
            // Legacy selection intentionally retains the pre-registry behavior.
            var candidate=new Candidate(name!,digest!,0,0,1024,1);
            return new(true,[candidate],candidate);
        }
        if(entries.Length>16||name is not null||digest is not null)return null;

        var candidates=new List<Candidate>();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(var i=0;i<entries.Length;i++)
        {
            var entry=entries.SingleOrDefault(x=>x.Key==i.ToString(CultureInfo.InvariantCulture));
            if(entry is null||entry.Value is not null)return null;
            var fields=entry.GetChildren().Take(Keys.Count+1).ToArray();
            if(fields.Length!=Keys.Count||!Keys.SetEquals(fields.Select(x=>x.Key))||
                fields.Any(x=>x.Value is null||x.GetChildren().Any()))
                return null;
            var candidateName=entry["Name"];
            var candidateDigest=entry["Digest"];
            if(!ValidPin(candidateName,candidateDigest)||!names.Add(candidateName!)||
                entry["Task"]!="ANA_CHECKLIST"||
                !Integer(entry["QualityBasisPoints"],0,10000,out var quality)||
                !Integer(entry["LatencyMilliseconds"],1,120000,out var latency)||
                !Integer(entry["ContextTokens"],256,8192,out var context)||
                !Integer(entry["CapacitySlots"],0,1,out var slots))
                return null;
            candidates.Add(new(candidateName!,candidateDigest!,quality,latency,context,slots));
        }
        // Eligibility is declared and bounded by the unchanged gateway limits.
        // The actual probe/generation still uses exactly one selected pin;
        // a runtime failure does not trigger a new selection or lower-ranked call.
        var selected=candidates.Where(Eligible)
            .OrderByDescending(x=>x.Quality).ThenBy(x=>x.Latency).ThenBy(x=>x.Name,StringComparer.Ordinal)
            .FirstOrDefault();
        return selected is null?null:new(false,candidates.ToArray(),selected);
    }
}