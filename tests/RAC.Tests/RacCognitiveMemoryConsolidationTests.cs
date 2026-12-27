using RAC.Application;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCognitiveMemoryConsolidationTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,18,0,0,TimeSpan.Zero);
    private static readonly RacBrainScope Own=new("AGENT","fixture");
    private static string Digest(char c)=>new(c,64);
    private static RacCognitiveMemoryEnvelope Entry(int id,string kind="EPISODIC",string basis="EVIDENCE",
        char value='B',char origin='C',RacBrainScope? scope=null,char subject='A')
        =>RacCognitiveMemoryConsolidation.Seal(new(scope??Own,new Guid(id,0,0,new byte[8]),kind,
            Digest(subject),Digest('D'),Digest(value),basis,Digest(origin),Now.AddHours(-2),Now.AddHours(2)));

    [Theory]
    [InlineData("EPISODIC")]
    [InlineData("SEMANTIC")]
    [InlineData("PROCEDURAL")]
    [InlineData("FINANCIAL")]
    [InlineData("CORRECTIVE")]
    [InlineData("SCIENTIFIC")]
    public void TypesPreserveDeclaredBasisWithoutCertifyingOrAuthorizing(string kind)
    {
        var evidence=Entry(1,kind);
        var hypothesis=Entry(2,kind,"HYPOTHESIS",origin:'E');
        var r=RacCognitiveMemoryConsolidation.Consolidate(Own,[hypothesis,evidence],Now);
        var claim=Assert.Single(r.Claims);
        Assert.Equal(kind,claim.Kind);
        Assert.Equal(new[]{Digest('C')},claim.EvidenceDigests);
        Assert.Equal(new[]{Digest('E')},claim.HypothesisDigests);
        Assert.False(r.OriginVerified);
        Assert.False(r.AuthorizationVerified);
        Assert.False(r.PromotionAuthorized);
        Assert.False(r.ExecutionAuthorized);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void AliasesOfIdenticalOriginDoNotMultiplyEvidenceAndOrderingIsCanonical()
    {
        var a=Entry(1);
        var alias=Entry(2);
        var hypothesisAlias=Entry(3,basis:"HYPOTHESIS");
        var other=Entry(4,origin:'E');
        var report=RacCognitiveMemoryConsolidation.Consolidate(Own,[a,alias,other,a,hypothesisAlias],Now);
        var claim=Assert.Single(report.Claims);
        Assert.Equal(new[]{Digest('C'),Digest('E')},claim.EvidenceDigests);
        Assert.Equal(new[]{Digest('C')},claim.HypothesisDigests);
        // The same source can be cited as a hypothesis, but never independently counted twice.
        Assert.Equal(2,claim.DistinctOriginCount);
        Assert.Equal(report.SnapshotSha256,RacCognitiveMemoryConsolidation.Consolidate(Own,[other,hypothesisAlias,alias,a],Now).SnapshotSha256);
    }

    [Fact]
    public void CurrentConflictsAreQuarantinedAcrossBasisWithoutVotingOrChoosingMostRecent()
    {
        var a=Entry(1);
        var b=Entry(2,basis:"HYPOTHESIS",value:'F',origin:'E');
        var other=Entry(3,kind:"SEMANTIC");
        var r=RacCognitiveMemoryConsolidation.Consolidate(Own,[a,b,other],Now);
        Assert.Contains("CONTRADICTORY_CLAIM",r.Reasons);
        Assert.Equal("SEMANTIC",Assert.Single(r.Claims).Kind);
        Assert.Equal("PARTIAL_QUARANTINED",r.Status);
        Assert.False(r.PromotionAuthorized);
    }

    [Fact]
    public void TimeBoundariesAndSourceIdentityConflictsCannotBecomeCurrentClaims()
    {
        var a=Entry(1);
        var expired=RacCognitiveMemoryConsolidation.Seal(a.Statement with {Id=Guid.NewGuid(),ExpiresUtc=Now});
        var future=RacCognitiveMemoryConsolidation.Seal(a.Statement with {Id=Guid.NewGuid(),ObservedUtc=Now.AddMinutes(1)});
        var collision=RacCognitiveMemoryConsolidation.Seal(a.Statement with {ValueSha256=Digest('F')});
        var tamper=Entry(4,subject:'F') with {Statement=Entry(4,subject:'E').Statement};
        var r=RacCognitiveMemoryConsolidation.Consolidate(Own,[a,expired,future,collision,tamper],Now);
        Assert.Empty(r.Claims);
        Assert.Contains("CONFLICTING_SOURCE_ID",r.Reasons);
        Assert.Contains("OUTSIDE_VALIDITY_WINDOW",r.Reasons);
        Assert.Contains("DIGEST_MISMATCH",r.Reasons);
    }

    [Fact]
    public void ForeignMalformedMetadataCannotAffectScopeOutputOrLeakContent()
    {
        var own=Entry(1);
        var foreign=Entry(2,scope:new("AGENT","private-hidden"),subject:'F');
        foreign=foreign with {Statement=foreign.Statement with {Kind="SECRET_HIDDEN"},EnvelopeSha256="INVALID"};
        var ownReport=RacCognitiveMemoryConsolidation.Consolidate(Own,[own],Now);
        var mixed=RacCognitiveMemoryConsolidation.Consolidate(Own,[foreign,own],Now);
        Assert.Equal(ownReport.SnapshotSha256,mixed.SnapshotSha256);
        var json=JsonSerializer.Serialize(mixed);
        Assert.DoesNotContain("private-hidden",json);
        Assert.DoesNotContain("SECRET_HIDDEN",json);
        Assert.DoesNotContain(Digest('F'),json);
    }

    [Fact]
    public void InvalidFieldsRejectAndHypothesisOnlyStaysHypothesis()
    {
        var hypothesis=Entry(1,basis:"HYPOTHESIS");
        var r=RacCognitiveMemoryConsolidation.Consolidate(Own,[hypothesis],Now);
        Assert.Empty(Assert.Single(r.Claims).EvidenceDigests);
        Assert.Throws<ArgumentException>(()=>RacCognitiveMemoryConsolidation.Seal(hypothesis.Statement with {Kind="UNCLASSIFIED"}));
        Assert.Throws<ArgumentException>(()=>RacCognitiveMemoryConsolidation.Seal(hypothesis.Statement with {ValueSha256="free text"}));
        Assert.Throws<ArgumentException>(()=>RacCognitiveMemoryConsolidation.Seal(hypothesis.Statement with {Basis="APPROVED"}));
        Assert.Throws<ArgumentException>(()=>RacCognitiveMemoryConsolidation.Consolidate(new("OWNER","fixture"),[hypothesis],Now));
        Assert.Throws<ArgumentException>(()=>RacCognitiveMemoryConsolidation.Consolidate(Own,[hypothesis],default));
    }

    [Theory]
    [InlineData(2,1)]
    [InlineData(1,2)]
    public void Declared_count_must_match_actual_envelopes(int declared,int actual)
    {
        var own=Entry(1);
        var input=new DeclaredCountEnvelopes(declared,actual,own);
        AssertInvalidProjection(input);
        Assert.Equal(1,input.Enumerations);
    }

    [Fact]
    public void Excess_input_is_rejected_after_one_bounded_probe_without_metadata_diagnostics()
    {
        var foreign=Entry(1,scope:new("AGENT","private-hidden")) with {EnvelopeSha256="SECRET_HIDDEN"};
        var input=new DeclaredCountEnvelopes(1,10001,foreign);
        AssertInvalidProjection(input);
        Assert.Equal(1,input.Enumerations);
        Assert.Equal(2,input.Yielded);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10001)]
    public void Invalid_declared_count_blocks_before_enumeration(int declared)
    {
        var input=new DeclaredCountEnvelopes(declared,1,Entry(1));
        AssertInvalidProjection(input);
        Assert.Equal(0,input.Enumerations);
        Assert.Equal(0,input.Yielded);
    }

    [Fact]
    public void Count_drift_after_enumeration_is_invalid_even_when_snapshot_length_matches()
    {
        var input=new DeclaredCountEnvelopes(1,1,Entry(1),2);
        AssertInvalidProjection(input);
        Assert.Equal(1,input.Enumerations);
        Assert.Equal(1,input.Yielded);
    }

    [Fact]
    public void Exact_capacity_preserves_idempotent_scope_local_claims_and_no_authority()
    {
        var own=Entry(1);
        var foreign=Entry(2,scope:new("AGENT","private-hidden"),subject:'F');
        foreign=foreign with {Statement=foreign.Statement with {Kind="SECRET_HIDDEN"},EnvelopeSha256="INVALID"};
        var rows=Enumerable.Repeat(own,5000).Concat(Enumerable.Repeat(foreign,5000)).ToArray();
        var expected=RacCognitiveMemoryConsolidation.Consolidate(Own,[own],Now);
        var actual=RacCognitiveMemoryConsolidation.Consolidate(Own,rows,Now);
        Assert.Equal(expected.Status,actual.Status);
        Assert.Equal(expected.SnapshotSha256,actual.SnapshotSha256);
        Assert.Empty(actual.Reasons);
        Assert.Single(actual.Claims);
        var json=JsonSerializer.Serialize(actual);
        Assert.DoesNotContain("private-hidden",json);
        Assert.DoesNotContain("SECRET_HIDDEN",json);
        Assert.DoesNotContain(Digest('F'),json);
        Assert.False(actual.OriginVerified);
        Assert.False(actual.AuthorizationVerified);
        Assert.False(actual.PromotionAuthorized);
        Assert.False(actual.ExecutionAuthorized);
        Assert.False(actual.TradingAuthorized);
    }

    private static void AssertInvalidProjection(IReadOnlyList<RacCognitiveMemoryEnvelope> input)
    {
        var error=Assert.Throws<ArgumentException>(()=>RacCognitiveMemoryConsolidation.Consolidate(Own,input,Now));
        Assert.Equal("Invalid cognitive memory projection.",error.Message);
    }

    private sealed class DeclaredCountEnvelopes(
        int declared,int actual,RacCognitiveMemoryEnvelope row,int? finalCount=null)
        : IReadOnlyList<RacCognitiveMemoryEnvelope>
    {
        public int Count=>Enumerations>0 ? finalCount??declared : declared;
        public int Enumerations {get;private set;}
        public int Yielded {get;private set;}
        public RacCognitiveMemoryEnvelope this[int index]=>index>=0&&index<actual
            ? row : throw new ArgumentOutOfRangeException(nameof(index));
        public IEnumerator<RacCognitiveMemoryEnvelope> GetEnumerator()
        {
            Enumerations++;
            for(var i=0;i<actual;i++)
            {
                Yielded++;
                yield return row;
            }
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()=>GetEnumerator();
    }
}
