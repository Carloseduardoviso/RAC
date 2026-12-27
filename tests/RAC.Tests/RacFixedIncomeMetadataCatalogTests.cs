using RAC.Application;

namespace RAC.Tests;

public sealed class RacFixedIncomeMetadataCatalogTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,18,0,0,TimeSpan.Zero);
    private static readonly TimeSpan Age=TimeSpan.FromDays(7);
    private static string Hash(char c)=>new(c,64);
    private static RacFixedIncomeMetadataRevision Row(
        string product="fixture-title-a",
        RacFixedIncomeFamily family=RacFixedIncomeFamily.Treasury,
        string issuer="fixture-issuer-a")
        =>new(new(issuer,product,family,"BRL"),1,"fixture-source-a",Hash('A'),
            Now.AddDays(-1),Now.AddHours(-12),Now.AddDays(-2),null,
            family==RacFixedIncomeFamily.Fund ? null : new DateOnly(2028,6,1),
            family==RacFixedIncomeFamily.Fund,RacFixedIncomeIndexer.Prefixado,
            Hash('B'),Hash('C'),Hash('D'));

    [Fact]
    public void Five_families_are_declared_metadata_only_with_explicit_terms()
    {
        var rows=new[]
        {
            Row("fixture-title-a",RacFixedIncomeFamily.Treasury),
            Row("fixture-title-b",RacFixedIncomeFamily.Cdb),
            Row("fixture-title-c",RacFixedIncomeFamily.Lci),
            Row("fixture-title-d",RacFixedIncomeFamily.Lca),
            Row("fixture-title-e",RacFixedIncomeFamily.Fund)
        };
        var snapshot=RacFixedIncomeMetadataCatalog.Build(rows,Now,Age);
        Assert.Equal(5,snapshot.Instruments.Count);
        Assert.Empty(snapshot.Findings);
        foreach(var row in rows)
        {
            var result=Assert.IsType<RacFixedIncomeMetadataInstrument>(snapshot.Resolve(row.Identity));
            Assert.Equal(row,result.Revision);
            Assert.True(result.MetadataComplete);
            Assert.False(result.OperationallyVerified);
            Assert.False(result.TradingAuthorized);
        }
        Assert.False(snapshot.OperationallyVerified);
        Assert.False(snapshot.TradingAuthorized);
        Assert.Null(snapshot.Resolve(rows[0].Identity with {IssuerId="fixture-issuer-b"}));
        Assert.Null(snapshot.Resolve(rows[0].Identity with {ProductId="fixture-title-z"}));
        Assert.Null(snapshot.Resolve(rows[0].Identity with {Family=RacFixedIncomeFamily.Cdb}));
        Assert.Null(snapshot.Resolve(rows[0].Identity with {Currency="USD"}));
    }

    [Fact]
    public void Missing_terms_or_unknown_maturity_stay_incomplete_without_default_assumptions()
    {
        var row=Row() with {MaturityDate=null,Indexer=null,LiquidityTermsSha256=null,
            CostTermsSha256=null,TaxTermsSha256=null};
        var snapshot=RacFixedIncomeMetadataCatalog.Build([row],Now,Age);
        var result=Assert.IsType<RacFixedIncomeMetadataInstrument>(snapshot.Resolve(row.Identity));
        Assert.False(result.MetadataComplete);
        Assert.Contains(snapshot.Findings,x=>x.StartsWith("INCOMPLETE_METADATA:",StringComparison.Ordinal));
        Assert.Null(result.Revision.MaturityDate);
        Assert.Null(result.Revision.Indexer);
        Assert.Null(result.Revision.LiquidityTermsSha256);
        Assert.Null(result.Revision.CostTermsSha256);
        Assert.Null(result.Revision.TaxTermsSha256);
        Assert.False(result.OperationallyVerified);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Contradictory_terms_and_invalid_input_boundary_are_rejected()
    {
        var row=Row();
        Assert.Throws<ArgumentException>(()=>RacFixedIncomeMetadataCatalog.Build(
            [row with {OpenEndedDeclared=true,MaturityDate=null}],Now,Age));
        var fund=Row(family:RacFixedIncomeFamily.Fund);
        Assert.Throws<ArgumentException>(()=>RacFixedIncomeMetadataCatalog.Build(
            [fund with {MaturityDate=new DateOnly(2028,6,1)}],Now,Age));
        Assert.Throws<ArgumentException>(()=>RacFixedIncomeMetadataCatalog.Build(
            [row with {SourceSha256="invalid"}],Now,Age));
        Assert.Throws<ArgumentException>(()=>RacFixedIncomeMetadataCatalog.Build(
            [row with {Identity=row.Identity with {Currency="USD"}}],Now,Age));
        Assert.Throws<ArgumentException>(()=>RacFixedIncomeMetadataCatalog.Build(
            Enumerable.Repeat(row,10001).ToArray(),Now,Age));
        Assert.Throws<ArgumentException>(()=>RacFixedIncomeMetadataCatalog.Build([row],default,Age));
        Assert.Throws<ArgumentException>(()=>RacFixedIncomeMetadataCatalog.Build([row],Now,TimeSpan.Zero));
    }

    [Fact]
    public void Conflicting_immutable_version_blocks_exact_identity_without_selecting_one()
    {
        var row=Row();
        var conflicting=row with {CostTermsSha256=Hash('F')};
        var snapshot=RacFixedIncomeMetadataCatalog.Build([row,conflicting],Now,Age);
        Assert.Null(snapshot.Resolve(row.Identity));
        Assert.Empty(snapshot.Instruments);
        Assert.Contains(snapshot.Findings,x=>x.StartsWith("CONFLICTING_VERSION:",StringComparison.Ordinal));
        Assert.False(snapshot.TradingAuthorized);
    }

    [Fact]
    public void Overlapping_effective_versions_block_without_latest_version_fallback()
    {
        var row=Row();
        var overlapping=row with {Version=2,EffectiveFromUtc=Now.AddHours(-1),TaxTermsSha256=Hash('F')};
        var snapshot=RacFixedIncomeMetadataCatalog.Build([row,overlapping],Now,Age);
        Assert.Null(snapshot.Resolve(row.Identity));
        Assert.Contains(snapshot.Findings,x=>x.StartsWith("AMBIGUOUS_EFFECTIVE_REVISION:",StringComparison.Ordinal));
        Assert.False(snapshot.TradingAuthorized);
    }

    [Fact]
    public void Point_in_time_future_unavailable_evidence_does_not_change_prior_digest()
    {
        var cutoff=Now.AddHours(1);
        var row=Row() with {EffectiveUntilUtc=cutoff};
        var next=Row() with {Version=2,ObservedUtc=cutoff,AvailableUtc=cutoff,EffectiveFromUtc=cutoff,
            CostTermsSha256=Hash('F')};
        var futureInvalid=next with {SourceSha256="invalid"};
        var before=RacFixedIncomeMetadataCatalog.Build([row],Now,Age);
        var mixed=RacFixedIncomeMetadataCatalog.Build([row,next,futureInvalid],Now,Age);
        Assert.Equal(before.EvidenceSha256,mixed.EvidenceSha256);
        Assert.Equal(1,mixed.Resolve(row.Identity)!.Revision.Version);
        var after=RacFixedIncomeMetadataCatalog.Build([row,next],cutoff,Age);
        Assert.Equal(2,after.Resolve(row.Identity)!.Revision.Version);
        Assert.NotEqual(before.EvidenceSha256,after.EvidenceSha256);
        Assert.False(after.TradingAuthorized);
    }

    [Fact]
    public void Stale_current_revision_does_not_fall_back_to_previous_effective_terms()
    {
        var row=Row() with {EffectiveUntilUtc=Now.AddHours(-1)};
        var stale=Row() with {Version=2,ObservedUtc=Now.AddDays(-8),
            AvailableUtc=Now.AddDays(-7),EffectiveFromUtc=Now.AddHours(-1)};
        var snapshot=RacFixedIncomeMetadataCatalog.Build([row,stale],Now,Age);
        Assert.Null(snapshot.Resolve(row.Identity));
        Assert.Contains(snapshot.Findings,x=>x.StartsWith("STALE_METADATA:",StringComparison.Ordinal));
        Assert.False(snapshot.TradingAuthorized);
    }

    [Fact]
    public void Exact_duplicates_and_equivalent_utc_offsets_preserve_canonical_snapshot()
    {
        var a=Row();
        var b=Row("fixture-title-b",RacFixedIncomeFamily.Cdb);
        var offset=TimeSpan.FromHours(-4);
        var aOffset=a with {ObservedUtc=a.ObservedUtc.ToOffset(offset),AvailableUtc=a.AvailableUtc.ToOffset(offset),
            EffectiveFromUtc=a.EffectiveFromUtc.ToOffset(offset)};
        var expected=RacFixedIncomeMetadataCatalog.Build([a,b],Now,Age);
        var actual=RacFixedIncomeMetadataCatalog.Build([b,aOffset,a],Now.ToOffset(offset),Age);
        Assert.Equal(expected.EvidenceSha256,actual.EvidenceSha256);
        Assert.Equal(2,actual.Instruments.Count);
        Assert.Empty(actual.Findings);
        Assert.Equal(a,actual.Resolve(a.Identity)!.Revision);
        Assert.False(actual.TradingAuthorized);
    }
}
