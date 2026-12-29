namespace RAC.Application;

/// <summary>Pure calendar helper for selecting closed retrospective report periods.
/// Dates are supplied by the caller in its chosen calendar; there are no jobs,
/// notifications, time-zone guesses or execution side effects.</summary>
public static class RacExecutiveReportPeriods
{
    public enum Cadence { Daily, Weekly, Monthly, Quarterly, Annual }
    public sealed record Window(DateOnly StartInclusive,DateOnly EndExclusive);
    public sealed record Report(Cadence Frequency,DateOnly AsOfExclusive,IReadOnlyList<Window> Windows)
    {
        public bool ReportDelivered=>false;
        public bool RuntimeChanged=>false;
        public bool ScheduleCreated=>false;
    }

    public static Report Build(Cadence frequency,DateOnly asOfExclusive,int periods)
    {
        if(!Enum.IsDefined(frequency)||asOfExclusive==default||periods is <1 or >120)
            throw new ArgumentException("Invalid retrospective report calendar.");
        try
        {
            DateOnly end=frequency switch
            {
                Cadence.Daily=>asOfExclusive,
                Cadence.Weekly=>asOfExclusive.AddDays(-(((int)asOfExclusive.DayOfWeek+6)%7)),
                Cadence.Monthly=>new(asOfExclusive.Year,asOfExclusive.Month,1),
                Cadence.Quarterly=>new(asOfExclusive.Year,((asOfExclusive.Month-1)/3)*3+1,1),
                Cadence.Annual=>new(asOfExclusive.Year,1,1),
                _=>throw new ArgumentException("Invalid report cadence.")
            };
            var windows=new Window[periods];
            for(int i=periods-1;i>=0;i--)
            {
                DateOnly start=frequency switch
                {
                    Cadence.Daily=>end.AddDays(-1),
                    Cadence.Weekly=>end.AddDays(-7),
                    Cadence.Monthly=>end.AddMonths(-1),
                    Cadence.Quarterly=>end.AddMonths(-3),
                    Cadence.Annual=>end.AddYears(-1),
                    _=>throw new ArgumentException("Invalid report cadence.")
                };
                windows[i]=new(start,end);
                end=start;
            }
            return new(frequency,asOfExclusive,Array.AsReadOnly(windows));
        }
        catch(ArgumentOutOfRangeException ex)
        {
            throw new ArgumentException("Requested history exceeds supported calendar.",ex);
        }
    }
}
