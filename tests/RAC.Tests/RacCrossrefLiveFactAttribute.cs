namespace RAC.Tests;

public sealed class RacCrossrefLiveFactAttribute : FactAttribute
{
    public RacCrossrefLiveFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_CROSSREF_LIVE_CHECK")!="1")
            Skip="External Crossref verification requires RAC_CROSSREF_LIVE_CHECK=1.";
    }
}
