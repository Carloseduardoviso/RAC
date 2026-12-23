using RAC.Application;
using static RAC.Application.RacEnvironmentIsolationPreflight;

namespace RAC.Tests;

public sealed class RacEnvironmentIsolationPreflightTests
{
    private static readonly DateTimeOffset Declared = new(2026,12,23,12,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Declared.AddHours(1);
    private static readonly string[] Purposes = ["DEVELOPMENT","LABORATORY","TRAINING","SIMULATION","PAPER","TESTNET","PRODUCTION","DISASTER_RECOVERY"];
    private static string H(int i) => i.ToString("X64");
    private static Boundary Resources(int start) => new(H(start),H(start+1),H(start+2),H(start+3),H(start+4),H(start+5));

    private static EnvironmentDeclaration Disabled(string purpose) =>
        new(purpose,false,null,null,null,false,false,false,false);

    private static EnvironmentDeclaration Enabled(string purpose,int offset,string dataClass="SYNTHETIC_ONLY") =>
        new(purpose,true,dataClass,Resources(offset),purpose,false,false,false,false);

    private static Manifest Plan(bool dr=false) => new(Declared,TimeSpan.FromDays(1),
        TimeSpan.FromMinutes(5),TimeSpan.FromMinutes(10),Purposes.Select(p=>p switch
        {
            "DEVELOPMENT"=>Enabled(p,10),
            "LABORATORY"=>Enabled(p,20),
            "PAPER"=>Enabled(p,30,"SYNTHETIC_AND_CACHED_PUBLIC"),
            "DISASTER_RECOVERY" when dr=>Enabled(p,40,"RESTORE_SYNTHETIC_COPY"),
            _=>Disabled(p)
        }).ToArray());

    private static Manifest Change(Manifest m,string purpose,Func<EnvironmentDeclaration,EnvironmentDeclaration> change) =>
        m with { Environments=m.Environments.Select(x=>x.Purpose==purpose?change(x):x).ToArray() };

    private static RestoreDeclaration Restore(Manifest m) =>
        new("DEVELOPMENT",m.Environments.Single(x=>x.Purpose=="DEVELOPMENT").Resources!.DataStoreSha256,
            m.Environments.Single(x=>x.Purpose=="DISASTER_RECOVERY").Resources!.DataStoreSha256,H(101),
            new RacRecoveryObjectiveAssessment.Evidence(Declared.AddMinutes(10),Declared.AddMinutes(9),
                Declared.AddMinutes(8),100,98,H(102),H(102),TimeSpan.FromMinutes(3),true,true,true,true));

    [Fact]
    public void OptionalSubsetCanBeReadyWithoutProvisioningOtherPurposes()
    {
        var r=Assess(Plan(),null,Now);
        Assert.Equal("DECLARED_ISOLATION_READY_FOR_REVIEW",r.Status);
        Assert.Equal(8,r.PurposeCount);
        Assert.Equal(3,r.ConfiguredCount);
        Assert.False(r.OperationallyVerified);
        Assert.False(r.ResourceIdentityAuthenticated);
        Assert.False(r.DataIsolationVerified);
        Assert.False(r.PermissionIsolationVerified);
        Assert.False(r.ProvisioningAuthorized);
        Assert.False(r.ActivationAuthorized);
        Assert.False(r.TestnetAuthorized);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void EightKnownPurposesExactlyOnceAndAtLeastOneConfigured()
    {
        var p=Plan();
        Assert.Contains("PURPOSE_COVERAGE_INVALID",Assess(p with { Environments=p.Environments.Take(7).ToArray() },null,Now).Findings);
        Assert.Contains("PURPOSE_COVERAGE_INVALID",Assess(p with { Environments=p.Environments.Append(p.Environments[0]).ToArray() },null,Now).Findings);
        Assert.Contains("PURPOSE_COVERAGE_INVALID",Assess(Change(p,"PAPER",x=>x with { Purpose="UNKNOWN" }),null,Now).Findings);
        Assert.Contains("NO_CONFIGURED_ENVIRONMENT",Assess(p with { Environments=Purposes.Select(Disabled).ToArray() },null,Now).Findings);
    }

    [Theory]
    [InlineData("TESTNET")]
    [InlineData("PRODUCTION")]
    public void ForbiddenPurposeCannotBeConfiguredEvenWithDeclaredIsolation(string purpose)
    {
        var p=Change(Plan(),purpose,x=>Enabled(purpose,50));
        Assert.Contains("RESTRICTED_PURPOSE_CONFIGURED",Assess(p,null,Now).Findings);
        p=Change(Plan(),purpose,x=>x with { Resources=Resources(50) });
        Assert.Contains("DISABLED_PURPOSE_HAS_METADATA",Assess(p,null,Now).Findings);
    }

    [Fact]
    public void EnabledResourcesRequireCanonicalDistinctDigests()
    {
        var p=Change(Plan(),"LABORATORY",x=>x with { Resources=null });
        Assert.Contains("BOUNDARY_INVALID",Assess(p,null,Now).Findings);
        p=Change(Plan(),"LABORATORY",x=>x with { Resources=x.Resources! with { CredentialScopeSha256="raw secret" } });
        Assert.Contains("BOUNDARY_INVALID",Assess(p,null,Now).Findings);
        p=Change(Plan(),"LABORATORY",x=>x with { Resources=x.Resources! with { QueueSha256=H(10) } });
        Assert.Contains("BOUNDARY_REUSED",Assess(p,null,Now).Findings);
        p=Change(Plan(),"LABORATORY",x=>x with { Resources=x.Resources! with { QueueSha256=H(20) } });
        Assert.Contains("BOUNDARY_REUSED",Assess(p,null,Now).Findings);
    }

    [Fact]
    public void PermissionsDataAndNetworkAreScopedToIsolatedPurpose()
    {
        var p=Plan();
        Assert.Contains("SCOPE_VIOLATION",Assess(Change(p,"LABORATORY",x=>x with { WritableScope="DEVELOPMENT" }),null,Now).Findings);
        Assert.Contains("SCOPE_VIOLATION",Assess(Change(p,"LABORATORY",x=>x with { CrossEnvironmentAccess=true }),null,Now).Findings);
        Assert.Contains("SCOPE_VIOLATION",Assess(Change(p,"PAPER",x=>x with { ExternalOrdersEnabled=true }),null,Now).Findings);
        Assert.Contains("SCOPE_VIOLATION",Assess(Change(p,"PAPER",x=>x with { ExternalEgressEnabled=true }),null,Now).Findings);
        Assert.Contains("SCOPE_VIOLATION",Assess(Change(p,"PAPER",x=>x with { RealData=true }),null,Now).Findings);
        Assert.Contains("DATA_CLASS_INVALID",Assess(Change(p,"DEVELOPMENT",x=>x with { DataClass="RESTORE_SYNTHETIC_COPY" }),null,Now).Findings);
    }

    [Fact]
    public void RestoreMustUseExplicitDistinctSourceTargetAndPassedStage02Evidence()
    {
        var p=Plan(true);var r=Restore(p);
        Assert.Equal("DECLARED_ISOLATION_READY_FOR_REVIEW",Assess(p,r,Now).Status);
        Assert.Contains("RESTORE_DECLARATION_INVALID",Assess(p,null,Now).Findings);
        Assert.Contains("RESTORE_DECLARATION_INVALID",Assess(Plan(),r,Now).Findings);
        Assert.Contains("RESTORE_DECLARATION_INVALID",Assess(p,r with { SourcePurpose="TRAINING" },Now).Findings);
        Assert.Contains("RESTORE_DECLARATION_INVALID",Assess(p,r with { TargetDataStoreSha256=r.SourceDataStoreSha256 },Now).Findings);
        Assert.Contains("RESTORE_DECLARATION_INVALID",Assess(p,r with { LineageSha256=r.SourceDataStoreSha256 },Now).Findings);
        Assert.Contains("RECOVERY_OBJECTIVES_NOT_MET",Assess(p,r with { Evidence=r.Evidence with { NoOrders=false } },Now).Findings);
        Assert.Contains("RECOVERY_OBJECTIVES_NOT_MET",Assess(p,r with { Evidence=r.Evidence with { RecoveryDuration=TimeSpan.FromMinutes(11) } },Now).Findings);
        Assert.Contains("RECOVERY_OBJECTIVES_NOT_MET",Assess(p,r with { Evidence=r.Evidence with { RecoveredCheckpointSha256=H(200) } },Now).Findings);
    }

    [Fact]
    public void ManifestDigestCanonicalAndBindsAllBoundariesAndRestoreEvidence()
    {
        var p=Plan(true);var r=Restore(p);var baseline=Assess(p,r,Now);
        Assert.NotNull(baseline.ManifestSha256);
        Assert.Equal(baseline.ManifestSha256,Assess(p with { Environments=p.Environments.Reverse().ToArray() },r,Now).ManifestSha256);
        Assert.NotEqual(baseline.ManifestSha256,Assess(Change(p,"LABORATORY",x=>x with { Resources=x.Resources! with { QueueSha256=H(999) } }),r,Now).ManifestSha256);
        Assert.NotEqual(baseline.ManifestSha256,Assess(p,r with { LineageSha256=H(103) },Now).ManifestSha256);
    }

    [Fact]
    public void StaleFutureOrUncanonicalManifestClockCannotBeApproved()
    {
        var p=Plan();
        Assert.Contains("MANIFEST_TIME_INVALID",Assess(p,null,Now.AddDays(2)).Findings);
        Assert.Contains("MANIFEST_TIME_INVALID",Assess(p with { DeclaredUtc=Now.AddSeconds(1) },null,Now).Findings);
        Assert.Contains("MANIFEST_TIME_INVALID",Assess(p with { DeclaredUtc=Declared.ToOffset(TimeSpan.FromHours(-4)) },null,Now).Findings);
        Assert.Contains("MANIFEST_TIME_INVALID",Assess(p with { MaxEvidenceAge=TimeSpan.Zero },null,Now).Findings);
        var dr=Plan(true);var r=Restore(dr);
        Assert.Contains("RESTORE_DECLARATION_INVALID",Assess(dr,r with { Evidence=r.Evidence with { IncidentUtc=Now.AddSeconds(1) } },Now).Findings);
    }
}
