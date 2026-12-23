using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;
public sealed class ResearchEngineBoundaryTests
{
    private static readonly DateOnly Month=new(2026,5,1);
    private static readonly DateTimeOffset Now=new(2026,11,25,0,0,0,TimeSpan.Zero);
    private static readonly string Hash=new('A',64);
    private static ResearchExperimentPlan.Row Row=>ResearchExperimentPlan.Build(["ABCUSDT"])[0];
    private static ResearchExperimentReplay.Result Result=>new(2,1,5,3,2,1,false);

    private sealed class ForbiddenFactory:IDbContextFactory<RacDbContext>
    {
        public int Calls {get;private set;}
        public RacDbContext CreateDbContext()
        { Calls++;throw new InvalidOperationException("Database access not permitted in this test."); }
    }

    [Theory]
    [InlineData("REPLAY_V2")]
    [InlineData("SHADOW_TRACE_V1")]
    [InlineData("SYNTHETIC_COUNTERFACTUAL_V1")]
    public async Task Unsupported_engine_namespace_cannot_reach_persistence(string engine)
    {
        // The general identity function intentionally supports versioned
        // namespaces, but the current writer must admit only registered engines.
        Assert.Equal(64,ResearchExperimentExecutionIdentity.Create(Row,Hash,Month,engine).Length);
        var factory=new ForbiddenFactory();
        var store=new ResearchQuantitativeExecutionStore(factory);
        await Assert.ThrowsAsync<ArgumentException>(()=>store.SaveAsync(Row,Hash,Month,engine,Result,Now,default));
        Assert.Equal(0,factory.Calls);
    }

    [Fact]
    public async Task Registered_engine_passes_version_preflight_without_claiming_a_write()
    {
        var factory=new ForbiddenFactory();
        var store=new ResearchQuantitativeExecutionStore(factory);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.SaveAsync(Row,Hash,Month,ResearchEngineCatalog.Current.Id,Result,Now,default));
        Assert.Equal(1,factory.Calls);
    }

    private static ResearchQuantitativeExecutionRecord Record(string engine)=>new()
    {
        ConfigurationId=ResearchExperimentIdentity.Create(Row),
        ExecutionId=ResearchExperimentExecutionIdentity.Create(Row,Hash,Month,engine),
        SourceSha256=Hash,Symbol=Row.Symbol,Month=Month,EngineVersion=engine,
        ParametersJson=JsonSerializer.Serialize(Row.Parameters),ResultJson=JsonSerializer.Serialize(Result)
    };

    [Theory]
    [InlineData("REPLAY_V2")]
    [InlineData("SHADOW_TRACE_V1")]
    public void Correctly_rehashed_unsupported_engine_is_not_structurally_admitted(string engine)
    {
        var r=Record(engine);
        Assert.False(RacCollectiveQuantitativeIdentity.Verify(r));
        Assert.False(RacCollectiveQuantitativeResult.Verify(r));
        Assert.False(RacCollectiveQuantitativeReplay.Verify(r,[],default));
    }

    [Fact]
    public void Registered_engine_identity_and_result_remain_structurally_valid_not_replayed()
    {
        var r=Record(ResearchEngineCatalog.Current.Id);
        Assert.True(RacCollectiveQuantitativeIdentity.Verify(r));
        Assert.True(RacCollectiveQuantitativeResult.Verify(r));
        // A matching identity/structure alone is never proof of replay or source custody.
        Assert.False(RacCollectiveQuantitativeReplay.Verify(r,[],default));
    }
}
