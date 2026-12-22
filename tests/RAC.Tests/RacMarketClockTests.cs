using RAC.Application;

namespace RAC.Tests;

public sealed class RacMarketClockTests
{
    private static readonly DateOnly Fri = new(2026, 3, 6);
    private static readonly DateOnly Mon = new(2026, 3, 9);
    private static readonly string Digest = new('a', 64);
    private static DateTimeOffset U(int d, int h, int m = 0) =>
        new(2026, 3, d, h, m, 0, TimeSpan.Zero);
    private static RacMarketSessionWindow W(int day, int startHour, int endHour, int startMinute = 0) =>
        new(U(day, startHour, startMinute), U(day, endHour));

    private static RacMarketSessionDay[] Days() =>
    [
        new(Fri, RacMarketDayKind.Normal, [W(6, 14, 21, 30)], []),
        new(Fri.AddDays(1), RacMarketDayKind.Closed, [], []),
        new(Fri.AddDays(2), RacMarketDayKind.Closed, [], []),
        new(Mon, RacMarketDayKind.Special, [W(9, 13, 17, 30)], [W(9, 15, 16)])
    ];

    private static RacMarketClock Create(IEnumerable<RacMarketSessionDay>? days = null,
        string zone = "America/New_York", string digest = "") =>
        RacMarketClock.Create("SYNTHETIC", "calendar-v1", zone, "synthetic-source", digest == "" ? Digest : digest,
            Fri, Mon, days ?? Days());

    [Fact]
    public void ExplicitWindowsAndDstChangeAreDiagnosticOnly()
    {
        var clock = Create();
        Assert.Equal(RacMarketClockState.Closed, clock.At(U(6, 14, 29)).State);
        Assert.Equal(RacMarketClockState.ScheduledSession, clock.At(U(6, 14, 30)).State);
        Assert.Equal(RacMarketClockState.Closed, clock.At(U(6, 21)).State);
        Assert.Equal(RacMarketClockState.ScheduledSession, clock.At(U(9, 13, 30)).State);
        var observation = clock.At(U(9, 13, 30));
        Assert.Equal(Mon, observation.LocalDate);
        Assert.Equal(RacMarketDayKind.Special, observation.DayKind);
        Assert.Equal("calendar-v1", observation.Version);
        Assert.Equal(Digest, observation.SourceSha256);
        Assert.False(observation.AuthorizesTrading);
        Assert.Equal(clock.At(U(9, 13, 30)), clock.At(U(9, 13, 30).ToOffset(TimeSpan.FromHours(-4))));
    }

    [Fact]
    public void HolidaysInterruptionsAndCoverageBoundariesAreFailClosed()
    {
        var clock = Create();
        Assert.Equal(RacMarketClockState.Closed, clock.At(U(7, 18)).State);
        Assert.Equal(RacMarketClockState.Interrupted, clock.At(U(9, 15)).State);
        Assert.Equal(RacMarketClockState.Interrupted, clock.At(U(9, 15, 59)).State);
        Assert.Equal(RacMarketClockState.ScheduledSession, clock.At(U(9, 16)).State);
        Assert.Equal(RacMarketClockState.Closed, clock.At(U(9, 17)).State);
        Assert.Equal(RacMarketClockState.Unknown, clock.At(U(6, 4, 59)).State);
        Assert.Equal(RacMarketClockState.Closed, clock.At(U(6, 5)).State);
        Assert.Equal(RacMarketClockState.Unknown, clock.At(U(10, 4)).State);
    }

    [Fact]
    public void CompletenessSourceAndTimezoneAreRequired()
    {
        Assert.Throws<ArgumentException>(() => Create(Days().Skip(1)));
        Assert.Throws<ArgumentException>(() => Create(Days().Concat([Days()[0]])));
        Assert.Throws<ArgumentException>(() => Create(zone: "Imaginary/Zone"));
        Assert.Throws<ArgumentException>(() => Create(digest: "bogus"));
        Assert.Throws<ArgumentException>(() => Create(Days().Append(new(Mon.AddDays(1),
            RacMarketDayKind.Closed, [], []))));
    }

    [Fact]
    public void RejectsOverlapsConflictingClosuresAndWrongLocalDay()
    {
        var days = Days();
        days[0] = days[0] with { Sessions = [W(6, 14, 21), W(6, 20, 22)] };
        Assert.Throws<ArgumentException>(() => Create(days));
        days = Days();
        days[1] = days[1] with { Sessions = [W(7, 14, 21)] };
        Assert.Throws<ArgumentException>(() => Create(days));
        days = Days();
        days[0] = days[0] with { Sessions = [W(6, 1, 4)] };
        Assert.Throws<ArgumentException>(() => Create(days));
        days = Days();
        days[3] = days[3] with { Interruptions = [W(9, 12, 15)] };
        Assert.Throws<ArgumentException>(() => Create(days));
        days = Days();
        days[0] = days[0] with { Sessions = [] };
        Assert.Throws<ArgumentException>(() => Create(days));
    }

    [Fact]
    public void CallerMutationCannotChangeSealedSchedule()
    {
        var days = Days();
        var windows = new[] { W(6, 14, 21, 30) };
        days[0] = days[0] with { Sessions = windows };
        var clock = Create(days);
        windows[0] = W(6, 17, 20);
        days[0] = days[0] with { Sessions = [] };
        Assert.Equal(RacMarketClockState.ScheduledSession, clock.At(U(6, 14, 30)).State);
    }

    [Fact]
    public void FullDaySessionsSupportExplicitLocalMidnightBoundaries()
    {
        var day = new DateOnly(2026, 3, 8);
        var clock = RacMarketClock.Create("SYNTHETIC", "v2", "America/New_York",
            "synthetic-source", Digest, day, day,
            [new(day, RacMarketDayKind.Normal, [new(U(8, 5), U(9, 4))], [])]);
        Assert.Equal(RacMarketClockState.ScheduledSession, clock.At(U(8, 5)).State);
        Assert.Equal(RacMarketClockState.ScheduledSession, clock.At(U(9, 3, 59)).State);
        Assert.Equal(RacMarketClockState.Unknown, clock.At(U(9, 4)).State);
    }
}
