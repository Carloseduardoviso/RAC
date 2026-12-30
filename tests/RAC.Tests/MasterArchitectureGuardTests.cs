using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterArchitectureGuardTests
{
    private const string Domain = "src/RAC.Domain/RAC.Domain.csproj";
    private const string Application = "src/RAC.Application/RAC.Application.csproj";
    private const string Infrastructure = "src/RAC.Infrastructure/RAC.Infrastructure.csproj";
    private const string Api = "src/RAC.Api/RAC.Api.csproj";
    private const string Web = "src/RAC.Web/RAC.Web.csproj";
    private const string History = "src/RAC.HistoryResearch/RAC.HistoryResearch.csproj";
    private const string Tests = "tests/RAC.Tests/RAC.Tests.csproj";
    private const string Master = "tools/RAC.MasterCli/RAC.MasterCli.csproj";
    private const string LocalSmoke = "tools/RAC.LocalChecklistSmoke/RAC.LocalChecklistSmoke.csproj";
    private const string FullRecovery = "tools/RAC.FullRecoverySchema/RAC.FullRecoverySchema.csproj";
    private static readonly string[] Known = [Domain, Application, Infrastructure, Api, Web, History, Tests,
        Master, LocalSmoke, FullRecovery, "tools/RAC.RuntimeUpgradePlan/RAC.RuntimeUpgradePlan.csproj", "tools/RAC.AdminSetup/RAC.AdminSetup.csproj", "tools/RAC.BinanceSetup/RAC.BinanceSetup.csproj",
        "tools/RAC.SqlTlsProbe/RAC.SqlTlsProbe.csproj", "tools/RAC.TestnetSetup/RAC.TestnetSetup.csproj", "tools/RAC.CandidateBootstrap/RAC.CandidateBootstrap.csproj", "tests/RAC.CandidateBootstrap.Tests/RAC.CandidateBootstrap.Tests.csproj","tools/RAC.HostTelemetry/RAC.HostTelemetry.csproj","tools/RAC.PaperRoutingHarness/RAC.PaperRoutingHarness.csproj","tools/RAC.UniversityCohortDemo/RAC.UniversityCohortDemo.csproj"];

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "rac-architecture-" + Guid.NewGuid().ToString("N"));
        public Fixture()
        {
            foreach (var project in Known) Write(project, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            Write("RAC.slnx", "<Solution>" + string.Concat(Known.Select(p => $"<Project Path=\"{p}\"/>")) + "</Solution>");
            Project(Application, """<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj"/>""");
            Project(Infrastructure, """<ProjectReference Include="..\RAC.Application\RAC.Application.csproj"/>""");
            Project(Api, """<ProjectReference Include="../RAC.Infrastructure/RAC.Infrastructure.csproj"/>""");
            Project(Tests, """<ProjectReference Include="../../src/RAC.Web/RAC.Web.csproj" ReferenceOutputAssembly="false"/>""");
        }
        public void Project(string path, string items) => Write(path, $"<Project><ItemGroup>{items}</ItemGroup></Project>");
        public void Write(string relative, string content)
        {
            var path = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        public void Dispose() => Directory.Delete(Root, true);
    }

    [Fact]
    public void ValidLiteralGraphIsNotAClaimOfEvaluatedBuildOrAuthorization()
    {
        using var f = new Fixture();
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.True(report.LiteralGraphCompliant, string.Join("\n", report.Findings));
        Assert.True(report.ProjectDiscoveryComplete);
        Assert.False(report.EvaluatedBuildGraphVerified);
        Assert.False(report.DeploymentAuthorized);
        Assert.Equal(4, report.Edges.Count);
        Assert.Contains(report.Edges, e => e.Source == Application && e.Target == Domain);
        Assert.Contains(report.Edges, e => e.Source == Tests && e.Target == Web);
    }

    [Fact]
    public void DomainCannotDependOnInfrastructureAndWebCannotDependOnApi()
    {
        using var f = new Fixture();
        f.Project(Domain, """<ProjectReference Include="../RAC.Infrastructure/RAC.Infrastructure.csproj"/>""");
        f.Project(Web, """<ProjectReference Include="../RAC.Api/RAC.Api.csproj"/>""");
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.False(report.LiteralGraphCompliant);
        Assert.Contains(report.Findings, x => x.StartsWith("FORBIDDEN_REFERENCE:" + Domain, StringComparison.Ordinal));
        Assert.Contains(report.Findings, x => x.StartsWith("FORBIDDEN_REFERENCE:" + Web, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<ProjectReference Include=\"../../../../outside.csproj\"/>")]
    [InlineData("<ProjectReference Include=\"C:/private/sentinel-secret.csproj\"/>")]
    [InlineData("<ProjectReference Include=\"$(UnknownProject)\"/>")]
    [InlineData("<ProjectReference Include=\"../*/Unknown.csproj\"/>")]
    [InlineData("<ProjectReference Include=\"../RAC.Domain/RAC.Domain.csproj;../RAC.Api/RAC.Api.csproj\"/>")]
    [InlineData("<ProjectReference Remove=\"../RAC.Domain/RAC.Domain.csproj\"/>")]
    public void NonLiteralAndEscapingReferencesDoNotReadOrExposeTargets(string xml)
    {
        using var f = new Fixture();
        f.Project(Application, xml);
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.False(report.LiteralGraphCompliant);
        Assert.Contains(report.Findings, x => x == "UNSUPPORTED_REFERENCE:" + Application);
        Assert.DoesNotContain(report.Findings, x => x.Contains("sentinel-secret", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Edges, e => e.Source == Application);
    }

    [Fact]
    public void MissingUnknownAndCaseMismatchRequireReview()
    {
        using var f = new Fixture();
        File.Delete(Path.Combine(f.Root, Domain));
        f.Write("tools/Extra/Extra.csproj", "<Project/>");
        f.Project(Infrastructure, """<ProjectReference Include="../rac.application/rac.application.csproj"/>""");
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.False(report.LiteralGraphCompliant);
        Assert.Contains("PROJECT_MISSING_OR_UNSAFE:" + Domain, report.Findings);
        Assert.Contains("UNCLASSIFIED_PROJECT:tools/Extra/Extra.csproj", report.Findings);
        Assert.Contains("UNKNOWN_REFERENCE:" + Infrastructure, report.Findings);
    }

    [Fact]
    public void XmlImportAndDtdAreNotEvaluated()
    {
        using var f = new Fixture();
        f.Write(Master, """<Project><Import Project="C:/private/sentinel-secret.targets"/></Project>""");
        f.Write(Domain, """<!DOCTYPE Project [<!ENTITY e SYSTEM "file:///C:/private/sentinel-secret.txt">]><Project>&e;</Project>""");
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.False(report.LiteralGraphCompliant);
        Assert.Contains("UNEVALUATED_PROJECT_CONSTRUCT:" + Master, report.Findings);
        Assert.Contains("INVALID_PROJECT_XML:" + Domain, report.Findings);
        Assert.DoesNotContain(report.Findings, x => x.Contains("sentinel-secret", StringComparison.Ordinal));
    }

    [Fact]
    public void ConditionalReferencesAndBuildExtensionsCannotSilentlyPass()
    {
        using var f = new Fixture();
        f.Project(Application, """<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj" Condition="'$(SomeFlag)' == 'true'"/>""");
        f.Write("src/Directory.Build.targets", "<Project/>");
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.False(report.LiteralGraphCompliant);
        Assert.Contains("UNEVALUATED_PROJECT_CONSTRUCT:" + Application, report.Findings);
        Assert.Contains("UNEVALUATED_BUILD_EXTENSION:src/Directory.Build.targets", report.Findings);
    }

    [Fact]
    public void LocalChecklistSmokeMayDependOnlyOnInfrastructure()
    {
        using var f = new Fixture();
        f.Project(LocalSmoke, """<ProjectReference Include="../../src/RAC.Infrastructure/RAC.Infrastructure.csproj"/>""");
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.True(report.LiteralGraphCompliant, string.Join("\n", report.Findings));
        Assert.Contains(report.Edges, e => e.Source == LocalSmoke && e.Target == Infrastructure);
        f.Project(LocalSmoke, """<ProjectReference Include="../../src/RAC.Api/RAC.Api.csproj"/>""");
        report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.False(report.LiteralGraphCompliant);
        Assert.Contains("FORBIDDEN_REFERENCE:" + LocalSmoke + "->" + Api, report.Findings);
    }

    [Fact]
    public void FullRecoverySchemaMayDependOnlyOnInfrastructure()
    {
        using var f = new Fixture();
        f.Project(FullRecovery, """<ProjectReference Include="../../src/RAC.Infrastructure/RAC.Infrastructure.csproj"/>""");
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.True(report.LiteralGraphCompliant, string.Join("\n", report.Findings));
        Assert.Contains(report.Edges, e => e.Source == FullRecovery && e.Target == Infrastructure);
        Assert.False(report.EvaluatedBuildGraphVerified);
        Assert.False(report.DeploymentAuthorized);
        var sourceDirectory = Path.GetDirectoryName(Path.Combine(f.Root, FullRecovery))!;
        foreach (var target in Known.Where(x => x != Infrastructure))
        {
            var relative = Path.GetRelativePath(sourceDirectory, Path.Combine(f.Root, target)).Replace((char)92, '/');
            f.Project(FullRecovery, $"""<ProjectReference Include="{relative}"/>""");
            report = MasterArchitectureGuard.Inspect(f.Root);
            Assert.False(report.LiteralGraphCompliant);
            Assert.Contains("FORBIDDEN_REFERENCE:" + FullRecovery + "->" + target, report.Findings);
            Assert.False(report.DeploymentAuthorized);
        }
    }

    [Fact]
    public void ThisCheckoutHasNoForbiddenLiteralProjectReferences()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && directory is not null && !File.Exists(Path.Combine(directory.FullName, "RAC.slnx")); i++)
            directory = directory.Parent;
        Assert.NotNull(directory);
        Assert.True(File.Exists(Path.Combine(directory.FullName, "RAC.slnx")));
        var report = MasterArchitectureGuard.Inspect(directory.FullName);
        Assert.True(report.LiteralGraphCompliant, string.Join("\n", report.Findings));
        Assert.Contains(report.Edges, e => e.Source == Infrastructure && e.Target == Application);
        Assert.Contains(report.Edges, e => e.Source == Api && e.Target == Infrastructure);
        Assert.Contains(report.Edges, e => e.Source == FullRecovery && e.Target == Infrastructure);
        const string telemetry = "tools/RAC.HostTelemetry/RAC.HostTelemetry.csproj";
        const string paperHarness = "tools/RAC.PaperRoutingHarness/RAC.PaperRoutingHarness.csproj";
        Assert.Equal(Infrastructure, Assert.Single(report.Edges, e => e.Source == telemetry).Target);
        Assert.Equal(Application, Assert.Single(report.Edges, e => e.Source == paperHarness).Target);
        Assert.DoesNotContain(report.Edges, e => e.Target == telemetry || e.Target == paperHarness);
        const string cohortDemo = "tools/RAC.UniversityCohortDemo/RAC.UniversityCohortDemo.csproj";
        Assert.Equal(Application, Assert.Single(report.Edges, e => e.Source == cohortDemo).Target);
        Assert.DoesNotContain(report.Edges, e => e.Target == cohortDemo);
        Assert.False(report.DeploymentAuthorized);
    }

    [Fact]
    public void CandidateBootstrapAndItsStandaloneTestsHaveOnlyExplicitReferenceDirections()
    {
        using var f = new Fixture();
        const string candidate = "tools/RAC.CandidateBootstrap/RAC.CandidateBootstrap.csproj";
        const string candidateTests = "tests/RAC.CandidateBootstrap.Tests/RAC.CandidateBootstrap.Tests.csproj";
        f.Project(candidate, """<ProjectReference Include="../../src/RAC.Infrastructure/RAC.Infrastructure.csproj"/><ProjectReference Include="../../src/RAC.Api/RAC.Api.csproj"/><FrameworkReference Include="Microsoft.AspNetCore.App"/>""");
        f.Project(candidateTests, """<ProjectReference Include="../../tools/RAC.CandidateBootstrap/RAC.CandidateBootstrap.csproj"/>""");
        var report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.True(report.LiteralGraphCompliant, string.Join("\n", report.Findings));
        Assert.Contains(report.Edges, e => e.Source == candidate && e.Target == Infrastructure);
        Assert.Contains(report.Edges, e => e.Source == candidate && e.Target == Api);
        Assert.Contains(report.Edges, e => e.Source == candidateTests && e.Target == candidate);
        f.Project(candidate, """<ProjectReference Include="../../src/RAC.Web/RAC.Web.csproj"/>""");
        f.Project(candidateTests, """<ProjectReference Include="../../src/RAC.Api/RAC.Api.csproj"/>""");
        f.Write("tools/UnknownStage34/UnknownStage34.csproj", "<Project/>");
        report = MasterArchitectureGuard.Inspect(f.Root);
        Assert.False(report.LiteralGraphCompliant);
        Assert.Contains("FORBIDDEN_REFERENCE:" + candidate + "->" + Web, report.Findings);
        Assert.Contains("FORBIDDEN_REFERENCE:" + candidateTests + "->" + Api, report.Findings);
        Assert.Contains("UNCLASSIFIED_PROJECT:tools/UnknownStage34/UnknownStage34.csproj", report.Findings);
    }

}
