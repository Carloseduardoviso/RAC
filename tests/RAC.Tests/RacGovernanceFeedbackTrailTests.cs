using RAC.Application;

namespace RAC.Tests;

public sealed class RacGovernanceFeedbackTrailTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly Guid Thread=Guid.Parse("a1000000-0000-0000-0000-000000000000");
    private static readonly Guid AuthorId=Guid.Parse("b1000000-0000-0000-0000-000000000000");
    private static readonly Guid AuditorId=Guid.Parse("c1000000-0000-0000-0000-000000000000");
    private static string H(char c)=>new(c,64);
    private static RacGovernanceFeedbackTrail.Subject Subject()=>new("POLICY","constitution",3,H('A'));
    private static RacGovernanceFeedbackTrail.Author Author()=>new(AuthorId,"OWNER");
    private static RacGovernanceFeedbackTrail.Entry Initial()=>RacGovernanceFeedbackTrail.Start(Thread,Subject(),Author(),H('B'),Now);
    private static RacGovernanceFeedbackTrail.Entry Correction(RacGovernanceFeedbackTrail.Entry first)=>
        RacGovernanceFeedbackTrail.Append(Subject(),Author(),[first],first.EntrySha256,"CORRECTION",H('C'),Now.AddMinutes(1));
    private static RacGovernanceFeedbackTrail.Anchor Anchor(params RacGovernanceFeedbackTrail.Entry[] entries)=>
        new(Thread,RacGovernanceFeedbackTrail.SubjectDigest(Subject()),entries.Length,entries[^1].EntrySha256,Now.AddMinutes(3),H('D'));
    private static RacGovernanceFeedbackTrail.AuditDeclaration Review(RacGovernanceFeedbackTrail.Anchor anchor)=>
        new(AuditorId,"AUDITOR",anchor.HeadSha256,anchor.EvidenceSha256,H('E'),Now.AddMinutes(4));
    private static RacGovernanceFeedbackTrail.Result Inspect(RacGovernanceFeedbackTrail.Subject s,
        RacGovernanceFeedbackTrail.Entry[] entries,RacGovernanceFeedbackTrail.Anchor? anchor,RacGovernanceFeedbackTrail.AuditDeclaration? review)=>
        RacGovernanceFeedbackTrail.Inspect(s,Thread,entries,anchor,review,Now.AddMinutes(5));

    [Fact]
    public void Corrections_are_versioned_and_bound_to_current_subject_and_declared_audit()
    {
        var first=Initial();var second=Correction(first);
        Assert.Equal(1,first.Version);Assert.Equal(2,second.Version);
        Assert.Null(first.PreviousSha256);Assert.Equal(first.EntrySha256,second.PreviousSha256);
        Assert.Equal(first.SubjectSha256,second.SubjectSha256);
        var anchor=Anchor(first,second);
        var result=Inspect(Subject(),[first,second],anchor,Review(anchor));
        Assert.Equal("DECLARED_AUDIT_REVIEW_REQUIRED",result.Status);
        Assert.True(result.CurrentFeedbackActive);
        Assert.False(result.FeedbackAuthenticated);Assert.False(result.IndependentAuditAuthenticated);
        Assert.False(result.PolicyChangeAuthorized);Assert.False(result.DecisionAuthorized);
        Assert.False(result.PrivilegeChangeAuthorized);Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void No_self_review_role_swap_implicit_approval_or_post_withdrawal_edit()
    {
        var first=Initial();var second=Correction(first);var anchor=Anchor(first,second);
        Assert.Equal("INDEPENDENT_AUDIT_REQUIRED",Inspect(Subject(),[first,second],anchor,Review(anchor) with {ReviewerId=AuthorId}).Status);
        Assert.Throws<InvalidOperationException>(()=>RacGovernanceFeedbackTrail.Append(Subject(),Author() with {Role="AUDITOR"},
            [first],first.EntrySha256,"CORRECTION",H('C'),Now.AddMinutes(1)));
        Assert.Throws<InvalidOperationException>(()=>RacGovernanceFeedbackTrail.Append(Subject(),Author(),
            [first],first.EntrySha256,"APPROVE",H('C'),Now.AddMinutes(1)));
        var withdrawn=RacGovernanceFeedbackTrail.Append(Subject(),Author(),[first,second],second.EntrySha256,"WITHDRAWAL",H('F'),Now.AddMinutes(2));
        var finalAnchor=Anchor(first,second,withdrawn);
        var final=Inspect(Subject(),[first,second,withdrawn],finalAnchor,Review(finalAnchor));
        Assert.Equal("DECLARED_AUDIT_REVIEW_REQUIRED",final.Status);Assert.False(final.CurrentFeedbackActive);
        Assert.Throws<InvalidOperationException>(()=>RacGovernanceFeedbackTrail.Append(Subject(),Author(),[first,second,withdrawn],
            withdrawn.EntrySha256,"CORRECTION",H('C'),Now.AddMinutes(3)));
    }

    [Fact]
    public void Tampering_forking_suffix_omission_and_stale_policy_version_fail_closed()
    {
        var first=Initial();var second=Correction(first);var anchor=Anchor(first,second);var review=Review(anchor);
        Assert.Equal("SUBJECT_VERSION_MISMATCH",Inspect(Subject() with {Version=4},[first,second],anchor,review).Status);
        Assert.Equal("TRAIL_INVALID",Inspect(Subject(),[first,second with {FeedbackArtifactSha256=H('F')}],anchor,review).Status);
        var fork=RacGovernanceFeedbackTrail.Append(Subject(),Author(),[first],first.EntrySha256,"CORRECTION",H('F'),Now.AddMinutes(1));
        Assert.Equal("ANCHOR_REQUIRED",Inspect(Subject(),[first,fork],anchor,review).Status);
        Assert.Equal("ANCHOR_REQUIRED",Inspect(Subject(),[first],anchor,review).Status);
        Assert.Throws<InvalidOperationException>(()=>RacGovernanceFeedbackTrail.Append(Subject(),Author(),[first,second],
            first.EntrySha256,"CORRECTION",H('F'),Now.AddMinutes(2)));
        Assert.Throws<InvalidOperationException>(()=>RacGovernanceFeedbackTrail.Append(Subject(),Author(),[first],
            first.EntrySha256,"CORRECTION",first.FeedbackArtifactSha256,Now.AddMinutes(1)));
    }

    [Fact]
    public void Missing_anchor_future_entries_and_reused_evidence_or_old_audit_do_not_pass()
    {
        var first=Initial();var second=Correction(first);var anchor=Anchor(first,second);var review=Review(anchor);
        Assert.Equal("ANCHOR_REQUIRED",Inspect(Subject(),[first,second],null,review).Status);
        Assert.Equal("INDEPENDENT_AUDIT_REQUIRED",Inspect(Subject(),[first,second],anchor,null).Status);
        Assert.Equal("INDEPENDENT_AUDIT_REQUIRED",Inspect(Subject(),[first,second],anchor,review with {EvidenceSha256=H('C')}).Status);
        Assert.Equal("INDEPENDENT_AUDIT_REQUIRED",Inspect(Subject(),[first,second],anchor,review with {ReviewedUtc=Now.AddMinutes(2)}).Status);
        var future=RacGovernanceFeedbackTrail.Append(Subject(),Author(),[first],first.EntrySha256,"CORRECTION",H('F'),Now.AddMinutes(6));
        Assert.Equal("TRAIL_INVALID",Inspect(Subject(),[first,future],Anchor(first,future),review).Status);
    }
}
