using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using Xunit.Abstractions;

namespace RAC.Tests;

public sealed class RacOperationalResourceReaderTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly string Hash = new('A',64);
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Host(RacResourceHostReading reading) : IRacHostResourceSource
    {
        public Task<RacResourceHostReading> ReadAsync(CancellationToken ct) => Task.FromResult(reading);
    }
    private sealed class Queue(RacResourceQueueReading reading) : IRacQueueResourceSource
    {
        public Task<RacResourceQueueReading> ReadAsync(CancellationToken ct) => Task.FromResult(reading);
    }
    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    private static RacResourceHostReading HostReading() =>
        new("windows-host-physical", Now.AddSeconds(-2), 40m, 50m, 60m);
    private static RacResourceQueueReading QueueReading() =>
        new(Now.AddSeconds(-1), 3, 2, 1, Hash);
    private static RacOperationalResourceReader Reader(RacResourceHostReading? host = null,
        RacResourceQueueReading? queue = null) =>
        new(new Host(host ?? HostReading()), new Queue(queue ?? QueueReading()), new FixedClock());

    private static RacOperationalResourcePolicy.Limits Limits(bool gpu = false) =>
        new(TimeSpan.FromMinutes(5),80,85,90,75,80,10,gpu);
    private static RacOrganizationCapacityPolicy.Limits CapacityLimits() => new(100,5,TimeSpan.FromHours(1),2);
    private static RacOrganizationCapacityPolicy.Snapshot Capacity() => new(60,20,2,1,4,2,Now.AddHours(-2));

    [Fact]
    public async Task UsesActualSourceValuesAndExistingCapacityPolicyWithoutInventingGpuOrCost()
    {
        var result = await Reader().EvaluateAsync(Limits(), CapacityLimits(), Capacity(), 100, default);
        var observation = result.Observation;
        Assert.Equal(Now.AddSeconds(-2), observation.Snapshot.ObservedUtc);
        Assert.Equal("windows-host-physical", observation.Snapshot.SourceId);
        Assert.Equal(40m, observation.Snapshot.CpuPercent);
        Assert.Equal(50m, observation.Snapshot.RamPercent);
        Assert.Equal(60m, observation.Snapshot.StoragePercent);
        Assert.Equal(3, observation.Snapshot.QueuedTasks);
        Assert.Equal(2, observation.Snapshot.ActiveAgents);
        Assert.Equal(1, observation.Snapshot.PendingAgents);
        Assert.Equal(Hash, observation.QueueEvidenceSha256);
        Assert.Null(observation.Snapshot.GpuPercent);
        Assert.Null(observation.Snapshot.VramPercent);
        Assert.Equal("HEADROOM", result.Assessment.ResourceState);
        Assert.Equal(2, result.Assessment.CapacityRecommendation.CandidateCount);
        Assert.False(result.Assessment.ExecutionAuthorized);
        Assert.False(result.Assessment.TradingAuthorized);
    }

    [Fact]
    public async Task QueuePressureAndMissingRequiredGpuBlockExpansion()
    {
        var queued = await Reader(queue: QueueReading() with { OutstandingTasks = 10 })
            .EvaluateAsync(Limits(), CapacityLimits(), Capacity(), 100, default);
        Assert.Equal("PRESSURE", queued.Assessment.ResourceState);
        Assert.Contains("QUEUE_PRESSURE", queued.Assessment.Reasons);
        Assert.Equal(0, queued.Assessment.CapacityRecommendation.CandidateCount);

        var gpu = await Reader().EvaluateAsync(Limits(true), CapacityLimits(), Capacity(), 100, default);
        Assert.Equal("EVIDENCE_INCOMPLETE", gpu.Assessment.ResourceState);
        Assert.Contains("MISSING_GPU", gpu.Assessment.Reasons);
        Assert.Contains("MISSING_VRAM", gpu.Assessment.Reasons);
        Assert.Equal(0, gpu.Assessment.CapacityRecommendation.CandidateCount);
    }

    [Fact]
    public async Task OldestSourceControlsFreshnessAndFutureSourceCannotBeMasked()
    {
        var stale = await Reader(queue: QueueReading() with { ObservedUtc = Now.AddMinutes(-6) })
            .EvaluateAsync(Limits(), CapacityLimits(), Capacity(), 100, default);
        Assert.Contains("STALE_SAMPLE", stale.Assessment.Reasons);
        Assert.Equal(0, stale.Assessment.CapacityRecommendation.CandidateCount);

        var future = await Reader(queue: QueueReading() with { ObservedUtc = Now.AddSeconds(1) })
            .EvaluateAsync(Limits(), CapacityLimits(), Capacity(), 100, default);
        Assert.Contains("FUTURE_SAMPLE", future.Assessment.Reasons);
        Assert.Equal(0, future.Assessment.CapacityRecommendation.CandidateCount);
    }

    [Fact]
    public async Task UnknownHostAndInconsistentAgentCountsFailClosed()
    {
        var unknown = await Reader(HostReading() with { CpuPercent = null })
            .EvaluateAsync(Limits(), CapacityLimits(), Capacity(), 100, default);
        Assert.Contains("MISSING_CPU", unknown.Assessment.Reasons);
        Assert.Equal(0, unknown.Assessment.CapacityRecommendation.CandidateCount);
        var mismatch = await Reader(queue: QueueReading() with { ActiveAgents = 3 })
            .EvaluateAsync(Limits(), CapacityLimits(), Capacity(), 100, default);
        Assert.Contains("AGENT_COUNT_MISMATCH", mismatch.Assessment.Reasons);
        Assert.Equal(0, mismatch.Assessment.CapacityRecommendation.CandidateCount);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Reader(queue: QueueReading() with { QueueEvidenceSha256 = "unknown" }).ReadAsync(default));
    }

    [Fact]
    public void NativeCounterMathUsesKernelIncludingIdleAndRejectsUnavailableMeasurements()
    {
        var first = new RacWindowsHostResourceSource.CpuTicks(100,300,200);
        Assert.Equal(60m, RacWindowsHostResourceSource.CpuUsagePercent(first,new(140,350,250)));
        Assert.Null(RacWindowsHostResourceSource.CpuUsagePercent(first,first));
        Assert.Null(RacWindowsHostResourceSource.CpuUsagePercent(first,new(99,350,250)));
        Assert.Null(RacWindowsHostResourceSource.CpuUsagePercent(first,new(160,350,250)));
        Assert.Equal(75m, RacWindowsHostResourceSource.UsedPercent(1000,250));
        Assert.Null(RacWindowsHostResourceSource.UsedPercent(0,0));
        Assert.Null(RacWindowsHostResourceSource.UsedPercent(100,101));
        Assert.Throws<ArgumentException>(() => new RacWindowsHostResourceSource(@"C:\folder",TimeSpan.FromMilliseconds(200)));
        Assert.Throws<ArgumentException>(() => new RacWindowsHostResourceSource(@"\\server\share",TimeSpan.FromMilliseconds(200)));
        Assert.Throws<ArgumentException>(() => new RacWindowsHostResourceSource(@"C:\",TimeSpan.Zero));
    }

    [Fact]
    public async Task RealWindowsSourceReadsOnlyAggregateHostMetrics()
    {
        if(!OperatingSystem.IsWindows()) return;
        var root = Path.GetPathRoot(AppContext.BaseDirectory)!;
        var reading = await new RacWindowsHostResourceSource(root,TimeSpan.FromMilliseconds(200)).ReadAsync(default);
        Assert.Equal("windows-host-physical", reading.SourceId);
        Assert.InRange(reading.ObservedUtc, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
        Assert.NotNull(reading.RamPercent);
        Assert.NotNull(reading.StoragePercent);
        Assert.InRange(reading.RamPercent!.Value,0m,100m);
        Assert.InRange(reading.StoragePercent!.Value,0m,100m);
        if(reading.CpuPercent is { } cpu) Assert.InRange(cpu,0m,100m);
        output.WriteLine("READ_ONLY_WINDOWS_HOST CPU={0} RAM={1} STORAGE={2}",
            reading.CpuPercent?.ToString("F2") ?? "UNKNOWN", reading.RamPercent?.ToString("F2"), reading.StoragePercent?.ToString("F2"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new RacWindowsHostResourceSource(root,TimeSpan.FromMilliseconds(200)).ReadAsync(cancelled.Token));
    }

    [Fact]
    public async Task QueueSourceReusesLeadershipEvidenceFromDisposableSqlWithoutMutations()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_RESOURCE_QUEUE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory = new Factory(options);
        try
        {
            await using var db = factory.CreateDbContext();
            await db.Database.MigrateAsync();
            foreach(var state in new[]{"Pending","Running","Completed","Failed"})
                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",
                    Description="MARKET_DISCOVERY",Status=state,UpdatedUtc=Now});
            await db.SaveChangesAsync();
            Assert.True(await new RacOrganizationProvisioningStore(factory).RegisterWithReservationAsync(
                "virtual-resource-1","Resource fixture","MARKET_DISCOVERY",50,2,10,default));
            var source = new RacOrganizationQueueResourceSource(factory,new FixedClock());
            var first = await source.ReadAsync(default);
            Assert.Equal(2,first.OutstandingTasks);
            Assert.Equal(21,first.ActiveAgents);
            Assert.Equal(1,first.PendingAgents);
            Assert.Equal(Now,first.ObservedUtc);
            Assert.Equal(first.QueueEvidenceSha256,(await source.ReadAsync(default)).QueueEvidenceSha256);
            Assert.Equal(22,await db.OrganizationMembers.CountAsync());
            Assert.Equal(4,await db.AgentTasks.CountAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="carlos",Specialist="daniel",
                Description="MARKET_DISCOVERY",Status="Pending",UpdatedUtc=Now});
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => source.ReadAsync(default));
        }
        finally
        {
            await using var cleanup = factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
