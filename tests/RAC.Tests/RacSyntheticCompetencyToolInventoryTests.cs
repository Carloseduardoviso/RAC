using System.Text.Json;
using RAC.Application;
using Inventory = RAC.Application.RacSyntheticCompetencyToolInventory;

namespace RAC.Tests;

public sealed class RacSyntheticCompetencyToolInventoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Artifact = new('A', 64);
    private static readonly string Member = "synthetic-specialist-a";
    private const string Role = "MARKET_DISCOVERY";
    private const string Version = "v1";
    private static readonly RacOrganizationTrainingPolicy.Plan Plan = RacOrganizationTrainingPolicy.Create(Member, Role);
    private static readonly Inventory.Request Request = new(Member, Role, Plan.PlanId, Now, true);
    private static readonly Inventory.Requirement[] Requirements = Plan.RequiredModules.Select((module, i) =>
        new Inventory.Requirement(module, $"synthetic-tool-{i}", Version, Artifact)).ToArray();
    private static readonly Inventory.Evidence[] Evidence = Requirements.Select((r, i) =>
        new Inventory.Evidence(Member, Role, Plan.PlanId, r.ModuleId, r.ToolId, r.Version, r.ArtifactSha256,
            "TRAINING_ISOLATED", new string((char)('1' + i), 64), Now.AddDays(-2),
            Now.AddDays(-1), Now.AddDays(5), false)).ToArray();

    private static Inventory.Result Build(IReadOnlyList<Inventory.Requirement> requirements,
        IReadOnlyList<Inventory.Evidence> evidence) => Inventory.Build(Request, requirements, evidence);

    private static void AssertNoAuthority(Inventory.Result result)
    {
        Assert.False(result.IndependentEvidenceAuthenticated);
        Assert.False(result.ToolHomologationVerified);
        Assert.False(result.ToolUseAuthorized);
        Assert.False(result.CertificationAuthorized);
        Assert.False(result.ActivationAuthorized);
        Assert.False(result.RoleChangeAuthorized);
        Assert.False(result.HiringAuthorized);
    }

    [Fact]
    public void ExactCanonicalCurriculumAndDeclaredToolEvidenceProvideOnlyDocumentaryCoverage()
    {
        var result = Build(Requirements, Evidence);
        Assert.Equal("SYNTHETIC_TOOL_DOCUMENTARY_COVERAGE_ONLY", result.Status);
        Assert.Equal(Plan.RequiredModules.Count, result.ExpectedModuleCount);
        Assert.Equal(Plan.RequiredModules.Count, result.FullyCoveredModuleCount);
        Assert.Equal(Requirements.Length, result.ExpectedToolBindingCount);
        Assert.Equal(Requirements.Length, result.CoveredToolBindingCount);
        Assert.Equal(Plan.RequiredModules.Order(StringComparer.Ordinal), result.Modules.Select(x => x.ModuleId));
        Assert.All(result.Modules, module =>
        {
            Assert.Equal(1, module.RequiredToolCount);
            Assert.Equal(1, module.CoveredToolCount);
            Assert.Empty(module.Findings);
        });
        AssertNoAuthority(result);
    }

    [Fact]
    public void MissingDeclarationAndMissingEvidenceDoNotShrinkCanonicalDenominator()
    {
        var result = Build(Requirements.Skip(1).ToArray(), Evidence.Skip(2).ToArray());
        Assert.Equal("INCOMPLETE_SYNTHETIC_TOOL_INVENTORY", result.Status);
        Assert.Equal(Plan.RequiredModules.Count, result.ExpectedModuleCount);
        Assert.Equal(Plan.RequiredModules.Count - 2, result.FullyCoveredModuleCount);
        var noDeclaration = Assert.Single(result.Modules, x => x.ModuleId == Requirements[0].ModuleId);
        Assert.Contains("TOOL_REQUIREMENT_NOT_DECLARED", noDeclaration.Findings);
        var noEvidence = Assert.Single(result.Modules, x => x.ModuleId == Requirements[1].ModuleId);
        Assert.Contains("TOOL_EVIDENCE_MISSING", noEvidence.Findings);
        AssertNoAuthority(result);
    }

    [Fact]
    public void VersionArtifactEnvironmentAndExactSubjectBindingCannotBeSubstituted()
    {
        foreach (var changed in new[] { Evidence[0] with { Version = "v2" },
            Evidence[0] with { ArtifactSha256 = new('F', 64) },
            Evidence[0] with { Environment = "PRODUCTION" } })
        {
            var result = Build(Requirements, Evidence.Skip(1).Append(changed).ToArray());
            Assert.Equal("INCOMPLETE_SYNTHETIC_TOOL_INVENTORY", result.Status);
            Assert.Equal(Requirements.Length - 1, result.CoveredToolBindingCount);
            AssertNoAuthority(result);
        }
        foreach (var changed in new[] { Evidence[0] with { MemberId = "synthetic-other" },
            Evidence[0] with { Role = "CAPITAL_ANALYSIS" }, Evidence[0] with { PlanId = new('F', 64) },
            Evidence[0] with { ModuleId = "UNKNOWN_MODULE" }, Evidence[0] with { ToolId = "synthetic-other-tool" } })
            Assert.Throws<ArgumentException>(() => Build(Requirements, Evidence.Skip(1).Append(changed).ToArray()));
    }

    [Fact]
    public void RevokedExpiredFutureAndUnreviewedEvidenceAreNotCounted()
    {
        foreach (var changed in new[] { Evidence[0] with { Revoked = true },
            Evidence[0] with { ValidUntilUtc = Now }, Evidence[0] with { ReviewedUtc = Now.AddSeconds(1) },
            Evidence[0] with { ReviewedUtc = Now.AddDays(-3) }, Evidence[0] with { ValidUntilUtc = Now.AddDays(100) } })
        {
            var result = Build(Requirements, Evidence.Skip(1).Append(changed).ToArray());
            Assert.Equal("INCOMPLETE_SYNTHETIC_TOOL_INVENTORY", result.Status);
            Assert.Equal(Requirements.Length - 1, result.CoveredToolBindingCount);
            AssertNoAuthority(result);
        }
    }

    [Fact]
    public void DuplicateConflictingOrCaseAliasToolBindingsCannotMasqueradeAsCoverage()
    {
        Assert.Throws<ArgumentException>(() => Build(Requirements.Append(Requirements[0]).ToArray(), Evidence));
        Assert.Throws<ArgumentException>(() => Build(Requirements.Append(Requirements[0] with { Version = "v2" }).ToArray(), Evidence));
        Assert.Throws<ArgumentException>(() => Build(Requirements.Append(Requirements[0] with { ToolId = Requirements[0].ToolId.ToUpperInvariant() }).ToArray(), Evidence));
        var conflict = Build(Requirements, Evidence.Append(Evidence[0] with { Revoked = true }).ToArray());
        Assert.Equal("INCOMPLETE_SYNTHETIC_TOOL_INVENTORY", conflict.Status);
        Assert.Equal(Requirements.Length - 1, conflict.CoveredToolBindingCount);
        var duplicate = Build(Requirements, Evidence.Append(Evidence[0]).ToArray());
        Assert.Equal(Requirements.Length - 1, duplicate.CoveredToolBindingCount);
        AssertNoAuthority(conflict);
        AssertNoAuthority(duplicate);
    }

    [Fact]
    public void EvidenceCannotBorrowSameSourceDigestAcrossDistinctBindings()
    {
        var reused = Evidence[1] with { SourceEvidenceSha256 = Evidence[0].SourceEvidenceSha256 };
        var result = Build(Requirements, Evidence.Where((_, i) => i != 1).Append(reused).ToArray());
        Assert.Equal("INCOMPLETE_SYNTHETIC_TOOL_INVENTORY", result.Status);
        Assert.Equal(Requirements.Length - 2, result.CoveredToolBindingCount);
        AssertNoAuthority(result);
    }

    [Fact]
    public void CanonicalDigestBindsToolEvidenceAndCurrentScopeWithoutLeakingIdentifiers()
    {
        var original = Build(Requirements, Evidence);
        Assert.Equal(64, original.EvidenceSha256.Length);
        var offset = TimeSpan.FromHours(-4);
        var reversed = Evidence.Reverse().Select(e => e with { ObservedUtc = e.ObservedUtc.ToOffset(offset),
            ReviewedUtc = e.ReviewedUtc.ToOffset(offset), ValidUntilUtc = e.ValidUntilUtc.ToOffset(offset) }).ToArray();
        Assert.Equal(original.EvidenceSha256, Build(Requirements.Reverse().ToArray(), reversed).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Build(Requirements,
            Evidence.Skip(1).Append(Evidence[0] with { Revoked = true }).ToArray()).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Inventory.Build(Request with { AsOfUtc = Now.AddMinutes(1) }, Requirements, Evidence).EvidenceSha256);
        foreach (var result in new[] { original, Build(Requirements, []) })
        {
            var json = JsonSerializer.Serialize(result);
            foreach (var identifier in new[] { Member, Plan.PlanId, Requirements[0].ToolId, Artifact, Evidence[0].SourceEvidenceSha256 })
                Assert.DoesNotContain(identifier, json, StringComparison.Ordinal);
            AssertNoAuthority(result);
        }
    }

    [Fact]
    public void InvalidNonSyntheticSubjectPlanAndBoundariesAreRejected()
    {
        Assert.Throws<ArgumentException>(() => Inventory.Build(Request with { SyntheticMode = false }, Requirements, Evidence));
        Assert.Throws<ArgumentException>(() => Inventory.Build(Request with { MemberId = "daniel" }, Requirements, Evidence));
        Assert.Throws<ArgumentException>(() => Inventory.Build(Request with { Role = "COORDINATION" }, Requirements, Evidence));
        Assert.Throws<ArgumentException>(() => Inventory.Build(Request with { PlanId = new('F', 64) }, Requirements, Evidence));
        Assert.Throws<ArgumentException>(() => Inventory.Build(Request with { AsOfUtc = default }, Requirements, Evidence));
        Assert.Throws<ArgumentException>(() => Build(Requirements.Append(Requirements[0] with { ModuleId = "FOREIGN_MODULE" }).ToArray(), Evidence));
        Assert.Throws<ArgumentException>(() => Build(Enumerable.Repeat(Requirements[0], 257).ToArray(), []));
        Assert.Throws<ArgumentException>(() => Build(Requirements, Enumerable.Repeat(Evidence[0], 257).ToArray()));
        Assert.Throws<ArgumentException>(() => Build(Requirements, Evidence.Skip(1).Append(Evidence[0] with { SourceEvidenceSha256 = "bad" }).ToArray()));
    }

    [Fact]
    public void MultipleDeclaredToolsPerModuleRequireAllExactBindings()
    {
        var extra = Requirements[0] with { ToolId = "synthetic-additional-tool" };
        var result = Build(Requirements.Append(extra).ToArray(), Evidence);
        var module = Assert.Single(result.Modules, x => x.ModuleId == extra.ModuleId);
        Assert.Equal(2, module.RequiredToolCount);
        Assert.Equal(1, module.CoveredToolCount);
        Assert.Contains("TOOL_EVIDENCE_MISSING", module.Findings);
        Assert.Equal(Plan.RequiredModules.Count - 1, result.FullyCoveredModuleCount);
        var extraEvidence = Evidence[0] with { ToolId = extra.ToolId, SourceEvidenceSha256 = new('9', 64) };
        var complete = Build(Requirements.Append(extra).ToArray(), Evidence.Append(extraEvidence).ToArray());
        Assert.Equal("SYNTHETIC_TOOL_DOCUMENTARY_COVERAGE_ONLY", complete.Status);
        Assert.Equal(Requirements.Length + 1, complete.CoveredToolBindingCount);
        AssertNoAuthority(complete);
    }
}
