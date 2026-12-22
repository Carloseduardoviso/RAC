namespace RAC.Application;

/// <summary>
/// Assesses evidence from an isolated restore drill, not operational availability or authorization.
/// Checkpoint age is measured against the drill incident, never the backup file timestamp.
/// </summary>
public static class RacRecoveryObjectiveAssessment
{
    public sealed record Evidence(
        DateTimeOffset IncidentUtc,
        DateTimeOffset LatestKnownCheckpointUtc,
        DateTimeOffset RecoveredCheckpointUtc,
        int LatestKnownTick,
        int RecoveredTick,
        string ExpectedCheckpointSha256,
        string RecoveredCheckpointSha256,
        TimeSpan RecoveryDuration,
        bool SqlIntegrityVerified,
        bool EnginePaused,
        bool RiskLockPreserved,
        bool NoOrders);

    public sealed record Result(
        TimeSpan RecoveryPointAge,
        TimeSpan RecoveryDuration,
        int UnrecoveredTicks,
        bool RecoveryPointTargetMet,
        bool RecoveryTimeTargetMet,
        bool ControlsVerified)
    {
        public bool IsolatedObjectivesMet => RecoveryPointTargetMet && RecoveryTimeTargetMet && ControlsVerified;
        public bool OperationalHomologation => false;
    }

    public static Result Assess(Evidence evidence, TimeSpan rpoTarget, TimeSpan rtoTarget)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (rpoTarget <= TimeSpan.Zero || rtoTarget <= TimeSpan.Zero)
            throw new ArgumentException("Recovery objectives must be positive.");
        if (evidence.IncidentUtc == default || evidence.LatestKnownCheckpointUtc == default ||
            evidence.RecoveredCheckpointUtc == default ||
            evidence.RecoveredCheckpointUtc > evidence.LatestKnownCheckpointUtc ||
            evidence.LatestKnownCheckpointUtc > evidence.IncidentUtc ||
            evidence.RecoveredTick < 0 || evidence.LatestKnownTick < evidence.RecoveredTick ||
            evidence.RecoveryDuration <= TimeSpan.Zero ||
            !IsSha256(evidence.ExpectedCheckpointSha256) || !IsSha256(evidence.RecoveredCheckpointSha256))
            throw new ArgumentException("Inconsistent or incomplete recovery evidence.", nameof(evidence));

        var age = evidence.IncidentUtc - evidence.RecoveredCheckpointUtc;
        var integrity = string.Equals(evidence.ExpectedCheckpointSha256, evidence.RecoveredCheckpointSha256,
            StringComparison.OrdinalIgnoreCase);
        return new Result(age, evidence.RecoveryDuration,
            evidence.LatestKnownTick - evidence.RecoveredTick,
            age <= rpoTarget, evidence.RecoveryDuration <= rtoTarget,
            integrity && evidence.SqlIntegrityVerified && evidence.EnginePaused &&
            evidence.RiskLockPreserved && evidence.NoOrders);
    }

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
