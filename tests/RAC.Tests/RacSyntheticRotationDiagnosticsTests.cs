using RAC.Application;
using static RAC.Application.RacSyntheticRotationDiagnostics;

namespace RAC.Tests;

public sealed class RacSyntheticRotationDiagnosticsTests
{
    private static readonly DateTimeOffset Before=new(2026,1,5,12,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset After=Before.AddDays(7);
    private static readonly RacInstrumentIdentity A=new("B3","SYNTHA3",RacAssetClass.Equity,"BRL",null);
    private static readonly RacInstrumentIdentity B=new("B3","SYNTHB3",RacAssetClass.Equity,"BRL",null);
    private static readonly RacInstrumentIdentity C=new("B3","SYNTHC11",RacAssetClass.RealEstateFund,"BRL",null);
    private static readonly Protocol P=new(Before.AddDays(-2),Before,After,TimeSpan.FromDays(30),
        .01m,.02m,.50m,.80m,[A,B,C]);
    private static string Hash(int n)=>n.ToString("X64");
    private static RacInstrumentRevision Catalog(RacInstrumentIdentity id)=>new(id,1,"fixture_catalog",Hash(99),
        Before.AddDays(-1),Before.AddHours(-1),Before.AddDays(-2),null,"fixture_calendar",2,0,.01m,1m,2);
    private static RacInstrumentRevision[] Catalogs=>[Catalog(A),Catalog(B),Catalog(C)];
    private static Observation[] Rows=>[
        new(A,"SECTOR_A",Before,Before.AddHours(-1),Before,.4m,Hash(1)),
        new(B,"SECTOR_A",Before,Before.AddHours(-1),Before,.2m,Hash(2)),
        new(C,"SECTOR_B",Before,Before.AddHours(-1),Before,.4m,Hash(3)),
        new(A,"SECTOR_A",After,After.AddHours(-1),After,.2m,Hash(4)),
        new(B,"SECTOR_A",After,After.AddHours(-1),After,.5m,Hash(5)),
        new(C,"SECTOR_B",After,After.AddHours(-1),After,.3m,Hash(6))];
    private static Report Run(Observation[] observations)=>Assess(P,Catalogs,observations);

    [Fact]
    public void Identity_level_movement_preserves_within_sector_offset_and_costs_without_advice()
    {
        var r=Run(Rows);
        Assert.Equal("DECLARED_SYNTHETIC_MOVEMENT_ONLY",r.Status);
        Assert.Equal(3,r.ExpectedMembers);
        Assert.Equal(.30m,r.OneWayTurnover);
        Assert.Equal(.60m,r.GrossMovement);
        Assert.Equal(.006m,r.NormalCostBurden);
        Assert.Equal(.012m,r.StressCostBurden);
        var sector=Assert.Single(r.Groups,g=>g.Axis=="SECTOR"&&g.Group=="SECTOR_A");
        Assert.Equal(.6m,sector.PreviousShare);
        Assert.Equal(.7m,sector.CurrentShare);
        Assert.Equal(.1m,sector.Delta);
        var asset=Assert.Single(r.Groups,g=>g.Axis=="CLASS"&&g.Group=="Equity");
        Assert.Equal(sector.Delta,asset.Delta);
        Assert.Equal(.7m,r.MaximumCurrentGroupShare);
        Assert.False(r.Abstain);
        Assert.False(r.AllocationAuthorized);
        Assert.False(r.RecommendationProvided);
        Assert.False(r.RiskChangeAuthorized);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.ExecutionAuthorized);
        Assert.False(r.IndependentEvidenceAuthenticated);
        Assert.Equal(64,r.EvidenceSha256.Length);
    }

    [Fact]
    public void Limits_only_abstain_and_do_not_create_target_allocations_or_change_risk()
    {
        var r=Assess(P with {MaxTurnover=.2m,MaxGroupShare=.65m},Catalogs,Rows);
        Assert.Equal("DECLARED_LIMIT_ABSTAIN",r.Status);
        Assert.True(r.Abstain);
        Assert.Equal(.30m,r.OneWayTurnover);
        Assert.Contains("TURNOVER_LIMIT_EXCEEDED",r.Findings);
        Assert.Contains("GROUP_SHARE_LIMIT_EXCEEDED",r.Findings);
        Assert.False(r.AllocationAuthorized);
        Assert.False(r.RiskChangeAuthorized);
    }

    [Fact]
    public void Missing_mass_and_taxonomy_change_cannot_be_assumed_as_rotation()
    {
        var missing=Run(Rows.Skip(1).ToArray());
        var x=Rows;
        x[4]=x[4] with {Sector="SECTOR_C"};
        var changed=Run(x);
        var wrongSum=Rows;
        wrongSum[5]=wrongSum[5] with {Mass=.31m};
        foreach(var r in new[]{missing,changed,Run(wrongSum)})
        {
            Assert.True(r.Abstain);
            Assert.Equal("INCOMPLETE_MOVEMENT_ABSTAIN",r.Status);
            Assert.Equal(3,r.ExpectedMembers);
            Assert.Null(r.OneWayTurnover);
            Assert.Null(r.NormalCostBurden);
            Assert.Empty(r.Groups);
        }
        Assert.Contains("SNAPSHOT_INCOMPLETE",missing.Findings);
        Assert.Contains("TAXONOMY_CHANGED",changed.Findings);
        Assert.Contains("MASS_NOT_CONSERVED",Run(wrongSum).Findings);
    }

    [Fact]
    public void Later_prior_correction_or_unavailable_malformed_payload_never_changes_history()
    {
        var original=Run(Rows);
        var latePrior=Rows[0] with {AvailableUtc=Before.AddTicks(1),Mass=999m,Sector="INVALID",EvidenceSha256="BAD"};
        var lateCurrent=Rows[3] with {AvailableUtc=After.AddTicks(1),Mass=-1m,Sector="INVALID"};
        var a=Run([..Rows,latePrior,lateCurrent]);
        Assert.Equal(original.EvidenceSha256,a.EvidenceSha256);
        Assert.Equal(original.OneWayTurnover,a.OneWayTurnover);
        var laterCatalog=Catalog(A) with {Version=2,AvailableUtc=After.AddTicks(1),PriceTick=-1m};
        var b=Assess(P,[..Catalogs,laterCatalog],Rows);
        Assert.Equal(original.EvidenceSha256,b.EvidenceSha256);
    }

    [Fact]
    public void Unknown_member_conflicting_observations_and_incomplete_catalog_fail_closed()
    {
        var conflicting=Run([..Rows,Rows[0] with {Mass=.3m,EvidenceSha256=Hash(7)}]);
        var catalogMissing=Assess(P,[Catalog(A),Catalog(B)],Rows);
        var catalogConflict=Assess(P,[..Catalogs,Catalog(A) with {PriceTick=.02m}],Rows);
        foreach(var r in new[]{conflicting,catalogMissing,catalogConflict})
        {
            Assert.True(r.Abstain); Assert.Null(r.OneWayTurnover); Assert.Empty(r.Groups);
        }
        Assert.Contains("SNAPSHOT_AMBIGUOUS",conflicting.Findings);
        Assert.Contains("CATALOG_INCOMPLETE",catalogMissing.Findings);
        Assert.Throws<ArgumentException>(()=>Run([..Rows,Rows[0] with {Identity=A with {Symbol="SYNTHD3"}}]));
        Assert.Throws<ArgumentException>(()=>Run([..Rows,Rows[0] with {Mass=-1m}]));
    }

    [Fact]
    public void Canonical_order_offsets_and_parameter_binding_preserve_digest()
    {
        var a=Run(Rows);
        var b=Assess(P with {Roster=[C,A,B],CurrentUtc=After.ToOffset(TimeSpan.FromHours(-4))},
            Catalogs.Reverse().ToArray(),Rows.Reverse().Select(x=>x with {
                ObservedUtc=x.ObservedUtc.ToOffset(TimeSpan.FromHours(-4)),Mass=x.Mass*1.00m}).ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        var different=Assess(P with {StressCostRate=.03m},Catalogs,Rows);
        Assert.NotEqual(a.EvidenceSha256,different.EvidenceSha256);
        Assert.Equal(.018m,different.StressCostBurden);
    }

    [Fact]
    public void Rejects_real_roster_invalid_cost_limits_and_retrospective_protocol()
    {
        var nonSynthetic=A with {Symbol="ACTUAL3"};
        foreach(var p in new[]{P with {Roster=[nonSynthetic,B,C]},P with {DeclaredUtc=Before.AddTicks(1)},
            P with {PreviousUtc=After},P with {NormalCostRate=-.01m},P with {StressCostRate=.001m},
            P with {MaxGroupShare=1.01m},P with {MaxTurnover=0m}})
            Assert.Throws<ArgumentException>(()=>Assess(p,Catalogs,Rows));
    }
}
