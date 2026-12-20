using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Api;

// Only reads existing provisioned state. No API inputs control keys, paths or trust anchors.
public sealed class RacResearchCustodyStatus(IConfiguration configuration,TimeProvider clock)
{
    public sealed record Status(string State,int? JournalCount=null,string? JournalHeadSha256=null,long? CheckpointVersion=null,string? CheckpointSha256=null)
    {
        public bool TradingAuthorized=>false;
    }

    public Status Read()
    {
        byte[]? journalKey=null,checkpointKey=null;
        try
        {
            var section=configuration.GetSection("ResearchCustody");
            if(!section.GetValue<bool>("StatusEnabled"))return new("DISABLED");
            string Absolute(string name)
            {
                var path=section[name];
                if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                    throw new InvalidDataException();
                return path;
            }
            if(!int.TryParse(section["HeadCount"],NumberStyles.None,CultureInfo.InvariantCulture,out var count) ||
                !long.TryParse(section["CheckpointVersion"],NumberStyles.None,CultureInfo.InvariantCulture,out var version) ||
                !DateTimeOffset.TryParseExact(section["CheckpointIssuedUtc"],"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out var issued))
                return new("UNAVAILABLE");
            var head=new ResearchAbstentionCustodyJournal.Head(count,section["HeadSha256"] ?? "");
            var floor=new ResearchAbstentionRegistryVersion.Checkpoint(version,section["CheckpointSha256"] ?? "",issued);
            journalKey=ReadKey(Absolute("JournalKeyFile"));
            checkpointKey=ReadKey(Absolute("CheckpointKeyFile"));
            var result=ResearchAbstentionCustodyJournal.ReadConsistentState(Absolute("JournalDirectory"),journalKey,head,
                Absolute("CheckpointDirectory"),checkpointKey,floor,clock.GetUtcNow());
            // Genesis has no authenticated frame; do not report a verified journal.
            if(result.Head.Count==0)return new("EMPTY_UNVERIFIED");
            return new("CONSISTENT",result.Head.Count,result.Head.Sha256,result.Checkpoint.Version,result.Checkpoint.EnvelopeSha256);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or
            JsonException or FormatException or CryptographicException or InvalidOperationException or NotSupportedException)
        {
            // Deliberately no paths, credentials, exceptions or partial positive evidence in the result.
            return new("UNAVAILABLE");
        }
        finally
        {
            if(journalKey is not null)CryptographicOperations.ZeroMemory(journalKey);
            if(checkpointKey is not null)CryptographicOperations.ZeroMemory(checkpointKey);
        }
    }

    private static byte[] ReadKey(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length!=32)throw new InvalidDataException();
        var key=new byte[32];
        try
        {
            stream.ReadExactly(key);
            if(stream.ReadByte()!=-1)throw new InvalidDataException();
            return key;
        }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }
}

public static class RacResearchCustodyStatusRegistration
{
    public static IServiceCollection AddRacResearchCustodyStatus(this IServiceCollection services,IConfiguration configuration)
    {
        if(configuration.GetValue<bool>("ResearchCustody:StatusEnabled",false))
            services.AddSingleton(new RacResearchCustodyStatus(configuration,TimeProvider.System));
        return services;
    }

    public static void MapRacResearchCustodyStatus(this WebApplication app)
    {
        app.MapGet("/api/ana/research/custody-status",(HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            var status=context.RequestServices.GetService<RacResearchCustodyStatus>()?.Read() ?? new("DISABLED");
            return Results.Json(status,statusCode:status.State=="CONSISTENT"?200:503);
        }).RequireAuthorization("RacRiskReviewer");
    }
}