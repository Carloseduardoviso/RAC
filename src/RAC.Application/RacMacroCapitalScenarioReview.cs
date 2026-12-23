using System.Security.Cryptography;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

/// <summary>
/// Point-in-time historical macro context for an existing declared hypothetical CAPITAL projection.
/// No forecast, derived scenario assumption, source authentication, portfolio or risk change.
/// </summary>
public static class RacMacroCapitalScenarioReview
{
    public sealed record Request(string Mode,DateTimeOffset AsOfUtc,int MaximumCapitalAgeMinutes,int MaximumMacroAgeDays,
        IReadOnlyList<string> AllowedDeclaredSourceIds,IReadOnlyList<RacMacroVintageSnapshot.Requirement> MacroRequirements,
        IReadOnlyList<RacMacroVintageSnapshot.Vintage> MacroVintages,RacCapitalReinvestmentPlanning.ProjectionRequest Projection);

    public sealed record Result(string Status,string CapitalStatus,string MacroEvidenceSha256,string? CapitalEvidenceSha256,
        string EvidenceSha256,IReadOnlyList<RacMacroVintageSnapshot.Vintage> MacroContext,
        RacFinancialGoalReport? HypotheticalProjection,IReadOnlyList<string> Findings)
    {
        public bool TradingAuthorized=>false;
        public bool TransferAuthorized=>false;
        public bool RiskIncreaseAuthorized=>false;
        public bool ParametersChanged=>false;
        public bool ForecastGenerated=>false;
        public bool MacroSourceAuthenticated=>false;
        public bool RecommendationProvided=>false;
        public bool ReturnGuaranteed=>false;
    }

    public static Result Evaluate(Request request,PaperAccount account,IReadOnlyList<PaperFill> fills,
        IReadOnlyList<PaperPosition> positions,RacTreasuryAccount treasury,IReadOnlyList<RacTreasuryCommitment> commitments,
        RacCapitalReinvestmentPlanning.Policy policy)
    {
        ArgumentNullException.ThrowIfNull(request);
        if(request.Mode!="SYNTHETIC_ONLY"||request.AsOfUtc==default||request.MaximumCapitalAgeMinutes is <1 or >43200||
            request.MaximumMacroAgeDays is <1 or >366||request.AllowedDeclaredSourceIds is null||
            request.AllowedDeclaredSourceIds.Count is <1 or >64||request.MacroRequirements is null||
            request.MacroRequirements.Count is <2 or >32||request.MacroVintages is null||request.MacroVintages.Count>10000||
            request.Projection is null)
            throw new ArgumentException("Invalid synthetic macro capital review boundary.");

        var asOf=request.AsOfUtc.ToUniversalTime();
        var sources=request.AllowedDeclaredSourceIds.ToArray();
        if(sources.Any(id=>!RacTreasuryPlanning.ValidId(id))||
            sources.Distinct(StringComparer.Ordinal).Count()!=sources.Length)
            throw new ArgumentException("Invalid declared macro source scope.");
        var allowed=sources.ToHashSet(StringComparer.Ordinal);
        var requirements=request.MacroRequirements.ToArray();
        if(requirements.Any(r=>r?.Series is null||!allowed.Contains(r.Series.SourceId))||
            !requirements.Any(r=>r.Series.Indicator=="INFLATION")||
            !requirements.Any(r=>r.Series.Indicator=="INTEREST_RATE"))
            throw new ArgumentException("Declared inflation and interest rate requirements within source scope are required.");

        var macro=RacMacroVintageSnapshot.Build(requirements,request.MacroVintages,asOf);
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        if(!macro.Complete)
            findings.Add("MACRO_INCOMPLETE");
        else if(macro.Values.GroupBy(v=>v.Series.Id,StringComparer.Ordinal)
            .Any(g=>IsStale(g.MaxBy(v=>v.PeriodStart)!,asOf,request.MaximumMacroAgeDays)))
            findings.Add("MACRO_STALE");

        // This is supplemental context only. Preserve the independent Stage12
        // assessment even when macro is missing; do not project in that case.
        // When macro is present, use the caller's unchanged hypothetical inputs.
        var capital=RacCapitalReinvestmentPlanning.Evaluate(account,fills,positions,treasury,commitments,
            policy,asOf,TimeSpan.FromMinutes(request.MaximumCapitalAgeMinutes),
            findings.Count==0?request.Projection:null);
        if(capital.Status!="RESEARCH_PLANNING_ONLY"||
            (findings.Count==0&&capital.HypotheticalProjection is null))
            findings.Add("CAPITAL_PRECONDITIONS_BLOCKED");

        var complete=findings.Count==0;
        var status=complete?"DECLARED_CAPITAL_SCENARIO_CONTEXT_ONLY":"MACRO_CAPITAL_CONTEXT_ABSTAIN";
        var orderedFindings=findings.ToArray();
        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema="RAC_SYNTHETIC_MACRO_CAPITAL_CONTEXT_V1",AsOfUtc=asOf,request.MaximumCapitalAgeMinutes,request.MaximumMacroAgeDays,
            DeclaredSources=sources.OrderBy(x=>x,StringComparer.Ordinal),
            MacroEvidenceSha256=macro.EvidenceSha256,CapitalEvidenceSha256=capital.EvidenceSha256,
            CapitalStatus=capital.Status,Status=status,Findings=orderedFindings
        })));
        return new(status,capital.Status,macro.EvidenceSha256,capital.EvidenceSha256,hash,
            complete?Array.AsReadOnly(macro.Values.ToArray()):Array.Empty<RacMacroVintageSnapshot.Vintage>(),
            complete?capital.HypotheticalProjection:null,Array.AsReadOnly(orderedFindings));
    }

    // Freshness must hold for both the release and reference-period closure.
    // Recent publication of an old period does not make the period current.
    private static bool IsStale(RacMacroVintageSnapshot.Vintage value,DateTimeOffset asOf,int maximumAgeDays)
    {
        var periodEnd=value.PeriodStart.AddMonths(value.Series.Frequency=="MONTHLY"?1:3);
        var closedUtc=new DateTimeOffset(periodEnd.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero);
        var maximumAge=TimeSpan.FromDays(maximumAgeDays);
        return asOf-value.AvailableUtc>maximumAge||asOf-closedUtc>maximumAge;
    }
}
