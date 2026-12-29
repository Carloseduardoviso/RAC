namespace RAC.Application;

/// <summary>
/// Descriptive, nonannualized metrics over paired fictional daily net returns.
/// Returns and the daily risk-free reference are fractions, not percentages.
/// No market access, strategy selection, financial recommendation or execution.
/// </summary>
public static class RacSyntheticReturnMetrics
{
    public sealed record Observation(DateOnly Date,decimal NetReturn,decimal BenchmarkReturn);
    public sealed record Report(int Periods,double NetReturn,double BenchmarkNetReturn,double MaxDrawdown,
        double? Sharpe,double? Sortino,double? JensenAlpha,double? Beta)
    {
        public bool TradingAuthorized => false;
        public bool RecommendationProvided => false;
        public bool RealBalancesVerified => false;
        public bool Annualized => false;
    }

    public static Report Calculate(string mode,decimal dailyRiskFree,IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);
        if(mode!="SYNTHETIC_ONLY"||observations.Count is <2 or >366||
           dailyRiskFree is <-.1m or >.1m)
            throw new ArgumentException("Invalid synthetic daily return scope.");
        if(observations.Any(x=>x is null||x.Date==default||
            x.NetReturn is <-1m or >1m||x.BenchmarkReturn is <-1m or >1m))
            throw new ArgumentException("Missing or out-of-range observation.");
        var rows=observations.OrderBy(x=>x.Date).ToArray();
        for(int i=1;i<rows.Length;i++)
            if(rows[i].Date.DayNumber-rows[i-1].Date.DayNumber!=1)
                throw new ArgumentException("Paired daily window contains gaps or duplicate dates.");

        decimal[] p=rows.Select(x=>x.NetReturn-dailyRiskFree).ToArray();
        decimal[] b=rows.Select(x=>x.BenchmarkReturn-dailyRiskFree).ToArray();
        decimal pMean=p.Average(),bMean=b.Average();
        decimal pSquares=0m,bSquares=0m,cross=0m,downside=0m;
        double wealth=1,benchmarkWealth=1,peak=1,drawdown=0;
        for(int i=0;i<rows.Length;i++)
        {
            decimal pc=p[i]-pMean,bc=b[i]-bMean;
            pSquares+=pc*pc;
            bSquares+=bc*bc;
            cross+=pc*bc;
            decimal under=Math.Min(0m,p[i]);
            downside+=under*under;
            wealth*=1+(double)rows[i].NetReturn;
            benchmarkWealth*=1+(double)rows[i].BenchmarkReturn;
            peak=Math.Max(peak,wealth);
            drawdown=Math.Max(drawdown,1-wealth/peak);
        }
        // Undefined denominators are represented as null, never an invented zero.
        double? sharpe=pSquares==0m?null:(double)pMean/Math.Sqrt((double)pSquares/(rows.Length-1));
        double? sortino=downside==0m?null:(double)pMean/Math.Sqrt((double)downside/rows.Length);
        double? beta=bSquares==0m?null:(double)cross/(double)bSquares;
        double? alpha=beta is double slope?(double)pMean-slope*(double)bMean:null;
        return new(rows.Length,wealth-1,benchmarkWealth-1,drawdown,sharpe,sortino,alpha,beta);
    }
}
