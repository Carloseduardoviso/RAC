using RAC.Application;
using Xunit;

namespace RAC.Tests;

public sealed class RacSourceQualityInventoryTests
{
    private static readonly DateTimeOffset Cutoff=new(2026,1,10,12,0,0,TimeSpan.Zero);
    private const string Sha="AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private static RacSourceQualityDeclaration Evidence(string source="b3")=>new(source,Sha,Cutoff.AddDays(-1),Cutoff.AddDays(-1),
        Provenance:true,Independent:true,Transparent:true,Reproducible:true,ConflictDisclosed:true,
        Available:true,Consistent:true,LicenseDeclared:true,Relevant:true,CostMinorUnits:0,CostCurrency:"BRL");
    private static RacSourceQualityInventorySnapshot Build(params RacSourceQualityDeclaration[] evidence)=>
        RacSourceQualityInventory.Build(evidence,Cutoff,TimeSpan.FromDays(7));

    [Fact]
    public void CompleteCatalogIncludingUnknownsIsStableAndNeverAuthorizesUse()
    {
        var report=Build(Evidence());
        Assert.Equal(FinancialSourceCatalog.Sources.Select(x=>x.Id).OrderBy(x=>x,StringComparer.Ordinal),report.Sources.Select(x=>x.SourceId));
        Assert.Equal(FinancialSourceCatalog.Sources.Count-1,report.Sources.Count(x=>x.Status=="MISSING_DECLARATION"));
        var row=Assert.Single(report.Sources,x=>x.SourceId=="b3");
        Assert.Equal("HUMAN_REVIEW_ONLY",row.Status);
        Assert.Equal(100,row.RubricScore);
        Assert.Equal(0,row.DeclaredCostMinorUnits);
        Assert.Equal("BRL",row.DeclaredCostCurrency);
        Assert.False(report.SourceVerified);Assert.False(report.LicenseVerified);Assert.False(report.IndependentReviewVerified);
        Assert.False(report.AcquisitionAuthorized);Assert.False(report.TradingAuthorized);Assert.False(report.QuarantineApplied);
    }

    [Fact]
    public void UnknownCostIsNotZeroAndPaidDeclarationDoesNotAuthorizeSpending()
    {
        var report=Build(Evidence() with { CostMinorUnits=null,CostCurrency=null },Evidence("bcb") with { CostMinorUnits=50 });
        var unknown=Assert.Single(report.Sources,x=>x.SourceId=="b3");
        Assert.Equal("INSUFFICIENT_DECLARATIONS",unknown.Status);
        Assert.Null(unknown.DeclaredCostMinorUnits);Assert.Null(unknown.DeclaredCostCurrency);
        var paid=Assert.Single(report.Sources,x=>x.SourceId=="bcb");
        Assert.Equal("DECLARED_COST_REVIEW_REQUIRED",paid.Status);
        Assert.Equal(50,paid.DeclaredCostMinorUnits);
        Assert.False(report.AcquisitionAuthorized);
    }

    [Fact]
    public void KnownAdverseDeclarationsAreQuarantineCandidatesEvenWithHighRubricScore()
    {
        foreach(var item in new[] { Evidence() with { Consistent=false },Evidence() with { LicenseDeclared=false },
            Evidence() with { Available=false },Evidence() with { Provenance=false },Evidence() with { Independent=false },
            Evidence() with { ConflictDisclosed=false },Evidence() with { Relevant=false } })
        {
            var report=Build(item);
            var row=Assert.Single(report.Sources,x=>x.SourceId=="b3");
            Assert.Equal("QUARANTINE_REVIEW_REQUIRED",row.Status);
            Assert.Equal(1,row.HistoricalAdverseCount);
            Assert.False(report.QuarantineApplied);Assert.False(report.SourceVerified);
        }
    }

    [Fact]
    public void LaterPositiveDoesNotEraseEarlierAdverseDeclaration()
    {
        var old=Evidence() with { ObservedUtc=Cutoff.AddDays(-3),AvailableUtc=Cutoff.AddDays(-3),Consistent=false };
        var row=Assert.Single(Build(old,Evidence()).Sources,x=>x.SourceId=="b3");
        Assert.Equal("QUARANTINE_REVIEW_REQUIRED",row.Status);
        Assert.Equal(2,row.KnownDeclarationCount);
        Assert.Equal(1,row.HistoricalAdverseCount);
    }

    [Fact]
    public void ConflictingSameObservationCannotBeResolvedByLaterAvailabilityOrFallback()
    {
        var current=Evidence();
        var conflict=current with { Consistent=false,AvailableUtc=Cutoff };
        var older=current with { ObservedUtc=Cutoff.AddDays(-2),AvailableUtc=Cutoff.AddDays(-2) };
        var row=Assert.Single(Build(older,current,conflict).Sources,x=>x.SourceId=="b3");
        Assert.Equal("AMBIGUOUS_DECLARATIONS",row.Status);
        Assert.Equal(3,row.KnownDeclarationCount);
        Assert.Null(row.RubricScore);Assert.Null(row.DeclaredCostMinorUnits);
    }

    [Fact]
    public void ExactDuplicatesOrderAndFutureEvidenceDoNotChangeHistoricalDigest()
    {
        var current=Evidence();var other=Evidence("bcb");
        var future=current with { SourceId="unknown",AvailableUtc=Cutoff.AddSeconds(1),ObservedUtc=Cutoff.AddDays(1),CostMinorUnits=-1 };
        var baseline=Build(current,other);
        var replay=Build(future,other,current,current);
        Assert.Equal(baseline.EvidenceSha256,replay.EvidenceSha256);
        Assert.Equal(baseline.Sources.ToArray(),replay.Sources.ToArray());
        Assert.NotEqual(baseline.EvidenceSha256,Build(current with { Consistent=false },other).EvidenceSha256);
    }

    [Fact]
    public void StaleEvidenceIsNotCurrentEvenWhenAvailableRecently()
    {
        var item=Evidence() with { ObservedUtc=Cutoff.AddDays(-8),AvailableUtc=Cutoff };
        var row=Assert.Single(Build(item).Sources,x=>x.SourceId=="b3");
        Assert.Equal("STALE_DECLARATION",row.Status);
        Assert.Null(row.RubricScore);Assert.Null(row.DeclaredCostMinorUnits);
    }

    [Fact]
    public void MissingRubricAndMetadataRemainUnknown()
    {
        var row=Assert.Single(Build(Evidence() with { Provenance=null,Consistent=null,LicenseDeclared=null }).Sources,x=>x.SourceId=="b3");
        Assert.Equal("INSUFFICIENT_DECLARATIONS",row.Status);
        Assert.Equal(1,row.UnknownRubricCriteria);
        Assert.Equal(70,row.RubricScore);
    }

    [Fact]
    public void InvalidKnownAliasHashTemporalAndCostAreFailClosed()
    {
        foreach(var item in new[] { Evidence() with { SourceId="B3" },Evidence() with { SourceId="unknown" },
            Evidence() with { EvidenceSha256=Sha.ToLowerInvariant() },Evidence() with { CostMinorUnits=1,CostCurrency=null },
            Evidence() with { CostMinorUnits=null,CostCurrency="BRL" },Evidence() with { CostMinorUnits=-1 },
            Evidence() with { CostCurrency="btc" },Evidence() with { ObservedUtc=Cutoff,AvailableUtc=Cutoff.AddSeconds(-1) } })
            Assert.Throws<ArgumentException>(()=>Build(item));
        Assert.Throws<ArgumentException>(()=>Build(Enumerable.Repeat(Evidence(),10001).ToArray()));
        Assert.Throws<ArgumentException>(()=>RacSourceQualityInventory.Build([],Cutoff,TimeSpan.FromDays(366)));
    }
    [Fact]
    public void EarlierConflictRemainsBlockedEvenAfterNewPositiveAndOffsetsCanonicalize()
    {
        var newer=Evidence();
        var older=newer with { ObservedUtc=Cutoff.AddDays(-3),AvailableUtc=Cutoff.AddDays(-3) };
        var report=Build(older,older with { LicenseDeclared=false },newer);
        Assert.Equal("AMBIGUOUS_DECLARATIONS",Assert.Single(report.Sources,x=>x.SourceId=="b3").Status);
        Assert.Equal(Build(newer).EvidenceSha256,Build(newer with
        {
            ObservedUtc=newer.ObservedUtc.ToOffset(TimeSpan.FromHours(-4)),
            AvailableUtc=newer.AvailableUtc.ToOffset(TimeSpan.FromHours(-4))
        }).EvidenceSha256);
    }
}
