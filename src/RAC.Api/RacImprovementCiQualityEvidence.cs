using RAC.Domain;

namespace RAC.Api;

// Normalized, caller-declared evidence; not a GitLab/SonarQube response schema or
// proof of artifact bytes, provider identity, authorization, or real analysis.
public static class RacImprovementCiQualityEvidence
{
    public enum Outcome { Unknown, Passed, Failed, Pending, Skipped }
    public enum AnalysisScope { Unknown, MergeRequest, Branch, Project }

    public sealed record Binding(Guid RequestId, string ProposalId, string ProposalDigest,
        long GitLabProjectId, long MergeRequestIid, long PipelineId, string CommitSha,
        string PipelineArtifactSha256, string SonarProjectKey, string SonarAnalysisId);

    public sealed record GitLabReceipt(Binding Binding, Outcome Pipeline);
    public sealed record SonarReceipt(Binding Binding, AnalysisScope Scope, Outcome QualityGate,
        Outcome Security, Outcome Coverage);

    internal static RacImprovementEvidencePreflight.Finding[] Inspect(
        RacImprovementTransitionRequestRecord request, Binding? expected,
        GitLabReceipt? ci, SonarReceipt? sonar, bool currentRequest)
    {
        var findings = new List<RacImprovementEvidencePreflight.Finding>();
        void Flag(string code, string description) => findings.Add(new(code, description));

        if (!MatchesRequest(request, expected))
        {
            Flag("CI_QUALITY_BINDING_INVALID", "Escopo declarado de CI e qualidade ausente ou incompatível.");
        }
        else
        {
            if (ci is null)
                Flag("CI_DECLARATION_MISSING", "Declaração de pipeline ausente.");
            else
            {
                if (ci.Binding != expected)
                    Flag("CI_DECLARATION_SCOPE_MISMATCH", "Pipeline não corresponde ao escopo declarado.");
                if (ci.Pipeline != Outcome.Passed)
                    Flag("CI_PIPELINE_NOT_PASSED", "Resultado aprovado de pipeline não declarado.");
            }

            if (sonar is null)
                Flag("SONAR_DECLARATION_MISSING", "Declaração de qualidade ausente.");
            else
            {
                if (sonar.Binding != expected)
                    Flag("SONAR_DECLARATION_SCOPE_MISMATCH", "Análise não corresponde ao escopo declarado.");
                if (sonar.Scope != AnalysisScope.MergeRequest)
                    Flag("SONAR_MR_SCOPE_REQUIRED", "Somente análise declarada do Merge Request específico é comparável.");
                if (sonar.QualityGate != Outcome.Passed)
                    Flag("SONAR_QUALITY_NOT_PASSED", "Quality Gate aprovado não declarado.");
                if (sonar.Security != Outcome.Passed)
                    Flag("SONAR_SECURITY_NOT_PASSED", "Critério de segurança aprovado não declarado.");
                if (sonar.Coverage != Outcome.Passed)
                    Flag("SONAR_COVERAGE_NOT_PASSED", "Critério de cobertura aprovado não declarado.");
            }
        }

        if (currentRequest && findings.Count == 0)
            Flag("CI_QUALITY_DECLARATIONS_MATCH_ONLY", "Declarações de CI e qualidade são consistentes entre si.");
        Flag("CI_QUALITY_PROVIDER_UNVERIFIED", "Origem, integridade dos artefatos e resultados reais de CI e qualidade não verificados.");
        return findings.ToArray();
    }

    private static bool MatchesRequest(RacImprovementTransitionRequestRecord request, Binding? scope) =>
        scope is not null &&
        scope.RequestId != Guid.Empty && scope.RequestId == request.Id &&
        Proposal(scope.ProposalId) && scope.ProposalId == request.ProposalId &&
        Hex(scope.ProposalDigest, 64, upper: true) && scope.ProposalDigest == request.ProposalDigest &&
        scope.GitLabProjectId > 0 && scope.MergeRequestIid > 0 && scope.PipelineId > 0 &&
        Hex(scope.CommitSha, 40, upper: false) && Hex(scope.PipelineArtifactSha256, 64, upper: true) &&
        Token(scope.SonarProjectKey, allowProjectPunctuation: true) &&
        Token(scope.SonarAnalysisId, allowProjectPunctuation: false);

    private static bool Proposal(string? value) =>
        value is { Length: 10 } && value.StartsWith("MEL-", StringComparison.Ordinal) &&
        value.AsSpan(4).IndexOfAnyExceptInRange('0', '9') < 0;

    private static bool Hex(string? value, int length, bool upper) =>
        value is not null && value.Length == length && value.Any(c => c != '0') &&
        value.All(c => char.IsAsciiDigit(c) || (upper ? c is >= 'A' and <= 'F' : c is >= 'a' and <= 'f'));

    private static bool Token(string? value, bool allowProjectPunctuation) =>
        value is { Length: > 0 and <= 128 } && char.IsAsciiLetterOrDigit(value[0]) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ||
            (allowProjectPunctuation && c is '.' or ':'));
}