using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;
using Xunit.Abstractions;

namespace RAC.Tests;

public sealed class RacOperationalResourceHistoryTests(ITestOutputHelper output)
{
    private sealed class Host : IRacHostResourceSource
    {
        public int Calls { get; private set; }
        public Task<RacResourceHostReading> ReadAsync(CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new RacResourceHostReading("fixture-host", DateTimeOffset.UtcNow, 10m * Calls, 50m, 60m));
        }
    }
    private sealed class Queue : IRacQueueResourceSource
    {
        public int Calls { get; private set; }
        public Task<RacResourceQueueReading> ReadAsync(CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new RacResourceQueueReading(DateTimeOffset.UtcNow, Calls, 21, 0, new string('A',64)));
        }
    }
    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task CollectsBoundedWindowAndSummarizesActualSourceObservations()
    {
        var host = new Host();
        var queue = new Queue();
        var result = await new RacOperationalResourceReader(host,queue)
            .ReadHistoryAsync(3, TimeSpan.FromMilliseconds(100), default);
        Assert.Equal(3,host.Calls);
        Assert.Equal(3,queue.Calls);
        Assert.Equal(3,result.Observations.Count);
        Assert.Equal(3,result.Summary.SampleCount);
        Assert.Equal(20m,result.Summary.Cpu.Mean);
        Assert.Equal(2m,result.Summary.Queue.Mean);
        Assert.Null(result.Summary.Gpu.Mean);
        Assert.False(result.Summary.ExecutionAuthorized);
        Assert.False(result.Summary.TradingAuthorized);
        Assert.All(result.Observations,o=>Assert.InRange(o.HostObservedUtc,result.Summary.StartUtc,result.Summary.EndUtc));
        Assert.All(result.Observations,o=>Assert.InRange(o.QueueObservedUtc,result.Summary.StartUtc,result.Summary.EndUtc));
    }

    private sealed class RepeatedQueue : IRacQueueResourceSource
    {
        private DateTimeOffset? observed;
        public Task<RacResourceQueueReading> ReadAsync(CancellationToken ct)
            => Task.FromResult(new RacResourceQueueReading(observed ??= DateTimeOffset.UtcNow, 1, 21, 0, new string('A',64)));
    }

    [Fact]
    public async Task RepeatedComponentTimestampDoesNotInflateHistoryCoverage()
    {
        var reader = new RacOperationalResourceReader(new Host(),new RepeatedQueue());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reader.ReadHistoryAsync(2,TimeSpan.FromMilliseconds(100),default));
    }

    [Fact]
    public async Task InvalidWindowAndCancellationDoNotReadSources()
    {
        var host = new Host();
        var queue = new Queue();
        var reader = new RacOperationalResourceReader(host,queue);
        await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadHistoryAsync(1,TimeSpan.FromMilliseconds(100),default));
        await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadHistoryAsync(13,TimeSpan.FromMilliseconds(100),default));
        await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadHistoryAsync(2,TimeSpan.Zero,default));
        using var cancelled=new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>reader.ReadHistoryAsync(2,TimeSpan.FromMilliseconds(100),cancelled.Token));
        Assert.Equal(0,host.Calls);
        Assert.Equal(0,queue.Calls);
    }

    [Fact]
    public async Task RealWindowsHostAndDisposableSqlQueueProduceHistoryWithoutOperationalChanges()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_RESOURCE_HISTORY_"+ Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True;Pooling=False").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.Database.MigrateAsync();
            var beforeMembers=await db.OrganizationMembers.CountAsync();
            var beforeTasks=await db.AgentTasks.CountAsync();
            Assert.True(beforeMembers>0);
            var actualHost=new RacWindowsHostResourceSource(Path.GetPathRoot(AppContext.BaseDirectory)!,TimeSpan.FromMilliseconds(250));
            var realQueue=new RacOrganizationQueueResourceSource(factory);
            var reader=new RacOperationalResourceReader(actualHost,realQueue);
            var history=await reader.ReadHistoryAsync(3,TimeSpan.FromMilliseconds(200),default);
            Assert.Equal("windows-host-physical",history.Summary.SourceId);
            Assert.Equal(3,history.Summary.Ram.KnownCount);
            Assert.Equal(3,history.Summary.Storage.KnownCount);
            Assert.Equal(3,history.Summary.Queue.KnownCount);
            Assert.Equal(0,history.Summary.Gpu.KnownCount);
            Assert.Equal(0,history.Summary.Vram.KnownCount);
            var latest=history.Observations.Last();
            var capacity=RacOperationalResourcePolicy.Evaluate(
                new(TimeSpan.FromMinutes(5),80,85,90,75,80,10,true),
                latest.Snapshot,new(100,100,TimeSpan.FromMinutes(1),2),
                new(0,10,latest.Snapshot.ActiveAgents,latest.Snapshot.PendingAgents,1,2,null),
                DateTimeOffset.UtcNow,100);
            Assert.Equal("EVIDENCE_INCOMPLETE",capacity.ResourceState);
            Assert.Contains("MISSING_GPU",capacity.Reasons);
            Assert.Contains("MISSING_VRAM",capacity.Reasons);
            Assert.Equal(0,capacity.CapacityRecommendation.CandidateCount);
            Assert.False(capacity.ExecutionAuthorized);
            Assert.False(capacity.TradingAuthorized);
            Assert.Equal(beforeMembers,await db.OrganizationMembers.CountAsync());
            Assert.Equal(beforeTasks,await db.AgentTasks.CountAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
            output.WriteLine("HOST_HISTORY_CPU_MEAN={0:F2} RAM_MEAN={1:F2} STORAGE_MEAN={2:F2} QUEUE_FIXTURE_SAMPLES={3} ASSESSMENT={4}",
                history.Summary.Cpu.Mean,history.Summary.Ram.Mean,history.Summary.Storage.Mean,history.Summary.Queue.KnownCount,capacity.ResourceState);
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
