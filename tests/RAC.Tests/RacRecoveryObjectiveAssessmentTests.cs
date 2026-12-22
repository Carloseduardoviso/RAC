using RAC.Application;
namespace RAC.Tests;

public sealed class RacRecoveryObjectiveAssessmentTests
{
    private static readonly DateTimeOffset Incident = new(2026, 12, 22, 15, 0, 0, TimeSpan.Zero);
    private static readonly string Digest = new('A', 64);
    private static RacRecoveryObjectiveAssessment.Evidence Valid() => new(
        Incident, Incident.AddMinutes(-1), Incident.AddMinutes(-30), 20, 17,
        Digest, Digest, TimeSpan.FromMinutes(5), true, true, true, true);

    [Fact]
    public void Measures_recovered_checkpoint_age_not_backup_file_age()
    {
        var result = RacRecoveryObjectiveAssessment.Assess(Valid(), TimeSpan.FromHours(24), TimeSpan.FromHours(1));
        Assert.True(result.IsolatedObjectivesMet);
        Assert.Equal(TimeSpan.FromMinutes(30), result.RecoveryPointAge);
        Assert.Equal(TimeSpan.FromMinutes(5), result.RecoveryDuration);
        Assert.Equal(3, result.UnrecoveredTicks);
        Assert.False(result.OperationalHomologation);
    }

    [Fact]
    public void Exceeding_either_target_fails_closed()
    {
        var evidence = Valid();
        Assert.False(RacRecoveryObjectiveAssessment.Assess(evidence, TimeSpan.FromMinutes(29), TimeSpan.FromHours(1)).IsolatedObjectivesMet);
        Assert.False(RacRecoveryObjectiveAssessment.Assess(evidence, TimeSpan.FromHours(24), TimeSpan.FromMinutes(4)).IsolatedObjectivesMet);
        Assert.True(RacRecoveryObjectiveAssessment.Assess(evidence, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(5)).IsolatedObjectivesMet);
    }

    [Theory]
    [InlineData("integrity")]
    [InlineData("paused")]
    [InlineData("lock")]
    [InlineData("orders")]
    [InlineData("digest")]
    public void Reconciliation_and_financial_guards_are_mandatory(string failure)
    {
        var evidence = Valid();
        evidence = failure switch
        {
            "integrity" => evidence with { SqlIntegrityVerified = false },
            "paused" => evidence with { EnginePaused = false },
            "lock" => evidence with { RiskLockPreserved = false },
            "orders" => evidence with { NoOrders = false },
            "digest" => evidence with { RecoveredCheckpointSha256 = new string('B', 64) },
            _ => throw new ArgumentOutOfRangeException(nameof(failure))
        };
        var result = RacRecoveryObjectiveAssessment.Assess(evidence, TimeSpan.FromHours(24), TimeSpan.FromHours(1));
        Assert.False(result.IsolatedObjectivesMet);
        Assert.False(result.OperationalHomologation);
    }

    [Theory]
    [InlineData("future")]
    [InlineData("ordering")]
    [InlineData("ticks")]
    [InlineData("digest")]
    [InlineData("elapsed")]
    [InlineData("target")]
    public void Invalid_evidence_cannot_be_promoted_to_success(string failure)
    {
        var evidence = Valid();
        evidence = failure switch
        {
            "future" => evidence with { LatestKnownCheckpointUtc = Incident.AddSeconds(1) },
            "ordering" => evidence with { RecoveredCheckpointUtc = Incident },
            "ticks" => evidence with { RecoveredTick = evidence.LatestKnownTick + 1 },
            "digest" => evidence with { ExpectedCheckpointSha256 = "not-a-digest" },
            "elapsed" => evidence with { RecoveryDuration = TimeSpan.Zero },
            _ => evidence
        };
        Assert.Throws<ArgumentException>(() => RacRecoveryObjectiveAssessment.Assess(evidence,
            failure == "target" ? TimeSpan.Zero : TimeSpan.FromHours(24), TimeSpan.FromHours(1)));
    }
}
