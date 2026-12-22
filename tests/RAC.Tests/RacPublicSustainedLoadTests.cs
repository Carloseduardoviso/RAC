using RAC.Infrastructure;
namespace RAC.Tests;

public sealed class RacPublicSustainedLoadTests
{
    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(TimeSpan span) => Interlocked.Add(ref _ticks, span.Ticks);
    }

    [Fact]
    public async Task ThirtyMinutesOfConcurrentPublicPollingStayInsideCooldownAndWeightBudget()
    {
        var clock = new Clock();
        var gate = new RacPublicRequestGate(clock);
        var budget = new RacPublicWeightBudget(clock, capacity: 1200);
        const int slots = 900; // 30 simulated minutes at the two-second request spacing.
        const int concurrentClients = 12;
        var accepted = 0;

        for (var slot = 0; slot < slots; slot++)
        {
            // Both public hosts share one IP budget/gate; alternate aliases to verify normalization.
            var host = slot % 2 == 0 ? "api.binance.com" : "data-api.binance.vision";
            var results = await Task.WhenAll(Enumerable.Range(0, concurrentClients).Select(clientIndex => Task.Run(() =>
            {
                if (!gate.TryAcquire(host, TimeSpan.FromSeconds(2), out var remaining)) return false;
                return budget.TryReserve(host, weight: 4);
            })));

            Assert.Single(results, result => result);
            accepted++;
            clock.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Equal(slots, accepted);
        // At the end of the simulated run, 30 requests x weight 4 remain in the rolling minute.
        Assert.True(budget.TryReserve("api.binance.com", 1084));
        Assert.False(budget.TryReserve("data-api.binance.vision", 1));
        // Testnet is deliberately isolated from the production public-market budget.
        Assert.True(gate.TryAcquire("testnet.binance.vision", TimeSpan.FromSeconds(2), out _));
        Assert.True(budget.TryReserve("testnet.binance.vision", 1200));
    }

    [Fact]
    public async Task SixtyMinutesOfMixedWeightPollingPreserveTheRollingBudget()
    {
        var clock = new Clock();
        var gate = new RacPublicRequestGate(clock);
        var budget = new RacPublicWeightBudget(clock, capacity: 1200);
        var accepted = new Queue<(int Slot, int Weight)>();
        int[] weights = [250, 80, 20, 4, 2, 1];
        var denied = 0;
        var admitted = 0;
        const int slots = 1800; // One simulated hour.
        for (var slot = 0; slot < slots; slot++)
        {
            while (accepted.TryPeek(out var old) && slot - old.Slot >= 30)
                accepted.Dequeue();
            var weight = weights[slot % weights.Length];
            var expected = accepted.Sum(x => x.Weight) + weight <= 1200;
            var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(client =>
                Task.Run(() =>
                {
                    var host = client % 2 == 0 ? "api.binance.com" : "data-api.binance.vision";
                    return gate.TryAcquire(host, TimeSpan.FromSeconds(2), out _) &&
                           budget.TryReserve(host, weight);
                })));
            Assert.Equal(expected ? 1 : 0, results.Count(x => x));
            if (expected)
            {
                accepted.Enqueue((slot, weight));
                admitted++;
            }
            else
                denied++;

            Assert.InRange(accepted.Sum(x => x.Weight), 0, 1200);
            clock.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Equal(slots, admitted + denied);
        Assert.True(admitted > 0);
        Assert.True(denied > 0);
        Assert.True(gate.TryAcquire("testnet.binance.vision", TimeSpan.FromSeconds(2), out _));
        Assert.True(budget.TryReserve("testnet.binance.vision", 1200));
    }
}


