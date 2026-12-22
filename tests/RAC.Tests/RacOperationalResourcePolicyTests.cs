using RAC.Application;

namespace RAC.Tests;

public sealed class RacOperationalResourcePolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static RacOperationalResourcePolicy.Limits Limits(bool gpu = true) =>
        new(TimeSpan.FromMinutes(5), 80m, 85m, 90m, 75m, 80m, 10, gpu);
    private static RacOperationalResourcePolicy.Snapshot Snapshot() =>
        new("local-monitor", Now.AddMinutes(-1), 40m, 50m, 60m, 45m, 30m, 3, 2, 1);
    private static RacOrganizationCapacityPolicy.Limits CapacityLimits() =>
        new(100, 5, TimeSpan.FromHours(1), 2);
    private static RacOrganizationCapacityPolicy.Snapshot Capacity() =>
        new(60, 20, 2, 1, 4, 2, Now.AddHours(-2));

    private static RacOperationalResourcePolicy.Assessment Evaluate(
        RacOperationalResourcePolicy.Snapshot snapshot,
        RacOperationalResourcePolicy.Limits? limits = null,
        RacOrganizationCapacityPolicy.Snapshot? capacity = null,
        long requestedBudget = 100) =>
        RacOperationalResourcePolicy.Evaluate(limits ?? Limits(), snapshot,
            CapacityLimits(), capacity ?? Capacity(), Now, requestedBudget);

    [Fact]
    public void HealthyEvidenceRetainsBudgetBoundedPlanningWithoutAuthorizingExecution()
    {
        var result = Evaluate(Snapshot());
        Assert.Equal("HEADROOM", result.ResourceState);
        Assert.Empty(result.Reasons);
        Assert.Equal("local-monitor", result.SourceId);
        Assert.Equal(Now.AddMinutes(-1), result.ObservedUtc);
        Assert.Equal(2, result.CapacityRecommendation.CandidateCount);
        Assert.False(result.DeferNonCriticalWork);
        Assert.True(result.PreserveCriticalWork);
        Assert.True(result.GpuEvidenceAvailable);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.ExecutionAuthorized);
    }

    [Theory]
    [InlineData("CPU_PRESSURE")]
    [InlineData("RAM_PRESSURE")]
    [InlineData("STORAGE_PRESSURE")]
    [InlineData("GPU_PRESSURE")]
    [InlineData("VRAM_PRESSURE")]
    [InlineData("QUEUE_PRESSURE")]
    public void InclusiveThresholdStopsExpansionAndOnlyAdvisesNonCriticalDeferral(string reason)
    {
        var sample = Snapshot();
        sample = reason switch
        {
            "CPU_PRESSURE" => sample with { CpuPercent = 80m },
            "RAM_PRESSURE" => sample with { RamPercent = 85m },
            "STORAGE_PRESSURE" => sample with { StoragePercent = 90m },
            "GPU_PRESSURE" => sample with { GpuPercent = 75m },
            "VRAM_PRESSURE" => sample with { VramPercent = 80m },
            "QUEUE_PRESSURE" => sample with { QueuedTasks = 10 },
            _ => throw new ArgumentException()
        };
        var result = Evaluate(sample);
        Assert.Equal("PRESSURE", result.ResourceState);
        Assert.Contains(reason, result.Reasons);
        Assert.Equal(0, result.CapacityRecommendation.CandidateCount);
        Assert.True(result.DeferNonCriticalWork);
        Assert.True(result.PreserveCriticalWork);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void AllPressureReasonsAreVisibleWithoutMaskingCriticalWork()
    {
        var result = Evaluate(Snapshot() with { CpuPercent = 90, StoragePercent = 95, QueuedTasks = 15 });
        Assert.Equal(new[] { "CPU_PRESSURE", "STORAGE_PRESSURE", "QUEUE_PRESSURE" }, result.Reasons);
        Assert.True(result.PreserveCriticalWork);
    }

    [Theory]
    [InlineData("MISSING_CPU")]
    [InlineData("MISSING_RAM")]
    [InlineData("MISSING_STORAGE")]
    [InlineData("MISSING_QUEUE")]
    [InlineData("MISSING_GPU")]
    [InlineData("MISSING_VRAM")]
    [InlineData("STALE_SAMPLE")]
    [InlineData("FUTURE_SAMPLE")]
    [InlineData("AGENT_COUNT_MISMATCH")]
    public void UnavailableOrInconsistentEvidenceCannotAdmitMoreWork(string reason)
    {
        var sample = Snapshot();
        sample = reason switch
        {
            "MISSING_CPU" => sample with { CpuPercent = null },
            "MISSING_RAM" => sample with { RamPercent = null },
            "MISSING_STORAGE" => sample with { StoragePercent = null },
            "MISSING_QUEUE" => sample with { QueuedTasks = null },
            "MISSING_GPU" => sample with { GpuPercent = null },
            "MISSING_VRAM" => sample with { VramPercent = null },
            "STALE_SAMPLE" => sample with { ObservedUtc = Now.AddMinutes(-5).AddTicks(-1) },
            "FUTURE_SAMPLE" => sample with { ObservedUtc = Now.AddTicks(1) },
            "AGENT_COUNT_MISMATCH" => sample with { ActiveAgents = 1 },
            _ => throw new ArgumentException()
        };
        var result = Evaluate(sample);
        Assert.Equal("EVIDENCE_INCOMPLETE", result.ResourceState);
        Assert.Contains(reason, result.Reasons);
        Assert.Equal(0, result.CapacityRecommendation.CandidateCount);
        Assert.True(result.DeferNonCriticalWork);
        Assert.True(result.PreserveCriticalWork);
    }

    [Fact]
    public void CpuOnlyPlanDoesNotInventGpuMetricsAndPartialGpuEvidenceFailsClosed()
    {
        var cpuOnly = Evaluate(Snapshot() with { GpuPercent = null, VramPercent = null }, Limits(false));
        Assert.Equal("HEADROOM", cpuOnly.ResourceState);
        Assert.False(cpuOnly.GpuEvidenceAvailable);
        Assert.Equal(2, cpuOnly.CapacityRecommendation.CandidateCount);

        var partial = Evaluate(Snapshot() with { GpuPercent = null }, Limits(false));
        Assert.Equal("EVIDENCE_INCOMPLETE", partial.ResourceState);
        Assert.Equal(0, partial.CapacityRecommendation.CandidateCount);
    }

    [Fact]
    public void PressureCannotBypassOwnersBudgetApproval()
    {
        var result = Evaluate(Snapshot() with { RamPercent = 99m }, requestedBudget: 101);
        Assert.Equal("PRESSURE", result.ResourceState);
        Assert.Equal("BUDGET_INCREASE_REQUIRES_OWNER", result.CapacityRecommendation.Reason);
        Assert.True(result.CapacityRecommendation.OwnerApprovalRequired);
        Assert.Equal(0, result.CapacityRecommendation.CandidateCount);
    }

    [Fact]
    public void PhysicalHeadroomCannotBypassDemandOrCooldown()
    {
        var insufficient = Evaluate(Snapshot(), capacity: Capacity() with { ConsecutiveGaps = 1 });
        Assert.Equal(0, insufficient.CapacityRecommendation.CandidateCount);
        Assert.Equal("DEMAND_NOT_SUSTAINED", insufficient.CapacityRecommendation.Reason);
        var cooldown = Evaluate(Snapshot(), capacity: Capacity() with { LastChange = Now.AddMinutes(-1) });
        Assert.Equal(0, cooldown.CapacityRecommendation.CandidateCount);
        Assert.Equal("COOLDOWN", cooldown.CapacityRecommendation.Reason);
        Assert.Equal(1, Evaluate(Snapshot(), requestedBudget: 80).CapacityRecommendation.CandidateCount);
    }

    [Fact]
    public void RejectsImpossibleMetricsAndInvalidThresholds()
    {
        Assert.Throws<ArgumentException>(() => Evaluate(Snapshot() with { CpuPercent = -1 }));
        Assert.Throws<ArgumentException>(() => Evaluate(Snapshot() with { StoragePercent = 101 }));
        Assert.Throws<ArgumentException>(() => Evaluate(Snapshot() with { QueuedTasks = -1 }));
        Assert.Throws<ArgumentException>(() => Evaluate(Snapshot() with { PendingAgents = -1 }));
        Assert.Throws<ArgumentException>(() => Evaluate(Snapshot() with { SourceId = "source\nx" }));
        Assert.Throws<ArgumentException>(() => Evaluate(Snapshot(), Limits() with { MaxAge = TimeSpan.Zero }));
        Assert.Throws<ArgumentException>(() => Evaluate(Snapshot(), Limits() with { GpuLimitPercent = 101 }));
        Assert.Throws<ArgumentException>(() => Evaluate(Snapshot(), Limits() with { QueueLimit = 0 }));
    }

    [Fact]
    public void PressureRetainsAnExistingCapacityDenial()
    {
        var pressure = Snapshot() with { QueuedTasks = 15 };
        var cooldown = Evaluate(pressure, capacity: Capacity() with { LastChange = Now.AddMinutes(-1) });
        Assert.Equal("PRESSURE", cooldown.ResourceState);
        Assert.Equal("COOLDOWN", cooldown.CapacityRecommendation.Reason);
        Assert.Equal(0, cooldown.CapacityRecommendation.CandidateCount);
        var demand = Evaluate(pressure, capacity: Capacity() with { ConsecutiveGaps = 1 });
        Assert.Equal("DEMAND_NOT_SUSTAINED", demand.CapacityRecommendation.Reason);
        var exhausted = Evaluate(pressure, requestedBudget: 60);
        Assert.Equal("NO_AVAILABLE_CAPACITY", exhausted.CapacityRecommendation.Reason);
        Assert.Equal("RESOURCE_PRESSURE", Evaluate(pressure).CapacityRecommendation.Reason);
    }

    [Fact]
    public void MissingEvidenceDoesNotHideKnownPressureAndAgeBoundaryIsInclusive()
    {
        var unknown = Evaluate(Snapshot() with { CpuPercent = null, StoragePercent = 95 });
        Assert.Equal("EVIDENCE_INCOMPLETE", unknown.ResourceState);
        Assert.Equal(new[] { "MISSING_CPU", "STORAGE_PRESSURE" }, unknown.Reasons);
        Assert.Equal("RESOURCE_EVIDENCE_REQUIRED", unknown.CapacityRecommendation.Reason);
        var boundary = Evaluate(Snapshot() with { ObservedUtc = Now.AddMinutes(-5) });
        Assert.Equal("HEADROOM", boundary.ResourceState);
        Assert.Equal(2, boundary.CapacityRecommendation.CandidateCount);
    }
}
