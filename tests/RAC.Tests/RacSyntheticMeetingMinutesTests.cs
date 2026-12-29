using RAC.Application;
using static RAC.Application.RacSyntheticMeetingMinutes;
namespace RAC.Tests;

public sealed class RacSyntheticMeetingMinutesTests
{
    private static readonly DateTimeOffset Start=new(2027,1,1,10,0,0,TimeSpan.Zero);
    private static readonly string H=new('A',64), J=new('B',64);
    private static Request Fixture()=>new("SYNTHETIC_ONLY","demo-meeting",Start,Start.AddHours(1),
        ["demo-ana","demo-carlos"],
        [new("demo-topic-1",1,"Review the examples",[H]),new("demo-topic-2",2,"Document the remaining questions",[J])],
        [new("demo-note-1","demo-topic-1","demo-ana",Start.AddMinutes(10),"NOTE","Examples reviewed.",[H]),
         new("demo-note-2","demo-topic-1","demo-carlos",Start.AddMinutes(20),"DISSENT","The comparison requires more data.",[H]),
         new("demo-note-3","demo-topic-2","demo-ana",Start.AddMinutes(30),"NOTE","Open questions documented.",[J])]);

    [Fact]
    public void Minutes_keep_agenda_evidence_and_each_dissent_as_declared_text()
    {
        var r=Build(Fixture());
        Assert.Equal("DECLARED_MINUTES_ONLY",r.Status);
        Assert.Equal(2,r.Participants.Count);
        Assert.Equal(2,r.Topics.Count);
        Assert.Equal(2,r.Topics[0].Statements.Count);
        var dissent=Assert.Single(r.Topics[0].Statements,x=>x.Kind=="DISSENT");
        Assert.Equal("demo-carlos",dissent.ParticipantId);
        Assert.Equal("The comparison requires more data.",dissent.Text);
        Assert.Equal(H,Assert.Single(dissent.EvidenceSha256));
        Assert.False(r.DecisionsExecuted);
        Assert.False(r.AttendanceVerified);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Missing_topic_notes_are_explicit_not_invented()
    {
        var f=Fixture();var r=Build(f with{Statements=f.Statements.Take(2).ToArray()});
        Assert.Equal("MINUTES_INCOMPLETE",r.Status);
        Assert.Empty(r.Topics[1].Statements);
        Assert.Contains("MISSING_STATEMENT:demo-topic-2",r.Findings);
    }

    [Fact]
    public void Canonical_order_preserves_digest_and_changed_text_does_not()
    {
        var f=Fixture();var a=Build(f);
        Assert.Equal(a.EvidenceSha256,Build(f with{Participants=f.Participants.Reverse().ToArray(),
            Agenda=f.Agenda.Reverse().ToArray(),Statements=f.Statements.Reverse().ToArray()}).EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Build(f with{Statements=[f.Statements[0] with{Text="Different text."},..f.Statements.Skip(1)]}).EvidenceSha256);
    }

    [Fact]
    public void Rejects_unknown_participants_topics_or_undeclared_evidence()
    {
        var f=Fixture();
        Assert.Throws<ArgumentException>(()=>Build(f with{Statements=[f.Statements[0] with{ParticipantId="demo-other"},..f.Statements.Skip(1)]}));
        Assert.Throws<ArgumentException>(()=>Build(f with{Statements=[f.Statements[0] with{TopicId="demo-missing"},..f.Statements.Skip(1)]}));
        Assert.Throws<ArgumentException>(()=>Build(f with{Statements=[f.Statements[0] with{EvidenceSha256=[J]},..f.Statements.Skip(1)]}));
    }

    [Fact]
    public void Rejects_duplicate_identity_out_of_window_and_nonfictional_scope()
    {
        var f=Fixture();
        Assert.Throws<ArgumentException>(()=>Build(f with{Mode="LIVE"}));
        Assert.Throws<ArgumentException>(()=>Build(f with{Participants=["demo-ana","demo-ana"]}));
        Assert.Throws<ArgumentException>(()=>Build(f with{Statements=[..f.Statements,f.Statements[0]]}));
        Assert.Throws<ArgumentException>(()=>Build(f with{Statements=[f.Statements[0] with{AtUtc=f.EndUtc.AddMinutes(1)},..f.Statements.Skip(1)]}));
    }
}
