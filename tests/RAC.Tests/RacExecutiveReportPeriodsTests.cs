using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
namespace RAC.Tests;

public sealed class RacExecutiveReportPeriodsTests
{
    [Fact]
    public void Daily_windows_include_leap_day_and_exclude_current_day()
    {
        var r=Build(Cadence.Daily,new(2028,3,1),2);
        Assert.Equal(new Window(new(2028,2,28),new(2028,2,29)),r.Windows[0]);
        Assert.Equal(new Window(new(2028,2,29),new(2028,3,1)),r.Windows[1]);
        Assert.False(r.ReportDelivered);Assert.False(r.RuntimeChanged);
    }

    [Fact]
    public void Weekly_windows_start_monday_and_exclude_incomplete_week()
    {
        var r=Build(Cadence.Weekly,new(2027,1,6),2);
        Assert.Equal(new Window(new(2026,12,21),new(2026,12,28)),r.Windows[0]);
        Assert.Equal(new Window(new(2026,12,28),new(2027,1,4)),r.Windows[1]);
        Assert.Equal(r.Windows.ToArray(),Build(Cadence.Weekly,new(2027,1,4),2).Windows.ToArray());
    }

    [Fact]
    public void Monthly_windows_use_calendar_boundaries_including_leap_february()
    {
        var r=Build(Cadence.Monthly,new(2028,3,20),2);
        Assert.Equal(new Window(new(2028,1,1),new(2028,2,1)),r.Windows[0]);
        Assert.Equal(new Window(new(2028,2,1),new(2028,3,1)),r.Windows[1]);
    }

    [Fact]
    public void Quarterly_windows_cross_year_without_partial_quarter()
    {
        var r=Build(Cadence.Quarterly,new(2027,5,10),2);
        Assert.Equal(new Window(new(2026,10,1),new(2027,1,1)),r.Windows[0]);
        Assert.Equal(new Window(new(2027,1,1),new(2027,4,1)),r.Windows[1]);
    }

    [Fact]
    public void Annual_windows_exclude_current_year_even_at_january_boundary()
    {
        var r=Build(Cadence.Annual,new(2027,1,1),2);
        Assert.Equal(new Window(new(2025,1,1),new(2026,1,1)),r.Windows[0]);
        Assert.Equal(new Window(new(2026,1,1),new(2027,1,1)),r.Windows[1]);
    }

    [Fact]
    public void Rejects_invalid_cadence_count_and_calendar_underflow()
    {
        var date=new DateOnly(2027,1,1);
        Assert.Throws<ArgumentException>(()=>Build((Cadence)999,date,1));
        Assert.Throws<ArgumentException>(()=>Build(Cadence.Daily,date,0));
        Assert.Throws<ArgumentException>(()=>Build(Cadence.Daily,date,121));
        Assert.Throws<ArgumentException>(()=>Build(Cadence.Annual,new(1,1,1),1));
    }
}
