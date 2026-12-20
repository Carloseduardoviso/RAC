using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;
using RAC.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace RAC.Api;

// Delivery means persisted in both inboxes, NOT read/acknowledged by the recipient.
public sealed class RacResearchCustodyAlertPublisher(RacResearchCustodyHistory history,string directory,Guid streamId,
    Func<RacAgentMessage,CancellationToken,Task<bool>> save)
{
    private sealed record Cursor(Guid StreamId,long Sequence,string Digest);
    public sealed record Result(long LastDelivered,int EventsProcessed)
    {
        public bool TradingAuthorized=>false;
    }
    private string CursorPath=>Path.Combine(directory,"custody-alert-delivery.json");

    public async Task<Result> DeliverAsync(CancellationToken ct)
    {
        if(streamId==Guid.Empty || !Path.IsPathFullyQualified(directory))throw new InvalidOperationException("Invalid delivery configuration.");
        using var guard=new FileStream(Path.Combine(directory,"custody-alert-delivery.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var cursor=ReadCursor();
        var page=history.ReadForDelivery();
        long delivered=cursor?.Sequence??0;
        if(cursor is not null)
        {
            var anchor=page.Events.SingleOrDefault(x=>x.Sequence==delivered);
            if(anchor is null || Digest(anchor)!=cursor.Digest)
                throw new InvalidDataException("Delivery anchor unavailable or changed.");
        }
        else if(page.Dropped!=0)throw new InvalidDataException("Delivery history gap.");
        int processed=0;
        foreach(var item in page.Events.Where(x=>x.Sequence>delivered))
        {
            ct.ThrowIfCancellationRequested();
            if(item.Sequence!=checked(delivered+1))throw new InvalidDataException("Delivery history gap.");
            if(item.State!="DISABLED")
            {
                var notice=new RacResearchCustodyNotice(streamId,item.Sequence,item.ObservedUtc,item.State);
                // SaveAsync is idempotent by message ID. Both saves must finish before the cursor advances.
                await save(notice.BuildMessage("ana"),ct);
                await save(notice.BuildMessage("carlos"),ct);
            }
            WriteCursor(new(streamId,item.Sequence,Digest(item)));
            delivered=item.Sequence;processed++;
        }
        return new(delivered,processed);
    }

    private static string Digest(RacResearchCustodyHistory.Event item)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
    private Cursor? ReadCursor()
    {
        byte[] bytes;
        try
        {
            using var stream=new FileStream(CursorPath,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length is <1 or >1024)throw new InvalidDataException("Invalid delivery cursor.");
            bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
            if(stream.ReadByte()!=-1)throw new InvalidDataException("Changed delivery cursor.");
        }
        catch(FileNotFoundException){return null;}
        var cursor=JsonSerializer.Deserialize<Cursor>(bytes)??throw new InvalidDataException("Invalid delivery cursor.");
        if(cursor.StreamId!=streamId || cursor.Sequence<1 || cursor.Digest is not {Length:64} ||
            !cursor.Digest.All(char.IsAsciiHexDigit) || !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(cursor)))
            throw new InvalidDataException("Invalid delivery cursor.");
        return cursor;
    }

    private void WriteCursor(Cursor cursor)
    {
        var temp=Path.Combine(directory,"custody-alert-"+Guid.NewGuid().ToString("N")+".partial");
        bool created=false;
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {created=true;stream.Write(JsonSerializer.SerializeToUtf8Bytes(cursor));stream.Flush(true);}
            File.Move(temp,CursorPath,true);created=false;
        }
        finally{if(created)File.Delete(temp);}
    }
}

public sealed class RacResearchCustodyAlertWorker(RacResearchCustodyAlertPublisher publisher,Func<bool> enabled,
    ILogger<RacResearchCustodyAlertWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            do
            {
                try
                {
                    if(enabled())
                    {
                        var result=await publisher.DeliverAsync(stoppingToken);
                        if(result.EventsProcessed>0)logger.LogInformation("Custody notice delivery processed {Count} events.",result.EventsProcessed);
                    }
                }
                catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){return;}
                catch(Exception){logger.LogWarning("Custody notice delivery unavailable; retry required.");}
            }while(await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
    }
}

public static class RacResearchCustodyAlertRegistration
{
    public static IServiceCollection AddRacResearchCustodyAlerts(this IServiceCollection services,IConfiguration config)
    {
        if(!config.GetValue<bool>("ResearchCustody:AlertsEnabled",false))return services;
        bool Enabled()=>config.GetValue<bool>("ResearchCustody:AlertsEnabled",false) &&
            config.GetValue<bool>("ResearchCustody:HistoryEnabled",false) &&
            config.GetValue<bool>("ResearchCustody:MonitorEnabled",false) &&
            config.GetValue<bool>("ResearchCustody:StatusEnabled",false);
        var dir=config["ResearchCustody:HistoryDirectory"];
        if(!Enabled() || string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir) ||
            !Guid.TryParse(config["ResearchCustody:AlertStreamId"],out var id) || id==Guid.Empty)
            throw new InvalidOperationException("Custody notice delivery requires monitoring, history and stable stream identity.");
        services.TryAddSingleton<RacAgentMessageStore>();
        services.AddSingleton(sp=>new RacResearchCustodyAlertPublisher(sp.GetRequiredService<RacResearchCustodyHistory>(),
            dir,id,sp.GetRequiredService<RacAgentMessageStore>().SaveAsync));
        services.AddHostedService(sp=>new RacResearchCustodyAlertWorker(sp.GetRequiredService<RacResearchCustodyAlertPublisher>(),
            Enabled,sp.GetRequiredService<ILogger<RacResearchCustodyAlertWorker>>()));
        return services;
    }
}