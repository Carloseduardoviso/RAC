using System.Text.Json.Nodes;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAnaCapitalEvidenceIntegrityTests
{
    [Theory]
    [InlineData("positions")]
    [InlineData("fills")]
    [InlineData("realized")]
    [InlineData("cycle")]
    public void Persisted_capital_match_must_cover_ledger_and_cycle_not_only_aggregate_equity(string field)
    {
        var now = DateTimeOffset.UtcNow;
        var capital = new RafaelStoredCapital(new(80m,20m,100m,false),
            now.AddMinutes(-1),now.AddMinutes(-1),true,1,2,0m,100m);
        var task = Guid.NewGuid();
        var message = RafaelFinancialReport.Create(task,now,capital,new(30m,40m,15m),TimeSpan.FromMinutes(15),.01m);
        var evidence = new CarlosRafaelEvidence(task,message.Id,now,message.Content);
        Assert.True(RafaelPersistedCollectiveReview.Matches(capital,[evidence]));
        var changed = field switch
        {
            "positions" => capital with { PositionCount = 2 },
            "fills" => capital with { FillCount = 3 },
            "realized" => capital with { RealizedNetProfit = 1m },
            "cycle" => capital with { LastCycleUtc = now },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        Assert.False(RafaelPersistedCollectiveReview.Matches(changed,[evidence]));
    }

    [Theory]
    [InlineData("PositionCount")]
    [InlineData("FillCount")]
    [InlineData("RealizedNetProfit")]
    [InlineData("LastCycleUtc")]
    public void Missing_or_malformed_ledger_fields_are_rejected(string field)
    {
        var now = DateTimeOffset.UtcNow;
        var capital = new RafaelStoredCapital(new(80m,20m,100m,false),
            now.AddMinutes(-1),now.AddMinutes(-1),true,1,2,0m,100m);
        var task = Guid.NewGuid();
        var message = RafaelFinancialReport.Create(task,now,capital,new(30m,40m,15m),TimeSpan.FromMinutes(15),.01m);
        var json = JsonNode.Parse(message.Content)!.AsObject();
        json[field] = "malformed";
        Assert.False(RafaelPersistedCollectiveReview.Matches(capital,[new(task,message.Id,now,json.ToJsonString())]));
        json.Remove(field);
        Assert.False(RafaelPersistedCollectiveReview.Matches(capital,[new(task,message.Id,now,json.ToJsonString())]));
    }
}
