using System.Security.Claims;
using RAC.Api;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacImprovementDecisionTests
{
    private static ClaimsPrincipal User(string role) => new(new ClaimsIdentity(new[] {
        new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
        new Claim(ClaimTypes.Role, role) }, "test"));

    [Theory]
    [InlineData("APROVAR")]
    [InlineData("REJEITAR")]
    public void Records_review_without_financial_authority(string decision)
    {
        var review = RacImprovementDecision.Create("MEL-000001", "TRIAGEM", decision,
            "Justificativa humana documentada.", User(RacRoles.RiskReviewer), DateTimeOffset.UtcNow);
        Assert.Equal(decision, review.Decision);
        Assert.False(review.FinancialAuthorization);
    }

    [Fact]
    public void Rejects_operator_and_invalid_transition()
    {
        const string reason = "Justificativa humana documentada.";
        Assert.Throws<UnauthorizedAccessException>(() => RacImprovementDecision.Create(
            "MEL-000001", "TRIAGEM", "APROVAR", reason, User(RacRoles.Operator), DateTimeOffset.UtcNow));
        Assert.Throws<InvalidOperationException>(() => RacImprovementDecision.Create(
            "MEL-000001", "HOMOLOGADA", "APROVAR", reason, User(RacRoles.Administrator), DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => RacImprovementDecision.Create(
            "MEL-000001", "TRIAGEM", "APROVAR", "curta", User(RacRoles.Administrator), DateTimeOffset.UtcNow));
    }
}
