using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Offline record of declared fictional meeting notes and documents.
/// Does not convene meetings, decide outcomes, direct participants or execute decisions.</summary>
public static class RacSyntheticMeetingMinutes
{
    public sealed record AgendaItem(string Id,int Sequence,string Title,IReadOnlyList<string> EvidenceSha256);
    public sealed record Statement(string Id,string TopicId,string ParticipantId,DateTimeOffset AtUtc,
        string Kind,string Text,IReadOnlyList<string> EvidenceSha256);
    public sealed record Request(string Mode,string MeetingId,DateTimeOffset StartUtc,DateTimeOffset EndUtc,
        IReadOnlyList<string> Participants,IReadOnlyList<AgendaItem> Agenda,IReadOnlyList<Statement> Statements);
    public sealed record Topic(string Id,int Sequence,string Title,IReadOnlyList<string> EvidenceSha256,
        IReadOnlyList<Statement> Statements);
    public sealed record Report(string Status,string MeetingId,IReadOnlyList<string> Participants,
        IReadOnlyList<Topic> Topics,IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool DecisionsExecuted=>false;
        public bool AttendanceVerified=>false;
        public bool EvidenceAuthenticated=>false;
        public bool TradingAuthorized=>false;
    }
    public static Report Build(Request request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if(request.Mode!="SYNTHETIC_ONLY"||!DemoId(request.MeetingId)||request.StartUtc==default||
            request.EndUtc<=request.StartUtc||request.EndUtc-request.StartUtc>TimeSpan.FromDays(1)||
            request.Participants is null||request.Participants.Count is <1 or >100||
            request.Agenda is null||request.Agenda.Count is <1 or >100||
            request.Statements is null||request.Statements.Count>1000)
            throw new ArgumentException("Invalid fictional meeting scope.");
        var participants=request.Participants.ToArray();
        if(participants.Any(x=>!DemoId(x))||participants.Distinct(StringComparer.Ordinal).Count()!=participants.Length)
            throw new ArgumentException("Invalid declared participant list.");
        participants=participants.Order(StringComparer.Ordinal).ToArray();
        var agenda=request.Agenda.ToArray();
        if(agenda.Any(x=>x is null||!DemoId(x.Id)||x.Sequence<1||!ValidText(x.Title,200)||
            !ValidEvidence(x.EvidenceSha256))||agenda.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=agenda.Length)
            throw new ArgumentException("Invalid declared agenda.");
        agenda=agenda.OrderBy(x=>x.Sequence).ToArray();
        if(agenda.Where((x,i)=>x.Sequence!=i+1).Any())
            throw new ArgumentException("Agenda sequence must be contiguous and unique.");
        var canonicalAgenda=agenda.Select(x=>x with{EvidenceSha256=Array.AsReadOnly(x.EvidenceSha256.Order(StringComparer.Ordinal).ToArray())}).ToArray();
        var allowed=canonicalAgenda.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var statements=new List<Statement>();
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var s in request.Statements)
        {
            if(s is null||!DemoId(s.Id)||!ids.Add(s.Id)||!DemoId(s.TopicId)||
                !allowed.TryGetValue(s.TopicId,out var topic)||!participants.Contains(s.ParticipantId,StringComparer.Ordinal)||
                s.AtUtc<request.StartUtc||s.AtUtc>request.EndUtc||s.Kind is not ("NOTE" or "DISSENT")||
                !ValidText(s.Text,2000)||!ValidEvidence(s.EvidenceSha256)||
                s.EvidenceSha256.Any(e=>!topic.EvidenceSha256.Contains(e,StringComparer.Ordinal)))
                throw new ArgumentException("Invalid declared meeting statement.");
            statements.Add(s with{AtUtc=s.AtUtc.ToUniversalTime(),
                EvidenceSha256=Array.AsReadOnly(s.EvidenceSha256.Order(StringComparer.Ordinal).ToArray())});
        }
        var topics=canonicalAgenda.Select(a=>new Topic(a.Id,a.Sequence,a.Title,a.EvidenceSha256,
            Array.AsReadOnly(statements.Where(s=>s.TopicId==a.Id).OrderBy(s=>s.AtUtc)
                .ThenBy(s=>s.Id,StringComparer.Ordinal).ToArray()))).ToArray();
        var findings=topics.Where(t=>t.Statements.Count==0).Select(t=>"MISSING_STATEMENT:"+t.Id).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_MEETING_MINUTES_V1",request.MeetingId,
            StartUtc=request.StartUtc.ToUniversalTime(),EndUtc=request.EndUtc.ToUniversalTime(),
            Participants=participants,Topics=topics
        })));
        return new(findings.Length==0?"DECLARED_MINUTES_ONLY":"MINUTES_INCOMPLETE",
            request.MeetingId,Array.AsReadOnly(participants),Array.AsReadOnly(topics),Array.AsReadOnly(findings),digest);
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
    private static bool ValidText(string? s,int max)=>s is {Length:>0}&&s.Length<=max&&!string.IsNullOrWhiteSpace(s)&&
        !s.Any(char.IsControl);
    private static bool ValidEvidence(IReadOnlyList<string>? list)=>list is {Count:>0 and <=50}&&
        list.All(s=>s is {Length:64}&&s.All(c=>c is >='A' and <='F' or >='0' and <='9'))&&
        list.Distinct(StringComparer.Ordinal).Count()==list.Count;
}
