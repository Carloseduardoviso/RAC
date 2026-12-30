using System.Xml;
using System.Xml.Linq;

namespace RAC.MasterCli;

/// <summary>
/// Advisory static inspection of literal project declarations in a trusted local RAC checkout.
/// Never evaluates MSBuild, executes imports, reads reference destinations or authorizes deployment.
/// </summary>
public static class MasterArchitectureGuard
{
    private const string Domain = "src/RAC.Domain/RAC.Domain.csproj";
    private const string Application = "src/RAC.Application/RAC.Application.csproj";
    private const string Infrastructure = "src/RAC.Infrastructure/RAC.Infrastructure.csproj";
    private const string Api = "src/RAC.Api/RAC.Api.csproj";
    private const string Web = "src/RAC.Web/RAC.Web.csproj";
    private const string History = "src/RAC.HistoryResearch/RAC.HistoryResearch.csproj";
    private const string Tests = "tests/RAC.Tests/RAC.Tests.csproj";
    private const string Master = "tools/RAC.MasterCli/RAC.MasterCli.csproj";

    private static readonly Dictionary<string, string[]> Policy = new(StringComparer.Ordinal)
    {
        [Domain] = [],
        [Application] = [Domain],
        [Infrastructure] = [Domain, Application],
        [Api] = [Domain, Application, Infrastructure],
        [Web] = [],
        [History] = [Domain, Application, Infrastructure],
        [Tests] = [Domain, Application, Infrastructure, Api, Web, History, Master],
        [Master] = [],
        ["tools/RAC.CandidateBootstrap/RAC.CandidateBootstrap.csproj"] = [Infrastructure, Api],
        ["tests/RAC.CandidateBootstrap.Tests/RAC.CandidateBootstrap.Tests.csproj"] = ["tools/RAC.CandidateBootstrap/RAC.CandidateBootstrap.csproj"],
        ["tools/RAC.LocalChecklistSmoke/RAC.LocalChecklistSmoke.csproj"] = [Infrastructure],
        // Standalone leaf tools: only their existing, literal direct dependencies.
        ["tools/RAC.HostTelemetry/RAC.HostTelemetry.csproj"] = [Infrastructure],
        ["tools/RAC.PaperRoutingHarness/RAC.PaperRoutingHarness.csproj"] = [Application],
        ["tools/RAC.UniversityCohortDemo/RAC.UniversityCohortDemo.csproj"] = [Application],
        ["tools/RAC.FullRecoverySchema/RAC.FullRecoverySchema.csproj"] = [Infrastructure],
        ["tools/RAC.RuntimeUpgradePlan/RAC.RuntimeUpgradePlan.csproj"] = [Infrastructure],
        ["tools/RAC.AdminSetup/RAC.AdminSetup.csproj"] = [Domain, Application, Infrastructure],
        ["tools/RAC.BinanceSetup/RAC.BinanceSetup.csproj"] = [Domain, Application, Infrastructure],
        ["tools/RAC.SqlTlsProbe/RAC.SqlTlsProbe.csproj"] = [Domain, Application, Infrastructure],
        ["tools/RAC.TestnetSetup/RAC.TestnetSetup.csproj"] = [Domain, Application, Infrastructure]
    };

    internal static string[] KnownProjects()=>Policy.Keys.OrderBy(x=>x,StringComparer.Ordinal).ToArray();

    public sealed record Edge(string Source, string Target);
    public sealed record Report(bool ProjectDiscoveryComplete, bool LiteralGraphCompliant,
        IReadOnlyList<Edge> Edges, IReadOnlyList<string> Findings)
    {
        public bool EvaluatedBuildGraphVerified => false;
        public bool DeploymentAuthorized => false;
    }

    public static Report Inspect(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var edges = new HashSet<Edge>();
        Report Result(bool complete) => new(complete, complete && findings.Count == 0,
            Array.AsReadOnly(edges.OrderBy(e => e.Source, StringComparer.Ordinal)
                .ThenBy(e => e.Target, StringComparer.Ordinal).ToArray()),
            Array.AsReadOnly(findings.ToArray()));
        root = Path.GetFullPath(root);
        if (!SafeRoot(root))
        {
            findings.Add("UNSAFE_LOCAL_ROOT");
            return Result(false);
        }
        var coverage = MasterProjectCoverage.Discover(root, Policy.Keys);
        if (!coverage.Complete) findings.Add("PROJECT_DISCOVERY_INCOMPLETE");
        var existing = new HashSet<string>(StringComparer.Ordinal);
        var extensionDirectories = new HashSet<string>(StringComparer.Ordinal) { "" };
        foreach (var project in coverage.Paths)
        {
            if (!Policy.ContainsKey(project))
            {
                findings.Add("UNCLASSIFIED_PROJECT:" + project);
                continue;
            }
            try
            {
                if (!MasterProjectCoverage.IsSafeFile(root, project))
                {
                    findings.Add("PROJECT_MISSING_OR_UNSAFE:" + project);
                    continue;
                }
                existing.Add(project);
                for (var dir = project[..project.LastIndexOf('/')]; dir.Length > 0;)
                {
                    extensionDirectories.Add(dir);
                    var separator = dir.LastIndexOf('/');
                    dir = separator < 0 ? "" : dir[..separator];
                }
                using var file = File.Open(Path.Combine(root, project), FileMode.Open, FileAccess.Read, FileShare.Read);
                using var bytes = new MemoryStream(ImprovementBoundedFile.Read(file));
                using var reader = XmlReader.Create(bytes, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    MaxCharactersInDocument = ImprovementBoundedFile.MaximumBytes
                });
                var document = XDocument.Load(reader);
                if (document.Root?.Name != "Project") throw new InvalidDataException();
                if (document.Descendants().Any(e => e.Name.LocalName is "Import" or "ImportGroup" or
                    "UsingTask" or "Target" or "Choose" or "ItemDefinitionGroup"))
                    findings.Add("UNEVALUATED_PROJECT_CONSTRUCT:" + project);
                foreach (var reference in document.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
                {
                    if (reference.Name != "ProjectReference" || reference.Parent?.Name != "ItemGroup" ||
                        reference.Parent?.Parent != document.Root || reference.AncestorsAndSelf().Any(e => e.Attribute("Condition") is not null))
                    {
                        findings.Add("UNEVALUATED_PROJECT_CONSTRUCT:" + project);
                        continue;
                    }
                    if (reference.HasElements || reference.Attributes().Any(a => a.Name != "Include" &&
                            !(a.Name == "ReferenceOutputAssembly" && a.Value is "true" or "false")) ||
                        !TryResolve(project, (string?)reference.Attribute("Include"), out var target))
                    {
                        findings.Add("UNSUPPORTED_REFERENCE:" + project);
                        continue;
                    }
                    if (!Policy.ContainsKey(target))
                    {
                        findings.Add("UNKNOWN_REFERENCE:" + project);
                        continue;
                    }
                    edges.Add(new(project, target));
                    if (!Policy[project].Contains(target, StringComparer.Ordinal))
                        findings.Add("FORBIDDEN_REFERENCE:" + project + "->" + target);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or XmlException)
            { findings.Add("INVALID_PROJECT_XML:" + project); }
        }
        foreach (var edge in edges.Where(e => !existing.Contains(e.Target)))
            findings.Add("TARGET_PROJECT_MISSING_OR_UNSAFE:" + edge.Source + "->" + edge.Target);
        foreach (var dir in extensionDirectories)
            foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
            {
                var relative = dir.Length == 0 ? name : dir + "/" + name;
                try
                {
                    // Parent directory was already checked; detect presence only, never open an extension.
                    _ = File.GetAttributes(Path.Combine(root, relative));
                    findings.Add("UNEVALUATED_BUILD_EXTENSION:" + relative);
                }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                { findings.Add("BUILD_EXTENSION_CHECK_UNAVAILABLE:" + relative); }
            }
        return Result(coverage.Complete && existing.Count == Policy.Count);
    }

    private static bool TryResolve(string project, string? include, out string target)
    {
        target = "";
        if (string.IsNullOrEmpty(include) || include.Length > 260 || include != include.Trim()) return false;
        var segments = include.Replace('\\', '/').Split('/');
        var stack = project.Split('/').SkipLast(1).ToList();
        var entered = false;
        foreach (var segment in segments)
        {
            if (segment == ".." && !entered)
            {
                if (stack.Count == 0) return false;
                stack.RemoveAt(stack.Count - 1);
                continue;
            }
            entered = true;
            if (segment.Length == 0 || segment is "." or ".." ||
                segment.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
                return false;
            stack.Add(segment);
        }
        if (!entered || stack.Count < 2 || stack[0] is not ("src" or "tests" or "tools") ||
            !stack[^1].EndsWith(".csproj", StringComparison.Ordinal)) return false;
        target = string.Join('/', stack);
        return true;
    }

    internal static bool SafeRoot(string root)
    {
        if (root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try
        {
            var parents = new Stack<DirectoryInfo>();
            for (DirectoryInfo? dir = new(root); dir is not null; dir = dir.Parent) parents.Push(dir);
            foreach (var dir in parents)
            {
                var attributes = File.GetAttributes(dir.FullName);
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
                    (attributes & FileAttributes.Directory) == 0) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
