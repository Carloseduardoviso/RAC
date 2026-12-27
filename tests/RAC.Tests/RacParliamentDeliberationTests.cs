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

    [Fact]
    public void Author_supervisory_scope_blocks_affirmative_subordinate_votes_despite_false_conflict_declarations()
    {
        var proposal=Proposal("ana");
        var votes=Votes(proposal);
        var result=Evaluate(proposal,votes);
        Assert.Equal("DELIBERATION_INCOMPLETE",result.Status);
        Assert.Equal(0,result.CountedVotes);
        Assert.Contains("SELF_REVIEW",result.Reasons);
        Assert.Contains("AUTHOR_SUPERVISORY_CONFLICT",result.Reasons);
        Assert.Contains("QUORUM_NOT_MET",result.Reasons);
        Assert.Contains("RISK_REVIEW_REQUIRED",result.Reasons);
        Assert.Contains("AUDIT_REVIEW_REQUIRED",result.Reasons);
        AssertNoAuthority(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(null)]
    public void Risk_veto_remains_documented_objection_but_not_independent_vote_under_author_supervision(bool? declaredConflict)
    {
        var proposal=Proposal("ana");var votes=Votes(proposal);
        votes[4]=votes[4] with{Choice="VETO",Declaration=votes[4].Declaration with{SupervisoryConflict=declaredConflict}};
        var result=Evaluate(proposal,votes);
        Assert.Equal("RISK_VETO_DECLARED",result.Status);
        Assert.True(result.RiskVetoDeclared);
        Assert.Equal(0,result.CountedVotes);
        Assert.Contains("carlos",result.DissentingMembers);
        Assert.Contains("AUTHOR_SUPERVISORY_CONFLICT",result.Reasons);
        Assert.Contains("RISK_REVIEW_REQUIRED",result.Reasons);
        Assert.Contains("QUORUM_NOT_MET",result.Reasons);
        AssertNoAuthority(result);
        Assert.Equal(result.EvidenceSha256,Evaluate(proposal,votes.Reverse().ToArray()).EvidenceSha256);
    }

    [Fact]
    public void Risk_veto_with_other_unverified_conflict_does_not_gain_independence_or_valid_objection_by_hierarchy()
    {
        var proposal=Proposal("ana");var votes=Votes(proposal);
        votes[4]=votes[4] with{Choice="VETO",Declaration=votes[4].Declaration with{FinancialConflict=true}};
        var result=Evaluate(proposal,votes);
        Assert.False(result.RiskVetoDeclared);
        Assert.Equal(0,result.CountedVotes);
        Assert.Contains("CONFLICT_OR_UNDECLARED",result.Reasons);
        Assert.Contains("RISK_REVIEW_REQUIRED",result.Reasons);
        AssertNoAuthority(result);
    }

    [Fact]
    public void Dynamic_transitive_supervision_blocks_only_the_affected_audit_seat()
    {
        var proposal=Proposal("fixture-director");
        var roster=RacOrganization.All.Select(x=>x.Id=="miguel"?x with{ReportsTo="fixture-middle"}:x)
            .Concat(new[]{new RacOrganization.Agent("fixture-director","Fixture director","AUDIT","carlos"),
                new RacOrganization.Agent("fixture-middle","Fixture middle","AUDIT","fixture-director")}).ToArray();
        var manifest=RacParliamentDeliberation.CreateManifest(proposal,roster,Seats);
        var votes=Votes(Proposal()) .Select(x=>x with{ManifestSha256=manifest}).ToArray();
        var result=RacParliamentDeliberation.Evaluate(proposal,roster,Seats,votes,Policy,Now);
        Assert.Equal("DELIBERATION_INCOMPLETE",result.Status);
        Assert.Equal(5,result.CountedVotes);
        Assert.Contains("AUTHOR_SUPERVISORY_CONFLICT",result.Reasons);
        Assert.Contains("AUDIT_REVIEW_REQUIRED",result.Reasons);
        Assert.DoesNotContain("RISK_REVIEW_REQUIRED",result.Reasons);
        AssertNoAuthority(result);
        Assert.Equal(result.EvidenceSha256,RacParliamentDeliberation.Evaluate(proposal,roster.Reverse().ToArray(),
            Seats.Reverse().ToArray(),votes.Reverse().ToArray(),Policy,Now).EvidenceSha256);
    }

    [Fact]
    public void Recusal_stays_documented_and_non_counting_under_author_supervision()
    {
        var proposal=Proposal("carlos");var votes=Votes(proposal);
        votes[5]=votes[5] with{Choice="RECUSE",Declaration=votes[5].Declaration with{SupervisoryConflict=true}};
        var result=Evaluate(proposal,votes);
        Assert.Equal(2,result.CountedVotes);
        Assert.Contains("miguel",result.RecusedMembers);
        Assert.Contains("AUTHOR_SUPERVISORY_CONFLICT",result.Reasons);
        Assert.Contains("AUDIT_REVIEW_REQUIRED",result.Reasons);
        Assert.Contains("RISK_REVIEW_REQUIRED",result.Reasons);
        AssertNoAuthority(result);
    }

    [Theory]
    [InlineData("OPPOSE")]
    [InlineData("ABSTAIN")]
    public void Nonaffirmative_subordinate_votes_still_cannot_count(string choice)
    {
        var proposal=Proposal("ana");var votes=Votes(proposal);
        votes[5]=votes[5] with{Choice=choice};
        var result=Evaluate(proposal,votes);
        Assert.Equal(0,result.CountedVotes);
        Assert.Contains("AUTHOR_SUPERVISORY_CONFLICT",result.Reasons);
        Assert.Contains("AUDIT_REVIEW_REQUIRED",result.Reasons);
        AssertNoAuthority(result);
    }

    [Fact]
    public void Invalid_or_duplicate_risk_veto_never_becomes_valid_objection_through_supervisory_conflict()
    {
        var proposal=Proposal("ana");var votes=Votes(proposal);
        votes[4]=votes[4] with{Choice="VETO",ManifestSha256=new string('C',64)};
        var mismatch=Evaluate(proposal,votes);
        Assert.False(mismatch.RiskVetoDeclared);
        Assert.Contains("VOTE_MANIFEST_MISMATCH",mismatch.Reasons);
        AssertNoAuthority(mismatch);
        votes=Votes(proposal);votes[4]=votes[4] with{Choice="VETO"};
        var duplicate=Evaluate(proposal,[..votes,votes[4]]);
        Assert.False(duplicate.RiskVetoDeclared);
        Assert.Contains("DUPLICATE_MEMBER_VOTE",duplicate.Reasons);
        AssertNoAuthority(duplicate);
    }

    [Theory]
    [InlineData("proposal",4)]
    [InlineData("policy",4)]
    [InlineData("manifest",4)]
    [InlineData("proposal",5)]
    [InlineData("policy",5)]
    [InlineData("manifest",5)]
    public void Context_digest_cannot_replace_mandatory_review_argument(string context,int seat)
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        votes[seat]=votes[seat] with{ArgumentSha256=ContextDigest(context,proposal,votes[seat])};
        var result=Evaluate(proposal,votes);
        Assert.Equal("DELIBERATION_INCOMPLETE",result.Status);
        Assert.Equal(5,result.CountedVotes);
        Assert.Contains("ARGUMENT_EVIDENCE_ALIASES_CONTEXT",result.Reasons);
        Assert.Contains(seat==4?"RISK_REVIEW_REQUIRED":"AUDIT_REVIEW_REQUIRED",result.Reasons);
        AssertNoAuthority(result);
        Assert.Equal(result.EvidenceSha256,Evaluate(proposal,votes.Reverse().ToArray()).EvidenceSha256);
    }

    [Theory]
    [InlineData("proposal","daniel",5)]
    [InlineData("policy","daniel",5)]
    [InlineData("manifest","daniel",5)]
    [InlineData("proposal","ana",0)]
    public void Context_alias_cannot_count_risk_veto_but_preserves_documentary_objection(string context,string author,int count)
    {
        var proposal=Proposal(author);
        var votes=Votes(proposal);
        votes[4]=votes[4] with{Choice="VETO",ArgumentSha256=ContextDigest(context,proposal,votes[4])};
        var result=Evaluate(proposal,votes);
        Assert.Equal("RISK_VETO_DECLARED",result.Status);
        Assert.True(result.RiskVetoDeclared);
        Assert.Equal(count,result.CountedVotes);
        Assert.Contains("ARGUMENT_EVIDENCE_ALIASES_CONTEXT",result.Reasons);
        Assert.Contains("RISK_REVIEW_REQUIRED",result.Reasons);
        Assert.Contains("carlos",result.DissentingMembers);
        AssertNoAuthority(result);
    }

    [Fact]
    public void Context_alias_preserves_audit_opposition_and_noncounting_recusal()
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        votes[5]=votes[5] with{Choice="OPPOSE",ArgumentSha256=proposal.ProposalSha256};
        votes[1]=votes[1] with{Choice="RECUSE",ArgumentSha256=proposal.PolicySha256};
        var result=Evaluate(proposal,votes);
        Assert.Equal("DISSENT_REVIEW_REQUIRED",result.Status);
        Assert.Equal(4,result.CountedVotes);
        Assert.Contains("ARGUMENT_EVIDENCE_ALIASES_CONTEXT",result.Reasons);
        Assert.Contains("AUDIT_REVIEW_REQUIRED",result.Reasons);
        Assert.Contains("miguel",result.DissentingMembers);
        Assert.Contains("rebeca",result.RecusedMembers);
        AssertNoAuthority(result);
    }

    [Fact]
    public void Context_alias_does_not_make_an_otherwise_invalid_risk_veto_valid()
    {
        var proposal=Proposal();
        var votes=Votes(proposal);
        votes[4]=votes[4] with{Choice="VETO",ArgumentSha256=proposal.ProposalSha256,
            Declaration=votes[4].Declaration with{FinancialConflict=true}};
        var result=Evaluate(proposal,votes);
        Assert.False(result.RiskVetoDeclared);
        Assert.DoesNotContain("carlos",result.DissentingMembers);
        Assert.Equal(5,result.CountedVotes);
        Assert.Contains("CONFLICT_OR_UNDECLARED",result.Reasons);
        AssertNoAuthority(result);
    }

    private static string ContextDigest(string context,RacParliamentDeliberation.Proposal proposal,
        RacParliamentDeliberation.Vote vote)=>context switch
    {
        "proposal"=>proposal.ProposalSha256,
        "policy"=>proposal.PolicySha256,
        "manifest"=>vote.ManifestSha256,
        _=>throw new ArgumentOutOfRangeException(nameof(context))
    };

    private static void AssertNoAuthority(RacParliamentDeliberation.Assessment result)
    {
        Assert.False(result.IndependentEvidenceVerified);
        Assert.False(result.ProposalApproved);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.RiskChangeAuthorized);
        Assert.False(result.TradingAuthorized);
    }

}
