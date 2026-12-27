using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Documentary advisory council; never grants approval, authority or permission.</summary>
public static class RacParliamentDeliberation
{
    public sealed record Proposal(string Id,string AuthorId,string ProposalSha256,string PolicySha256,
        DateTimeOffset FrozenUtc,DateTimeOffset ExpiresUtc,int MinimumQuorum);
    public sealed record Seat(string MemberId,string Competence);
    public sealed record Vote(string MemberId,string ManifestSha256,string Choice,string ArgumentSha256,
        DateTimeOffset VotedUtc,RacIndependentReviewerScreening.Declaration Declaration);
    public sealed record Assessment(string Status,string ManifestSha256,string EvidenceSha256,int CountedVotes,
        IReadOnlyList<string> Reasons,IReadOnlyList<string> DissentingMembers,IReadOnlyList<string> RecusedMembers,
        bool RiskVetoDeclared)
    {
        public bool IndependentEvidenceVerified=>false;
        public bool ProposalApproved=>false;
        public bool ExecutionAuthorized=>false;
        public bool RiskChangeAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static string CreateManifest(Proposal proposal,IReadOnlyList<RacOrganization.Agent> roster,IReadOnlyList<Seat> seats)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(seats);
        if(!ValidId(proposal.Id)||!ValidId(proposal.AuthorId)||!Digest(proposal.ProposalSha256)||!Digest(proposal.PolicySha256)||
            proposal.FrozenUtc==default||proposal.ExpiresUtc<=proposal.FrozenUtc||
            proposal.ExpiresUtc-proposal.FrozenUtc>TimeSpan.FromDays(31)||proposal.MinimumQuorum is <4 or >6||
            roster.Count is <6 or >1000||seats.Count!=6)
            throw new ArgumentException("Invalid deliberation manifest.");
        RacOrganizationHierarchy.Validate(roster);
        var members=roster.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(!members.ContainsKey(proposal.AuthorId)||
            seats.Any(s=>s is null||!ValidId(s.MemberId)||!members.TryGetValue(s.MemberId,out var member)||
                !EligibleSeat(s,member))||
            seats.Select(x=>x.MemberId).Distinct(StringComparer.Ordinal).Count()!=6||
            seats.Select(x=>x.Competence).Distinct(StringComparer.Ordinal).Count()!=6)
            throw new ArgumentException("Ineligible or duplicate council seat.");
        return Hash(new{
            Schema="RAC_COUNCIL_MANIFEST_V1",Proposal=proposal with{FrozenUtc=proposal.FrozenUtc.ToUniversalTime(),
                ExpiresUtc=proposal.ExpiresUtc.ToUniversalTime()},
            Roster=roster.OrderBy(x=>x.Id,StringComparer.Ordinal),Seats=seats.OrderBy(x=>x.Competence,StringComparer.Ordinal)
        });
    }

    public static Assessment Evaluate(Proposal proposal,IReadOnlyList<RacOrganization.Agent> roster,
        IReadOnlyList<Seat> seats,IReadOnlyList<Vote> votes,string currentPolicySha256,DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(votes);
        if(votes.Count>64||!Digest(currentPolicySha256)||now==default)
            throw new ArgumentException("Invalid council vote dimensions or evaluation context.");
        var manifest=CreateManifest(proposal,roster,seats);
        now=now.ToUniversalTime();
        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        if(proposal.PolicySha256!=currentPolicySha256)reasons.Add("POLICY_VERSION_CHANGED");
        if(now<proposal.FrozenUtc||now>=proposal.ExpiresUtc)reasons.Add("DELIBERATION_WINDOW_CLOSED");
        var byMember=seats.ToDictionary(x=>x.MemberId,StringComparer.Ordinal);
        // CreateManifest already validated this exact hierarchy, including the
        // founding leadership and acyclicity. A subordinate cannot provide
        // independent review of their supervisor merely by declaring no conflict.
        var hierarchy=roster.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        bool SupervisedByAuthor(string memberId)
        {
            var supervisor=hierarchy[memberId].ReportsTo;
            while(supervisor is not null)
            {
                if(supervisor==proposal.AuthorId)return true;
                supervisor=hierarchy[supervisor].ReportsTo;
            }
            return false;
        }
        var documentaryVeto=false;
        var structured=new List<Vote>();
        int invalid=0;
        foreach(var vote in votes)
        {
            if(vote is null||!ValidId(vote.MemberId)||!Digest(vote.ManifestSha256)||!Digest(vote.ArgumentSha256)||
                vote.VotedUtc==default||vote.Choice is not ("SUPPORT" or "OPPOSE" or "ABSTAIN" or "VETO" or "RECUSE")||
                vote.Declaration is null||!ValidId(vote.Declaration.ReviewerId)||
                !Digest(vote.Declaration.SourceSha256)||!BoundedText(vote.Declaration.Affiliation,400)||
                !BoundedText(vote.Declaration.ReplicationReference,1000))
            {reasons.Add("INVALID_VOTE");invalid++;continue;}
            structured.Add(vote with{VotedUtc=vote.VotedUtc.ToUniversalTime()});
        }
        var duplicateMembers=structured.GroupBy(x=>x.MemberId,StringComparer.Ordinal).Where(g=>g.Count()>1)
            .Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        var reusedArguments=structured.GroupBy(x=>x.ArgumentSha256,StringComparer.Ordinal).Where(g=>g.Count()>1)
            .Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        if(duplicateMembers.Count>0)reasons.Add("DUPLICATE_MEMBER_VOTE");
        if(reusedArguments.Count>0)reasons.Add("REUSED_ARGUMENT_EVIDENCE");
        var accepted=new Dictionary<string,Vote>(StringComparer.Ordinal);
        var dissent=new SortedSet<string>(StringComparer.Ordinal);
        var recused=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var vote in structured)
        {
            if(!byMember.TryGetValue(vote.MemberId,out var seat)){reasons.Add("MEMBER_NOT_ON_COUNCIL");continue;}
            if(vote.ManifestSha256!=manifest||vote.Declaration.SourceSha256!=proposal.ProposalSha256||
                vote.Declaration.ReviewerId!=vote.MemberId)
            {reasons.Add("VOTE_MANIFEST_MISMATCH");continue;}
            if(vote.VotedUtc<proposal.FrozenUtc||vote.VotedUtc>=proposal.ExpiresUtc||vote.VotedUtc>now)
            {reasons.Add("INVALID_VOTE_TIME");continue;}
            if(vote.Choice=="VETO"&&seat.Competence!="RISK")
            {reasons.Add("NON_RISK_VETO");continue;}
            if(duplicateMembers.Contains(vote.MemberId)||reusedArguments.Contains(vote.ArgumentSha256))continue;
            // The subject, governing policy and manifest bind the review;
            // none can also stand in for its distinct argument artifact.
            var aliasesContext=vote.ArgumentSha256==proposal.ProposalSha256||
                vote.ArgumentSha256==proposal.PolicySha256||vote.ArgumentSha256==manifest;
            if(aliasesContext)reasons.Add("ARGUMENT_EVIDENCE_ALIASES_CONTEXT");
            if(vote.Choice=="RECUSE"){recused.Add(vote.MemberId);continue;}
            if(string.Equals(vote.MemberId,proposal.AuthorId,StringComparison.OrdinalIgnoreCase))
            {reasons.Add("SELF_REVIEW");continue;}
            var screening=RacIndependentReviewerScreening.Inspect(vote.Declaration,proposal.ProposalSha256,[proposal.AuthorId]);
            if(SupervisedByAuthor(vote.MemberId))
            {
                reasons.Add("AUTHOR_SUPERVISORY_CONFLICT");
                foreach(var reason in screening.Reasons)reasons.Add(reason);
                // Bound current declaration, unique member/argument, competence
                // and self-review have already been checked. Preserve a valid
                // objection even when the declared supervision field disagrees
                // or is unknown, but never count it as independent review.
                // Other conflicts still invalidate the objection.
                if((vote.Choice is "VETO" or "OPPOSE") &&
                    vote.Declaration.AuthoredSource==false && vote.Declaration.FinancialConflict==false &&
                    screening.Reasons.All(r=>r=="CONFLICT_OR_UNDECLARED"))
                {
                    dissent.Add(vote.MemberId);
                    if(vote.Choice=="VETO")documentaryVeto=true;
                }
                continue;
            }
            if(screening.State!="DECLARED_UNVERIFIED")
            {
                foreach(var reason in screening.Reasons)reasons.Add(reason);
                continue;
            }
            if(vote.Choice=="ABSTAIN"){reasons.Add("ABSTENTION_RECORDED");continue;}
            if(aliasesContext)
            {
                // Preserve an otherwise valid negative objection as a safety
                // signal; aliased evidence cannot count toward review or quorum.
                if(vote.Choice is "VETO" or "OPPOSE")
                {
                    dissent.Add(vote.MemberId);
                    if(vote.Choice=="VETO")documentaryVeto=true;
                }
                continue;
            }
            accepted.Add(vote.MemberId,vote);
            if(vote.Choice=="OPPOSE"||vote.Choice=="VETO")dissent.Add(vote.MemberId);
        }
        if(accepted.Count<proposal.MinimumQuorum)reasons.Add("QUORUM_NOT_MET");
        string riskId=seats.Single(x=>x.Competence=="RISK").MemberId;
        string auditId=seats.Single(x=>x.Competence=="AUDIT").MemberId;
        if(!accepted.TryGetValue(riskId,out var risk))reasons.Add("RISK_REVIEW_REQUIRED");
        else if(risk.Choice!="SUPPORT")reasons.Add("RISK_REVIEW_NOT_SUPPORT");
        if(!accepted.TryGetValue(auditId,out var audit))reasons.Add("AUDIT_REVIEW_REQUIRED");
        else if(audit.Choice!="SUPPORT")reasons.Add("AUDIT_REVIEW_NOT_SUPPORT");
        var veto=risk?.Choice=="VETO"||documentaryVeto;
        if(dissent.Count>0)reasons.Add("DISSENT_RECORDED");
        // A validly declared risk veto is never overridden by a majority.
        // Even fully aligned input is only documentation for further review.
        var status=veto?"RISK_VETO_DECLARED":dissent.Count>0?"DISSENT_REVIEW_REQUIRED":
            reasons.Count>0?"DELIBERATION_INCOMPLETE":"DECLARED_COUNCIL_REVIEW_READY";
        var evidence=Hash(new{
            Schema="RAC_COUNCIL_DECLARATIONS_V1",ManifestSha256=manifest,currentPolicySha256,now,
            VoteDigests=structured.Select(Hash).Order(StringComparer.Ordinal),InvalidVoteCount=invalid,
            Status=status,Reasons=reasons.ToArray()
        });
        return new(status,manifest,evidence,accepted.Count,Array.AsReadOnly(reasons.ToArray()),
            Array.AsReadOnly(dissent.ToArray()),Array.AsReadOnly(recused.ToArray()),veto);
    }

    private static bool EligibleSeat(Seat seat,RacOrganization.Agent member)
    {
        // A founding/existing identity cannot claim an unrelated canonical role
        // merely by editing the caller's roster. Dynamic roles are still declared.
        var canonical=RacOrganization.All.SingleOrDefault(a=>string.Equals(a.Id,member.Id,StringComparison.OrdinalIgnoreCase));
        if(canonical is not null&&(canonical.Id!=member.Id||canonical.Role!=member.Role))return false;
        return seat.Competence switch
        {
            "COORDINATION"=>member.Id=="ana"&&member.Role=="COORDINATION",
            "RESEARCH"=>member.Role is "RESEARCH" or "MARKET_DISCOVERY" or "QUANTITATIVE_RESEARCH",
            "INVESTMENT"=>member.Role is "CAPITAL_ANALYSIS" or "PAPER_TRADING",
            "ECONOMICS"=>member.Role is "LIQUIDITY_COST_ANALYSIS" or "CAPITAL_ANALYSIS",
            "RISK"=>member.Id=="carlos"&&member.Role=="RISK",
            "AUDIT"=>member.Role=="AUDIT",
            _=>false
        };
    }

    private static bool ValidId(string? value)=>value is {Length:>0 and <=80}&&
        value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
    private static bool BoundedText(string? value,int max)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=max&&!value.Any(char.IsControl);
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
