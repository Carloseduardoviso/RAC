using System.Xml;
using System.Xml.Linq;

namespace RAC.MasterCli;

// The discovery scope is the RAC solution and source/test/tool project trees.
internal static class MasterProjectCoverage
{
    internal sealed record Result(string[] Paths, HashSet<string> SolutionPaths, bool Complete);
    private static readonly string[] Roots = ["src", "tests", "tools"];
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", ".git", ".vs", "node_modules" };
    private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    internal static Result Discover(string root, IEnumerable<string> expected)
    {
        var all = new Dictionary<string, string>(Comparer);
        var solution = new HashSet<string>(Comparer);
        var complete = true;
        void Add(string path)
        {
            if (all.TryGetValue(path, out var prior) && prior != path) complete = false;
            else all[path] = path;
        }
        foreach (var path in expected) Add(path);
        try
        {
            var file = Path.Combine(root, "RAC.slnx");
            if (!IsSafeFile(root, "RAC.slnx")) throw new InvalidDataException();
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var memory = new MemoryStream(ImprovementBoundedFile.Read(stream));
            using var xml = XmlReader.Create(memory, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var document = XDocument.Load(xml);
            if (document.Root?.Name != "Solution") throw new InvalidDataException();
            foreach (var item in document.Descendants("Project"))
            {
                var path = ((string?)item.Attribute("Path"))?.Replace('\\', '/');
                if (!ValidRelativeProject(path) || !solution.Add(path!))
                {
                    complete = false;
                    continue;
                }
                Add(path!);
            }
            if (solution.Count == 0) complete = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or XmlException)
        { complete = false; }

        try
        {
            var stack = new Stack<string>(Roots.Select(x => Path.Combine(root, x)));
            var visited = 0;
            while (stack.Count > 0)
            {
                var directory = stack.Pop();
                if (!Directory.Exists(directory)) { complete = false; continue; }
                if (++visited > 4096 || all.Count > 512) { complete = false; break; }
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                { complete = false; continue; }
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    var extension = Path.GetExtension(file);
                    if (!extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase))
                    {
                        if (extension.Equals(".fsproj", StringComparison.OrdinalIgnoreCase) ||
                            extension.Equals(".vbproj", StringComparison.OrdinalIgnoreCase))
                            complete = false;
                        continue;
                    }
                    var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                    if (!ValidRelativeProject(relative)) { complete = false; continue; }
                    Add(relative);
                    if (all.Count > 512) { complete = false; break; }
                }
                if (all.Count > 512) break;
                foreach (var child in Directory.EnumerateDirectories(directory))
                    if (!Excluded.Contains(Path.GetFileName(child))) stack.Push(child);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { complete = false; }

        return new(all.Values.OrderBy(x => x, Comparer).ThenBy(x => x, StringComparer.Ordinal).ToArray(), solution, complete);
    }

    internal static bool IsSafeFile(string root, string relative)
    {
        var current = root;
        foreach (var segment in relative.Split('/'))
        {
            current = Path.Combine(current, segment);
            if (!File.Exists(current) && !Directory.Exists(current)) return false;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
        }
        return File.Exists(current);
    }

    private static bool ValidRelativeProject(string? path)
    {
        if (path is null || path.Length > 260 || !path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) return false;
        var segments = path.Split('/');
        return segments.Length >= 2 && Roots.Contains(segments[0], StringComparer.Ordinal) &&
            segments.All(x => x.Length > 0 && x is not ("." or "..") && !Excluded.Contains(x) &&
                x.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'));
    }
}
