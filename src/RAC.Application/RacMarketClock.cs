namespace RAC.Application;

public enum RacMarketDayKind { Closed, Normal, Special }
public enum RacMarketClockState { Unknown, Closed, ScheduledSession, Interrupted }

public sealed record RacMarketSessionWindow(DateTimeOffset StartUtc, DateTimeOffset EndUtc);
public sealed record RacMarketSessionDay(DateOnly Date, RacMarketDayKind Kind,
    IReadOnlyList<RacMarketSessionWindow> Sessions, IReadOnlyList<RacMarketSessionWindow> Interruptions);

public sealed record RacMarketClockObservation(string MarketId, string Version, string ZoneId,
    string SourceId, string SourceSha256, DateOnly LocalDate, RacMarketDayKind? DayKind, RacMarketClockState State)
{
    // A schedule is not a health check, risk gate or permission.
    public bool AuthorizesTrading => false;
}

/// <summary>Immutable, diagnostic snapshot of explicitly supplied calendar days. No external I/O.</summary>
public sealed class RacMarketClock
{
    private const int MaxDays = 366;
    private const int MaxWindowsPerDay = 128;
    private readonly Dictionary<DateOnly, RacMarketSessionDay> _days;
    private readonly TimeZoneInfo _zone;
    public string MarketId { get; }
    public string Version { get; }
    public string SourceId { get; }
    public string SourceSha256 { get; }
    public DateOnly FirstDate { get; }
    public DateOnly LastDate { get; }

    private RacMarketClock(string marketId, string version, TimeZoneInfo zone, string sourceId,
        string sourceSha256, DateOnly firstDate, DateOnly lastDate, Dictionary<DateOnly, RacMarketSessionDay> days)
    {
        MarketId = marketId;
        Version = version;
        SourceId = sourceId;
        SourceSha256 = sourceSha256;
        FirstDate = firstDate;
        LastDate = lastDate;
        _zone = zone;
        _days = days;
    }

    public static RacMarketClock Create(string marketId, string version, string zoneId, string sourceId,
        string sourceSha256, DateOnly firstDate, DateOnly lastDate, IEnumerable<RacMarketSessionDay> days)
    {
        ValidateLabel(marketId, 64);
        ValidateLabel(version, 128);
        ValidateLabel(zoneId, 128);
        ValidateLabel(sourceId, 256);
        if (sourceSha256 is null || sourceSha256.Length != 64 ||
            sourceSha256.Any(ch => ch is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
            throw new ArgumentException("Expected canonical SHA-256 source digest.");
        var count = lastDate.DayNumber - firstDate.DayNumber + 1;
        if (count is < 1 or > MaxDays || firstDate.Year < 2 || lastDate.Year > 9998)
            throw new ArgumentException("Invalid calendar coverage.");
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            throw new ArgumentException("Unknown calendar timezone.");
        }
        catch (InvalidTimeZoneException)
        {
            throw new ArgumentException("Invalid calendar timezone.");
        }

        ArgumentNullException.ThrowIfNull(days);
        var snapshot = new Dictionary<DateOnly, RacMarketSessionDay>();
        foreach (var day in days)
        {
            if (day is null || day.Date < firstDate || day.Date > lastDate ||
                snapshot.ContainsKey(day.Date) || !Enum.IsDefined(day.Kind))
                throw new ArgumentException("Invalid or duplicate calendar date.");
            var sessions = CopyWindows(day.Sessions, day.Date, zone);
            var interruptions = CopyWindows(day.Interruptions, day.Date, zone);
            if (day.Kind == RacMarketDayKind.Closed
                ? sessions.Count != 0 || interruptions.Count != 0
                : sessions.Count == 0)
                throw new ArgumentException("Day kind contradicts session schedule.");
            if (interruptions.Any(i => !sessions.Any(s => i.StartUtc >= s.StartUtc && i.EndUtc <= s.EndUtc)))
                throw new ArgumentException("Interruption must be within a scheduled session.");
            snapshot.Add(day.Date, new(day.Date, day.Kind, sessions, interruptions));
        }
        if (snapshot.Count != count)
            throw new ArgumentException("Every date in coverage must be declared.");
        return new(marketId, version, zone, sourceId, sourceSha256, firstDate, lastDate, snapshot);
    }

    public RacMarketClockObservation At(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        var date = LocalDate(utc, _zone);
        if (!_days.TryGetValue(date, out var day))
            return Observation(date, null, RacMarketClockState.Unknown);
        var state = day.Interruptions.Any(w => Contains(w, utc))
            ? RacMarketClockState.Interrupted
            : day.Sessions.Any(w => Contains(w, utc))
                ? RacMarketClockState.ScheduledSession : RacMarketClockState.Closed;
        return Observation(date, day.Kind, state);
    }

    private RacMarketClockObservation Observation(DateOnly date, RacMarketDayKind? kind, RacMarketClockState state) =>
        new(MarketId, Version, _zone.Id, SourceId, SourceSha256, date, kind, state);

    private static bool Contains(RacMarketSessionWindow window, DateTimeOffset instant) =>
        window.StartUtc <= instant && instant < window.EndUtc;

    private static DateOnly LocalDate(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    private static IReadOnlyList<RacMarketSessionWindow> CopyWindows(
        IReadOnlyList<RacMarketSessionWindow> input, DateOnly date, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Count > MaxWindowsPerDay)
            throw new ArgumentException("Too many calendar windows.");
        var windows = input.Take(MaxWindowsPerDay + 1).ToArray();
        if (windows.Length > MaxWindowsPerDay ||
            windows.Any(w => w is null || w.StartUtc.Offset != TimeSpan.Zero ||
                w.EndUtc.Offset != TimeSpan.Zero || w.StartUtc >= w.EndUtc ||
                w.EndUtc - w.StartUtc > TimeSpan.FromHours(48) ||
                LocalDate(w.StartUtc, zone) != date || LocalDate(w.EndUtc.AddTicks(-1), zone) != date))
            throw new ArgumentException("Windows must be non-empty UTC intervals within the declared local date.");
        Array.Sort(windows, (a, b) => a.StartUtc.CompareTo(b.StartUtc));
        for (var i = 1; i < windows.Length; i++)
            if (windows[i].StartUtc < windows[i - 1].EndUtc)
                throw new ArgumentException("Overlapping calendar windows.");
        return Array.AsReadOnly(windows);
    }

    private static void ValidateLabel(string value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > limit ||
            value != value.Trim() || value.Any(char.IsControl))
            throw new ArgumentException("Invalid calendar metadata.");
    }
}
