using System.Net;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed partial class RacLocalOllamaGatewayTests
{
    private static async Task AssertGenerationFenced(RacLocalOllamaGateway gateway,FakeServer server)
    {
        // Every valid path shares the same singleton capacity state. Do not probe
        // or retry an indeterminate generation; existing result contract is retained.
        var ready=await gateway.ProbeApprovedModelAsync(Model);
        Assert.Equal("UNAVAILABLE",ready.Status);Assert.Null(ready.Model);Assert.False(ready.ModelReportedMatch);
        var results=await Task.WhenAll(gateway.GenerateAsync(Model,"next fixture"),
            gateway.GenerateChecklistSchemaAsync(Model,"next checklist fixture",CancellationToken.None),
            gateway.GenerateAsync(Model,"concurrent fixture"));
        foreach(var result in results)
        {
            Assert.Equal("UNAVAILABLE",result.Status);
            Assert.Null(result.Text);Assert.Null(result.ModelDigest);
            Assert.Null(result.PromptTokens);Assert.Null(result.OutputTokens);
            Assert.Equal(0,result.ExternalTokens);Assert.False(result.ExecutionAuthorized);Assert.False(result.TradingAuthorized);
        }
        Assert.Equal(2,server.Requests.Count);
        Assert.False(server.HasPendingConnection);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ambiguous_post_timeout_or_cancellation_closes_future_socket_capacity(bool cancel)
    {
        using var capture=new GatewayMetricCapture();
        await using var server=new FakeServer(Tags,"stall");
        using var gateway=Gateway(server.Endpoint,TimeSpan.FromSeconds(cancel?5:1));
        using var cancellation=new CancellationTokenSource();
        var first=gateway.GenerateAsync(Model,"fixture",cancellation.Token);
        await server.GenerationAccepted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("BUSY",(await gateway.GenerateAsync(Model,"while active")).Status);
        if(cancel)cancellation.Cancel();
        var result=await first;
        Assert.Equal(cancel?"CANCELLED":"TIMEOUT",result.Status);Assert.Null(result.Text);
        await AssertGenerationFenced(gateway,server);
        var metrics=capture.Read();
        Assert.Equal(5,metrics.Count(x=>x.Name=="rac.local_gateway.attempts"));
        Assert.Equal(3,metrics.Count(x=>x.Name=="rac.local_gateway.attempts"&&x.Outcome=="unavailable"));
        Assert.DoesNotContain(metrics,x=>x.Name is "rac.local_gateway.input_tokens" or "rac.local_gateway.output_tokens");
        AssertSafeTags(metrics);
    }

    [Theory]
    [InlineData("{invalid-json")]
    [InlineData("{\"model\":\"qwen2.5:3b\",\"response\":\"bad\",\"done\":false,\"prompt_eval_count\":3,\"eval_count\":1}")]
    [InlineData("{\"model\":\"other:1\",\"response\":\"bad\",\"done\":true,\"prompt_eval_count\":3,\"eval_count\":1}")]
    [InlineData("{\"model\":\"qwen2.5:3b\",\"response\":\"bad\",\"done\":true,\"done\":false,\"prompt_eval_count\":3,\"eval_count\":1}")]
    [InlineData("{\"model\":\"qwen2.5:3b\",\"response\":\"bad\",\"done\":true,\"remote_model\":\"cloud\",\"prompt_eval_count\":3,\"eval_count\":1}")]
    public async Task Malformed_or_nonterminal_generation_is_indeterminate_and_cannot_be_retried(string reply)
    {
        await using var server=new FakeServer(Tags,reply,Tags,Answer);
        using var gateway=Gateway(server.Endpoint);
        var first=await gateway.GenerateAsync(Model,"fixture");
        Assert.Equal("INVALID_RESPONSE",first.Status);Assert.Null(first.Text);
        await AssertGenerationFenced(gateway,server);
    }

    [Fact]
    public async Task Redirect_or_oversize_after_post_is_indeterminate_no_redirect_or_second_request()
    {
        await using var destination=new FakeServer();
        await using(var server=new FakeServer(Tags,"redirect:"+destination.Endpoint,Tags,Answer))
        using(var gateway=Gateway(server.Endpoint))
        {
            var first=await gateway.GenerateAsync(Model,"fixture");
            Assert.Equal("UNAVAILABLE",first.Status);Assert.Null(first.Text);
            Assert.False(destination.HasPendingConnection);Assert.Empty(destination.Requests);
            await AssertGenerationFenced(gateway,server);
        }
        await using(var server=new FakeServer(Tags,new string('x',33000),Tags,Answer))
        using(var gateway=Gateway(server.Endpoint))
        {
            Assert.Equal("INVALID_RESPONSE",(await gateway.GenerateAsync(Model,"fixture")).Status);
            await AssertGenerationFenced(gateway,server);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Truncated_http_body_only_latches_if_generation_was_dispatched(bool post)
    {
        // Fake transport advertises more bytes than it sends. The client must
        // treat even a full-looking JSON prefix as incomplete.
        await using var server=post?new FakeServer(Tags,"truncated:"+Answer,Tags,Answer):
            new FakeServer("truncated:"+Tags,Tags,Answer);
        using var gateway=Gateway(server.Endpoint);
        var first=await gateway.GenerateAsync(Model,"fixture");
        Assert.Equal("UNAVAILABLE",first.Status);Assert.Null(first.Text);
        if(post)await AssertGenerationFenced(gateway,server);
        else
        {
            Assert.Equal("SUCCESS",(await gateway.GenerateAsync(Model,"next fixture")).Status);
            await server.Completion;Assert.Equal(3,server.Requests.Count);
        }
    }

    [Fact]
    public async Task Proven_pre_post_failure_does_not_poison_next_generation()
    {
        await using var server=new FakeServer("{\"models\":[]}",Tags,Answer);
        using var gateway=Gateway(server.Endpoint);
        Assert.Equal("MODEL_UNVERIFIED",(await gateway.GenerateAsync(Model,"fixture")).Status);
        Assert.Equal("SUCCESS",(await gateway.GenerateAsync(Model,"next fixture")).Status);
        await server.Completion;
        Assert.Equal(3,server.Requests.Count);
        Assert.StartsWith("GET /api/tags ",server.Requests[0]);
        Assert.StartsWith("POST /api/generate ",server.Requests[2]);
    }

    [Fact]
    public async Task Structurally_terminal_matching_reply_with_bad_token_policy_rejects_but_does_not_latch()
    {
        // done:true on one full, matching, non-remote, unique object is definitive only
        // in the existing provider-reported protocol, not proof of independent host quiescence.
        const string overBudget="{\"model\":\"qwen2.5:3b\",\"response\":\"unsafe\",\"done\":true,\"prompt_eval_count\":3,\"eval_count\":65}";
        await using var server=new FakeServer(Tags,overBudget,Tags,Answer,Tags,Answer);
        using var gateway=Gateway(server.Endpoint);
        var rejected=await gateway.GenerateAsync(Model,"fixture");
        Assert.Equal("INVALID_RESPONSE",rejected.Status);Assert.Null(rejected.Text);Assert.Null(rejected.OutputTokens);
        Assert.Equal("SUCCESS",(await gateway.GenerateAsync(Model,"next fixture")).Status);
        Assert.Equal("SUCCESS",(await gateway.GenerateChecklistSchemaAsync(Model,"next checklist fixture",CancellationToken.None)).Status);
        await server.Completion;Assert.Equal(6,server.Requests.Count);
    }
}
