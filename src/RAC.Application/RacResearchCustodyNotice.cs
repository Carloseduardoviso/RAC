using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Application;

// Typed operational notice, not a risk verdict or a human/agent review.
public sealed record RacResearchCustodyNotice(Guid StreamId,long Sequence,DateTimeOffset ObservedUtc,string State)
{
    public string Schema=>"RAC_RESEARCH_CUSTODY_NOTICE_V1";
    public bool HumanReviewRequired=>true;
    public bool TradingAuthorized=>false;

    public static bool Valid(string? content,DateTimeOffset createdUtc)
    {
        if(content is null || content.Length>4096)return false;
        try
        {
            var notice=JsonSerializer.Deserialize<RacResearchCustodyNotice>(content);
            return notice is not null && notice.StreamId!=Guid.Empty && notice.Sequence>0 &&
                notice.ObservedUtc.Offset==TimeSpan.Zero && notice.ObservedUtc==createdUtc &&
                notice.State is ("CONSISTENT" or "EMPTY_UNVERIFIED" or "UNAVAILABLE") &&
                content==JsonSerializer.Serialize(notice);
        }
        catch(JsonException){return false;}
    }

    public RacAgentMessage BuildMessage(string recipient)
    {
        var content=JsonSerializer.Serialize(this);
        var correlation=Identity("correlation",content);
        return RacAgentCommunication.Create("research-custody-monitor",recipient,RacMessageKind.CustodyNotice,
            content,correlation,ObservedUtc) with {Id=Identity(recipient,content)};
    }

    private static Guid Identity(string domain,string content)
    {
        var hash=SHA256.HashData(Encoding.UTF8.GetBytes("RAC-CUSTODY-NOTICE-V1\n"+domain+"\n"+content));
        return new Guid(hash.AsSpan(0,16));
    }
}