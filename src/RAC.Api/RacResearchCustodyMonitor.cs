namespace RAC.Api;

// Advisory monitoring only. Never records or recovers custody, changes risk or sends orders.
public sealed class RacResearchCustodyMonitor
{
    public sealed record Snapshot(string State,DateTimeOffset? CheckedUtc=null,int ConsecutiveFailures=0)
    {
        public bool TradingAuthorized=>false;
    }
    private readonly Func<RacResearchCustodyStatus.Status> read;
    private readonly Func<bool> enabled;
    private readonly TimeProvider clock;
    private readonly RacResearchCustodyHistory? history;
    private readonly ILogger<RacResearchCustodyMonitor> logger;
    private readonly object stateLock=new(),pollLock=new();
    private Snapshot last=new("NOT_OBSERVED");
    private long checkedTimestamp;
    private Snapshot? invalidated;
    public TimeSpan Interval{get;}

    public RacResearchCustodyMonitor(Func<RacResearchCustodyStatus.Status> read,Func<bool> enabled,
        TimeProvider clock,ILogger<RacResearchCustodyMonitor> logger,TimeSpan interval,RacResearchCustodyHistory? history=null)
    {
        if(interval<TimeSpan.FromSeconds(10) || interval>TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(interval));
        this.read=read;this.enabled=enabled;this.clock=clock;this.logger=logger;Interval=interval;this.history=history;
    }

    private bool IsEnabled()
    {
        try{return enabled();}
        catch(Exception){return false;}
    }

    public void Poll()
    {
        lock(pollLock)
        {
            string state;
            if(!IsEnabled())state="DISABLED";
            else
            {
                try
                {
                    // Normalize to fixed codes: no untrusted message, path or key reaches the log.
                    state=read().State switch
                    {
                        "CONSISTENT"=>"CONSISTENT",
                        "EMPTY_UNVERIFIED"=>"EMPTY_UNVERIFIED",
                        "DISABLED"=>"DISABLED",
                        _=>"UNAVAILABLE"
                    };
                }
                catch(Exception){state="UNAVAILABLE";}
                if(!IsEnabled())state="DISABLED";
            }
            var now=clock.GetUtcNow();
            if(history is not null && state!="DISABLED")
            {
                // Try on every sample: a failure cannot be silently lost or turn a sample green.
                try{history.Record(state,now);}
                catch(Exception){state="HISTORY_UNAVAILABLE";}
            }
            Snapshot previous;
            lock(stateLock)
            {
                previous=last;
                int failures=state=="CONSISTENT" || state=="DISABLED"?0:
                    previous.ConsecutiveFailures==int.MaxValue?int.MaxValue:previous.ConsecutiveFailures+1;
                last=new(state,now,failures);
                checkedTimestamp=clock.GetTimestamp();
                invalidated=null;
            }
            if(previous.State!=state)
            {
                if(state=="CONSISTENT" || state=="DISABLED")
                    logger.LogInformation("Research custody monitoring state: {State}.",state);
                else logger.LogWarning("Research custody monitoring requires review: {State}.",state);
            }
        }
    }

    public Snapshot ReadSnapshot()
    {
        if(!IsEnabled())
        {
            lock(stateLock)invalidated=new("NOT_OBSERVED");
            return new("DISABLED");
        }
        lock(stateLock)
        {
            if(invalidated is not null)return invalidated;
            if(last.CheckedUtc is not DateTimeOffset observed)return last;
            var age=clock.GetElapsedTime(checkedTimestamp);
            if(age<TimeSpan.Zero || age>Interval+Interval || clock.GetUtcNow()<observed)
            {
                invalidated=new("STALE",observed,last.ConsecutiveFailures);
                return invalidated;
            }
            return last;
        }
    }

    public void MarkStopped()
    {
        lock(pollLock)
        lock(stateLock)
        {
            invalidated=null;
            last=new("STOPPED");
        }
    }
}

public sealed class RacResearchCustodyMonitorWorker(RacResearchCustodyMonitor monitor,TimeProvider clock):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(monitor.Interval,clock);
        try
        {
            while(!stoppingToken.IsCancellationRequested)
            {
                monitor.Poll();
                if(!await timer.WaitForNextTickAsync(stoppingToken))break;
            }
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
        finally{monitor.MarkStopped();}
    }
}

public static class RacResearchCustodyMonitorRegistration
{
    public static IServiceCollection AddRacResearchCustodyMonitor(this IServiceCollection services,IConfiguration configuration)
    {
        if(!configuration.GetValue<bool>("ResearchCustody:MonitorEnabled",false))
        {
            if(configuration.GetValue<bool>("ResearchCustody:HistoryEnabled",false))
                throw new InvalidOperationException("Research custody history requires monitoring.");
            return services;
        }
        if(!configuration.GetValue<bool>("ResearchCustody:StatusEnabled",false))
            throw new InvalidOperationException("Research custody monitoring requires status inspection.");
        int interval=configuration.GetValue<int>("ResearchCustody:MonitorIntervalSeconds",60);
        if(interval is <10 or >300)throw new InvalidOperationException("Research custody monitor interval must be 10 to 300 seconds.");
        if(configuration.GetValue<bool>("ResearchCustody:HistoryEnabled",false))
        {
            var path=configuration["ResearchCustody:HistoryDirectory"];
            if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                throw new InvalidOperationException("Research custody history requires an absolute directory.");
            services.AddSingleton(new RacResearchCustodyHistory(path));
        }
        services.AddSingleton(sp=>new RacResearchCustodyMonitor(
            sp.GetRequiredService<RacResearchCustodyStatus>().Read,
            ()=>configuration.GetValue<bool>("ResearchCustody:MonitorEnabled",false) &&
                configuration.GetValue<bool>("ResearchCustody:StatusEnabled",false),
            TimeProvider.System,sp.GetRequiredService<ILogger<RacResearchCustodyMonitor>>(),TimeSpan.FromSeconds(interval),sp.GetService<RacResearchCustodyHistory>()));
        services.AddHostedService(sp=>new RacResearchCustodyMonitorWorker(sp.GetRequiredService<RacResearchCustodyMonitor>(),TimeProvider.System));
        return services;
    }

    public static void MapRacResearchCustodyMonitor(this WebApplication app)
    {
        app.MapGet("/api/ana/research/custody-monitor",(HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            var snapshot=context.RequestServices.GetService<RacResearchCustodyMonitor>()?.ReadSnapshot() ?? new("DISABLED");
            return Results.Json(snapshot,statusCode:snapshot.State=="CONSISTENT"?200:503);
        }).RequireAuthorization("RacRiskReviewer");
    }
}