using System.Text.Json;

namespace RAC.Api;

// Bounded local operational history, NOT an authenticated custody journal or financial evidence.
public sealed class RacResearchCustodyHistory
{
    public const int Capacity=256;
    private const int MaximumBytes=64*1024;
    private readonly string directory;
    private string Pathname=>Path.Combine(directory,"custody-monitor-history.json");
    public sealed record Event(long Sequence,DateTimeOffset ObservedUtc,string State);
    private sealed record Document(long Dropped,Event[] Events);
    public sealed record Page(long Dropped,int Retained,Event[] Events)
    {
        public bool TradingAuthorized=>false;
    }

    public RacResearchCustodyHistory(string directory)
    {
        if(!Path.IsPathFullyQualified(directory))throw new ArgumentException("Absolute history directory required.");
        this.directory=directory;
    }

    private FileStream Lock()=>new(Path.Combine(directory,"custody-monitor-history.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    private static bool ValidState(string? state)=>state is "CONSISTENT" or "EMPTY_UNVERIFIED" or "UNAVAILABLE" or "DISABLED";

    public bool Record(string state,DateTimeOffset now)
    {
        if(!ValidState(state))throw new ArgumentException("Invalid monitor state.");
        now=now.ToUniversalTime();
        using var guard=Lock();
        var doc=ReadLocked();
        if(doc.Events.LastOrDefault() is Event previous)
        {
            if(now<previous.ObservedUtc)throw new InvalidDataException("History clock regression.");
            if(previous.State==state)return false;
        }
        var number=checked(doc.Dropped+doc.Events.LongLength+1);
        var events=doc.Events.Append(new Event(number,now,state)).ToArray();
        var dropped=doc.Dropped;
        if(events.Length>Capacity){events=events[1..];dropped=checked(dropped+1);}
        WriteLocked(new(dropped,events));
        return true;
    }

    public Page Read(int limit)
    {
        if(limit is <1 or >100)throw new ArgumentOutOfRangeException(nameof(limit));
        using var guard=Lock();
        var doc=ReadLocked();
        return new(doc.Dropped,doc.Events.Length,doc.Events.Reverse().Take(limit).ToArray());
    }

    // Internal full bounded batch; no silent truncation for delivery.
    internal Page ReadForDelivery()
    {
        using var guard=Lock();
        var doc=ReadLocked();
        return new(doc.Dropped,doc.Events.Length,doc.Events);
    }

    private Document ReadLocked()
    {
        byte[] bytes;
        try
        {
            using var stream=new FileStream(Pathname,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length is <1 or >MaximumBytes)throw new InvalidDataException("Invalid monitor history size.");
            bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
            if(stream.ReadByte()!=-1)throw new InvalidDataException("History changed while reading.");
        }
        catch(FileNotFoundException){return new(0,[]);}
        var doc=JsonSerializer.Deserialize<Document>(bytes)??throw new InvalidDataException("Invalid monitor history.");
        if(doc.Dropped<0 || doc.Events is null || doc.Events.Length is <1 or >Capacity ||
            (doc.Dropped>0 && doc.Events.Length!=Capacity) ||
            !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(doc)))
            throw new InvalidDataException("Invalid monitor history.");
        Event? previous=null;
        for(int i=0;i<doc.Events.Length;i++)
        {
            var item=doc.Events[i];
            if(item is null || item.Sequence!=checked(doc.Dropped+i+1) || item.ObservedUtc.Offset!=TimeSpan.Zero ||
                !ValidState(item.State) || (previous is not null && (item.ObservedUtc<previous.ObservedUtc || item.State==previous.State)))
                throw new InvalidDataException("Invalid history event.");
            previous=item;
        }
        return doc;
    }

    private void WriteLocked(Document document)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(document);
        if(bytes.Length>MaximumBytes)throw new InvalidDataException("History limit exceeded.");
        var temp=Path.Combine(directory,"custody-monitor-"+Guid.NewGuid().ToString("N")+".partial");
        bool created=false;
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {created=true;stream.Write(bytes);stream.Flush(true);}
            File.Move(temp,Pathname,true);created=false;
        }
        finally{if(created)File.Delete(temp);}
    }
}

public static class RacResearchCustodyHistoryEndpoints
{
    public static void MapRacResearchCustodyHistory(this WebApplication app)
    {
        app.MapGet("/api/ana/research/custody-history",(int? limit,HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            int count=limit??20;
            if(count is <1 or >100)return Results.BadRequest(new{TradingAuthorized=false});
            var history=context.RequestServices.GetService<RacResearchCustodyHistory>();
            if(history is null)return Results.Json(new{State="DISABLED",TradingAuthorized=false},statusCode:503);
            try{return Results.Ok(history.Read(count));}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or
                ArgumentException or OverflowException or NotSupportedException)
            {return Results.Json(new{State="UNAVAILABLE",TradingAuthorized=false},statusCode:503);}
        }).RequireAuthorization("RacRiskReviewer");
    }
}