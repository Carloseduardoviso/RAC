using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RafaelPersistedCollectiveReviewTests
{
    [Fact]
    public void RequiresSingleMatchingCurrentCapitalReport()
    {
        var now = DateTimeOffset.UtcNow;
        var capital = new RafaelStoredCapital(new(80m,20m,100m,false),
            now.AddMinutes(-1),now.AddMinutes(-1),true,1,1,0m,100m);
        var task = Guid.NewGuid();
        var message = RafaelFinancialReport.Create(task,now,capital,new(30m,40m,15m),TimeSpan.FromHours(1),.01m);
        var evidence = new CarlosRafaelEvidence(task,message.Id,now,message.Content);
        Assert.True(RafaelPersistedCollectiveReview.Matches(capital,[evidence]));
        Assert.False(RafaelPersistedCollectiveReview.Matches(null,[evidence]));
        Assert.False(RafaelPersistedCollectiveReview.Matches(capital,[]));
        Assert.False(RafaelPersistedCollectiveReview.Matches(capital,[evidence,evidence]));
        Assert.False(RafaelPersistedCollectiveReview.Matches(capital with { UpdatedUtc=now },[evidence]));
        Assert.False(RafaelPersistedCollectiveReview.Matches(capital with { Snapshot=capital.Snapshot with { Cash=81m } },[evidence]));
        Assert.False(RafaelPersistedCollectiveReview.Matches(capital with { Snapshot=capital.Snapshot with { RiskLocked=true } },[evidence]));
        Assert.False(RafaelPersistedCollectiveReview.Matches(capital,[evidence with { Content="{}" }]));
    }
}
