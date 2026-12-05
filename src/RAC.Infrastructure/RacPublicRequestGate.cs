namespace RAC.Infrastructure;

// Process-local coordination of anonymous market-data requests only.
public sealed class RacPublicRequestGate(TimeProvider clock)
{
    private readonly object sync=new();
    private readonly Dictionary<string,(long Started,TimeSpan Delay)> windows=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,SemaphoreSlim> queues=new(StringComparer.OrdinalIgnoreCase);
    // Serialize ordinary public requests per shared host, without weakening ban windows.
    public async Task<IDisposable> EnterAsync(string host,CancellationToken ct)
    {
        host=Normalize(host);
        SemaphoreSlim queue;
        lock(sync)
        {
            if(!queues.TryGetValue(host,out queue!)) queues[host]=queue=new SemaphoreSlim(1,1);
        }
        await queue.WaitAsync(ct);
        return new QueueLease(queue);
    }
    private sealed class QueueLease(SemaphoreSlim queue):IDisposable
    {
        private int released;
        public void Dispose()
        {
            if(Interlocked.Exchange(ref released,1)==0) queue.Release();
        }
    }
    internal static string Normalize(string host)
    {
        if(host == "data-api.binance.vision") return "api.binance.com";
        if(host is not ("api.binance.com" or "testnet.binance.vision"))
            throw new ArgumentException("Unsupported public endpoint.");
        return host;
    }
    public bool TryAcquire(string host,TimeSpan interval,out TimeSpan remaining)
    {
        host = Normalize(host);
        if(interval<=TimeSpan.Zero || interval>TimeSpan.FromMinutes(1)) throw new ArgumentOutOfRangeException(nameof(interval));
        lock(sync)
        {
            var now=clock.GetTimestamp();
            if(windows.TryGetValue(host,out var window))
            {
                remaining=window.Delay-clock.GetElapsedTime(window.Started,now);
                if(remaining>TimeSpan.Zero) return false;
            }
            windows[host]=(now,interval);
            remaining=TimeSpan.Zero;
            return true;
        }
    }
    public void Defer(string host,TimeSpan delay)
    {
        host = Normalize(host);
        if(delay<=TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(delay));
        lock(sync)
        {
            var now=clock.GetTimestamp();
            if(windows.TryGetValue(host,out var window))
                delay=TimeSpan.FromTicks(Math.Max(delay.Ticks,(window.Delay-clock.GetElapsedTime(window.Started,now)).Ticks));
            windows[host]=(now,delay);
        }
    }
}
