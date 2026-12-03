using RAC.Api.Security;

namespace RAC.Tests;

public sealed class RacAgentCompetenciesTests
{
    [Fact]
    public void CapabilityMatrixCannotBeMutatedByConsumers()
    {
        var permissions = RacAgentCompetencies.For("ana", "COORDINATION");
        var list = Assert.IsAssignableFrom<IList<string>>(permissions);
        Assert.Throws<NotSupportedException>(() => list[0] = RacAgentCompetencies.Risk);
        Assert.False(RacAgentCompetencies.Has("ana", "COORDINATION", RacAgentCompetencies.Risk));
    }

    [Fact]
    public void AnaReceivesOnlyCoordinationCapabilities()
    {
        var permissions = RacAgentCompetencies.For("ana", "COORDINATION");
        Assert.Contains(RacAgentCompetencies.Coordination, permissions);
        Assert.Contains(RacAgentCompetencies.CollectiveReview, permissions);
        Assert.Contains(RacAgentCompetencies.OrganizationLifecycleReview, permissions);
        Assert.Contains(RacAgentCompetencies.ScientificAssessment, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.Research, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.Risk, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.EvidenceInspect, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.BibliographyInspect, permissions);
    }

    [Fact]
    public void RebecaReceivesResearchAndEvidenceCapabilitiesOnly()
    {
        var permissions = RacAgentCompetencies.For("rebeca", "RESEARCH");
        Assert.Contains(RacAgentCompetencies.Research, permissions);
        Assert.Contains(RacAgentCompetencies.EvidenceInspect, permissions);
        Assert.Contains(RacAgentCompetencies.BibliographyInspect, permissions);
        Assert.Contains(RacAgentCompetencies.ScientificAssessment, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.Coordination, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.Risk, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.RiskAssessment, permissions);
    }

    [Fact]
    public void CarlosReceivesRiskAndEvidenceCapabilitiesOnly()
    {
        var permissions = RacAgentCompetencies.For("carlos", "RISK");
        Assert.Contains(RacAgentCompetencies.Risk, permissions);
        Assert.Contains(RacAgentCompetencies.RiskAssessment, permissions);
        Assert.Contains(RacAgentCompetencies.EvidenceInspect, permissions);
        Assert.Contains(RacAgentCompetencies.ScientificAssessment, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.Coordination, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.Research, permissions);
        Assert.DoesNotContain(RacAgentCompetencies.BibliographyInspect, permissions);
    }

    [Theory]
    [InlineData("ana", "RISK")]
    [InlineData("rebeca", "COORDINATION")]
    [InlineData("carlos", "RESEARCH")]
    [InlineData("unknown", "ADMIN")]
    [InlineData(null, "COORDINATION")]
    [InlineData("ana", null)]
    public void UnknownOrMismatchedIdentityFailsClosed(string? id, string? role)
    {
        Assert.Empty(RacAgentCompetencies.For(id, role));
        Assert.False(RacAgentCompetencies.Has(id, role, RacAgentCompetencies.Coordination));
    }
}
