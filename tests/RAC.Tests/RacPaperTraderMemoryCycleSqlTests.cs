using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacPaperTraderMemoryCycleSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private sealed class ForbiddenNetwork:HttpMessageHandler
    {
        public int Attempts { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Attempts++;
            throw new InvalidOperationException("Unexpected public network request.");
        }
    }

    [Fact]
    public async Task InactiveTraderAbortsEnabledPaperCycleBeforeNetworkOrTradingWrites()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_PAPER_MEMORY_GATE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            using var network=new ForbiddenNetwork();
            using var http=new HttpClient(network);
            var observer=new RacPaperTraderHeartbeat(new RacAgentHeartbeatMonitor());
            var paper=new RacPaperTradingService(factory,new BinancePortfolioPricesClient(http),
                NullLogger<RacPaperTradingService>.Instance,null,new RacIndividualMemoryReader(factory),observer);
            await paper.SetRunningAsync(true,"disposable test",default);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>paper.RunCycleAsync(default));
            Assert.Equal(0,network.Attempts);
            Assert.All(RacMarketSymbols.Supported,symbol=>
                Assert.Equal("NOT_OBSERVED",observer.Read(symbol).Status));
            await using(var db=new RacDbContext(options))
            {
                Assert.True((await db.PaperAccounts.SingleAsync()).Running);
                Assert.Empty(await db.PaperFills.ToListAsync());
                Assert.Empty(await db.PaperPositions.ToListAsync());
                Assert.Empty(await db.PaperDecisionAudits.ToListAsync());
                Assert.Empty(await db.Orders.ToListAsync());
                Assert.Empty(await db.TestnetOrders.ToListAsync());
            }
            // A new process instance must always restore the PAPER account paused.
            var restarted=new RacPaperTradingService(factory,new BinancePortfolioPricesClient(http),
                NullLogger<RacPaperTradingService>.Instance,null,new RacIndividualMemoryReader(factory));
            await restarted.RunCycleAsync(default);
            Assert.All(RacMarketSymbols.Supported,symbol=>
                Assert.Equal("NOT_OBSERVED",observer.Read(symbol).Status));
            await using var verify=new RacDbContext(options);
            Assert.False((await verify.PaperAccounts.SingleAsync()).Running);
            Assert.Equal(0,network.Attempts);
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
