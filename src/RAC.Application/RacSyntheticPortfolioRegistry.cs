using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Standalone catalogue of fictional logical portfolios for offline exercises.
/// A caller may persist the version history to a new local stream; no runtime,
/// real owner, broker, balance, permissions or trading operation is represented.
/// Single-writer only. The format validates lifecycle consistency, not authenticity.
/// </summary>
public sealed class RacSyntheticPortfolioRegistry
{
    private const int MaxEvents = 1000;
    private const int MaxBytes = 1024 * 1024;
    private readonly List<Revision> _history = [];
    private readonly Dictionary<string, Revision> _current = new(StringComparer.Ordinal);

    public sealed record Revision(string Id, int Version, string Name, DateTimeOffset RecordedUtc,
        string Kind, bool Archived)
    {
        public bool TradingAuthorized => false;
    }

    public void Create(string id, string name, DateTimeOffset at) =>
        Apply(new(id, 1, name, at.ToUniversalTime(), "CREATE", false));

    public void Edit(string id, int expectedVersion, string name, DateTimeOffset at)
    {
        var current = Current(id, expectedVersion);
        Apply(new(id, current.Version + 1, name, at.ToUniversalTime(), "EDIT", false));
    }

    public void Archive(string id, int expectedVersion, DateTimeOffset at)
    {
        var current = Current(id, expectedVersion);
        Apply(new(id, current.Version + 1, current.Name, at.ToUniversalTime(), "ARCHIVE", true));
    }

    public IReadOnlyList<Revision> List(bool includeArchived = false) =>
        _current.Values.Where(x => includeArchived || !x.Archived)
            .OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();

    public IReadOnlyList<Revision> History(string id)
    {
        ValidateId(id);
        return _history.Where(x => x.Id == id).ToArray();
    }

    public void Save(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite || !destination.CanSeek || destination.Position != 0 || destination.Length != 0)
            throw new ArgumentException("Use a new, empty, seekable stream.", nameof(destination));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(_history);
        if (bytes.Length > MaxBytes)
            throw new InvalidOperationException("Fixture exceeds the declared limit.");
        destination.Write(bytes);
    }

    public static RacSyntheticPortfolioRegistry Load(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead || !source.CanSeek || source.Position != 0 || source.Length > MaxBytes)
            throw new InvalidDataException("Invalid or oversized fixture.");
        var registry = new RacSyntheticPortfolioRegistry();
        try
        {
            var rows = JsonSerializer.Deserialize<Revision[]>(source);
            if (rows is null || rows.Length > MaxEvents)
                throw new InvalidDataException("Invalid fixture row count.");
            foreach (var row in rows)
            {
                if (row is null)
                    throw new InvalidDataException("Null revision.");
                registry.Apply(row);
            }
            return registry;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Inconsistent fictional portfolio history.", e);
        }
    }

    private Revision Current(string id, int expectedVersion)
    {
        ValidateId(id);
        if (!_current.TryGetValue(id, out var current) || current.Archived || current.Version != expectedVersion)
            throw new InvalidOperationException("Missing, archived or stale portfolio.");
        return current;
    }

    private void Apply(Revision revision)
    {
        ValidateId(revision.Id);
        if (string.IsNullOrWhiteSpace(revision.Name) || revision.Name.Length > 80 ||
            revision.Name != revision.Name.Trim() || revision.Name.Any(char.IsControl) ||
            revision.RecordedUtc == default || revision.RecordedUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("Invalid name or timestamp.");
        if (_history.Count >= MaxEvents)
            throw new InvalidOperationException("Fixture event limit reached.");

        if (!_current.TryGetValue(revision.Id, out var previous))
        {
            if (revision.Version != 1 || revision.Kind != "CREATE" || revision.Archived)
                throw new InvalidOperationException("Invalid initial revision.");
        }
        else if (previous.Archived || revision.Version != previous.Version + 1 ||
            revision.RecordedUtc <= previous.RecordedUtc ||
            !((revision.Kind == "EDIT" && !revision.Archived) ||
              (revision.Kind == "ARCHIVE" && revision.Archived && revision.Name == previous.Name)))
        {
            throw new InvalidOperationException("Invalid revision sequence.");
        }

        _history.Add(revision);
        _current[revision.Id] = revision;
    }

    private static void ValidateId(string id)
    {
        if (id is null || !id.StartsWith("SYNTH_", StringComparison.Ordinal) ||
            id.Length is < 7 or > 38 || id[6..].Any(c => !(c is >= 'A' and <= 'Z' or >= '0' and <= '9')))
            throw new ArgumentException("Only fictional example IDs are accepted.", nameof(id));
    }
}
