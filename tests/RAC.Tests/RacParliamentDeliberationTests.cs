using RAC.Application;

namespace RAC.Tests;

public sealed class RacParliamentDeliberationTests
{
    private static readonly DateTimeOffset Now=DateTimeOffset.Parse("2026-12-22T13:00:00Z");
    private static readonly string Policy=new('A',64);
    private static readonly string ProposalDigest=new('B',64);
    private static readonly RacParliamentDeliberation.Seat[] Seats=[
        new("ana","COORDINATION"),new("rebeca","RESEARCH"),new("rafael","INVESTMENT"),
        new("samuel","ECONOMICS"),new("carlos","RISK"),new("miguel","AUDIT")];
    private static RacParliamentDeliberation.Proposal Proposal(string author="daniel",int quorum=4)=>
        new("proposal-a",author,ProposalDigest,Policy,Now.AddHours(-2),Now.AddHours(2),quorum);
    private static RacParliamentDeliberation.Vote[] Votes(RacParliamentDeliberation.Proposal proposal,
        RacParliamentDeliberation.Seat[]? seats=null)
    {
        seats??=Seats;
        var manifest=RacParliamentDeliberation.CreateManifest(proposal,RacOrganization.All,seats);
        return seats.Select((s,i)=>new RacParliamentDeliberation.Vote(s.MemberId,manifest,"SUPPORT",
            new string("123456789"[i],64),Now.AddMinutes(-30),
            new RacIndependentReviewerScreening.Declaration(s.MemberId,ProposalDigest,"internal","evidence",false,false,false))).ToArray();
    }
    private static RacParliamentDeliberation.Assessment Evaluate(RacParliamentDeliberation.Proposal p,
        RacParliamentDeliberation.Vote[] votes,string? currentPolicy=null,DateTimeOffset? now=null)=>
        RacParliamentDeliberation.Evaluate(p,RacOrganization.All,Seats,votes,currentPolicy??Policy,now??Now);

    [Fact]
    public void Unanimous_documentary_votes_never_grant_authorization()
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        var result=Evaluate(proposal,votes);
        Assert.Equal("DECLARED_COUNCIL_REVIEW_READY",result.Status);
        Assert.Equal(6,result.CountedVotes);
        Assert.False(result.IndependentEvidenceVerified);
        Assert.False(result.ProposalApproved);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.RiskChangeAuthorized);
        Assert.False(result.TradingAuthorized);
        Assert.Equal(result.EvidenceSha256,Evaluate(proposal,votes.Reverse().ToArray()).EvidenceSha256);
    }

    [Fact]
    public void Risk_veto_overrides_other_votes_even_without_quorum()
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        votes[4]=votes[4] with{Choice="VETO"};
        var result=Evaluate(proposal,[votes[0],votes[4]]);
        Assert.Equal("RISK_VETO_DECLARED",result.Status);
        Assert.True(result.RiskVetoDeclared);
        Assert.Contains("QUORUM_NOT_MET",result.Reasons);
        Assert.False(result.ProposalApproved);
    }

    [Fact]
    public void Audit_opposition_and_other_dissent_are_preserved()
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        votes[1]=votes[1] with{Choice="OPPOSE"};
        votes[5]=votes[5] with{Choice="OPPOSE"};
        var result=Evaluate(proposal,votes);
        Assert.Equal("DISSENT_REVIEW_REQUIRED",result.Status);
        Assert.Contains("AUDIT_REVIEW_NOT_SUPPORT",result.Reasons);
        Assert.Contains("rebeca",result.DissentingMembers);
        Assert.Contains("miguel",result.DissentingMembers);
    }

    [Fact]
    public void Self_vote_and_undeclared_conflicts_cannot_count()
    {
        var proposal=Proposal("rebeca");
        var votes=Votes(proposal);
        votes[3]=votes[3] with{Declaration=votes[3].Declaration with{FinancialConflict=null}};
        var result=Evaluate(proposal,votes);
        Assert.Contains("SELF_REVIEW",result.Reasons);
        Assert.Contains("CONFLICT_OR_UNDECLARED",result.Reasons);
        Assert.Equal(4,result.CountedVotes);
        Assert.False(result.ProposalApproved);
    }

    [Fact]
    public void Recused_risk_and_missing_audit_block_documentary_readiness()
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        votes[4]=votes[4] with{Choice="RECUSE",Declaration=votes[4].Declaration with{SupervisoryConflict=true}};
        var result=Evaluate(proposal,votes[..^1]);
        Assert.Contains("RISK_REVIEW_REQUIRED",result.Reasons);
        Assert.Contains("AUDIT_REVIEW_REQUIRED",result.Reasons);
        Assert.Contains("carlos",result.RecusedMembers);
        Assert.NotEqual("DECLARED_COUNCIL_REVIEW_READY",result.Status);
    }

    [Fact]
    public void Policy_change_expiry_and_stale_manifest_block_replay()
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        votes[0]=votes[0] with{ManifestSha256=new string('C',64)};
        var result=Evaluate(proposal,votes,new string('D',64),Now.AddHours(2));
        Assert.Contains("POLICY_VERSION_CHANGED",result.Reasons);
        Assert.Contains("DELIBERATION_WINDOW_CLOSED",result.Reasons);
        Assert.Contains("VOTE_MANIFEST_MISMATCH",result.Reasons);
        Assert.False(result.ExecutionAuthorized);
    }

    [Fact]
    public void Forged_or_duplicate_seat_assignments_are_rejected()
    {
        var proposal=Proposal();
        var forged=Seats.ToArray();forged[4]=new("daniel","RISK");
        Assert.Throws<ArgumentException>(()=>RacParliamentDeliberation.CreateManifest(proposal,RacOrganization.All,forged));
        var duplicate=Seats.ToArray();duplicate[2]=new("samuel","INVESTMENT");
        Assert.Throws<ArgumentException>(()=>RacParliamentDeliberation.CreateManifest(proposal,RacOrganization.All,duplicate));
    }

    [Fact]
    public void Duplicate_votes_reused_arguments_and_non_risk_vetos_cannot_manufacture_quorum()
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        votes[1]=votes[1] with{ArgumentSha256=votes[0].ArgumentSha256};
        votes[2]=votes[2] with{Choice="VETO"};
        var result=Evaluate(proposal,[..votes,votes[0]]);
        Assert.Contains("DUPLICATE_MEMBER_VOTE",result.Reasons);
        Assert.Contains("REUSED_ARGUMENT_EVIDENCE",result.Reasons);
        Assert.Contains("NON_RISK_VETO",result.Reasons);
        Assert.False(result.RiskVetoDeclared);
        Assert.NotEqual("DECLARED_COUNCIL_REVIEW_READY",result.Status);
    }
}
