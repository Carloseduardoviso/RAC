using System.Net;
using System.Net.Sockets;
using System.Text;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLocalOllamaGatewayTests
{
    private const string Model = "qwen2.5:3b";
    private static readonly string Digest = new('a', 64);
    private static string Tags => "{\"models\":[{\"name\":\"" + Model + "\",\"digest\":\"" + Digest + "\"}]}";
    private const string Answer = "{\"model\":\"qwen2.5:3b\",\"response\":\"synthetic\",\"done\":true,\"prompt_eval_count\":3,\"eval_count\":1}";

    [Theory]
    [InlineData("https://example.invalid")]
    [InlineData("http://localhost:11434")]
    [InlineData("http://127.0.0.1.example.invalid")]
    [InlineData("http://127.0.0.1:1234/api")]
    [InlineData("http://test@127.0.0.1:1234")]
    [InlineData("http://127.0.0.1:1234/?x=y")]
    [InlineData("http://127.0.0.1:1234/#secret")]
    [InlineData("http://127.1:1234")]
    public void RejectsNonCanonicalEndpoint(string endpoint) =>
        Assert.Throws<ArgumentException>(() => Gateway(endpoint));

    [Fact]
    public void CloudModelCannotBeAllowlisted() =>
        Assert.Throws<ArgumentException>(() => new RacLocalOllamaGateway("http://127.0.0.1:1234",
            new Dictionary<string, string> { ["qwen:cloud"] = Digest }, TimeSpan.FromSeconds(1), 512, 64));

    [Fact]
    public async Task PreCancelledRequestDoesNotReachServer()
    {
        await using var server = new FakeServer();
        using var gateway = Gateway(server.Endpoint);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal("CANCELLED", (await gateway.GenerateAsync(Model, "fixture", cancelled.Token)).Status);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task PinnedModelHasBoundedLocalOnlyProvenance()
    {
        await using var server = new FakeServer(Tags, Answer);
        using var gateway = Gateway(server.Endpoint);
        var result = await gateway.GenerateAsync(Model, "synthetic fixture");
        Assert.Equal("SUCCESS", result.Status);
        Assert.Equal("synthetic", result.Text);
        Assert.Equal(Model, result.Model);
        Assert.Equal(Digest, result.ModelDigest);
        Assert.Equal(0, result.ExternalTokens);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
        await server.Completion;
        Assert.Equal(2, server.Requests.Count);
        Assert.StartsWith("GET /api/tags ", server.Requests[0]);
        Assert.StartsWith("POST /api/generate ", server.Requests[1]);
        // The generic public gateway path keeps its original exact wire shape.
        var generic = server.Requests[1];
        using var payload = System.Text.Json.JsonDocument.Parse(generic[generic.IndexOf('{')..]);
        Assert.Equal(new[]{"model","options","prompt","stream"},
            payload.RootElement.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.False(payload.RootElement.TryGetProperty("format",out _));
        Assert.Contains("\"stream\":false", server.Requests[1]);
        Assert.Contains("\"num_predict\":64", server.Requests[1]);
        Assert.Contains("\"num_ctx\":512", server.Requests[1]);
        Assert.DoesNotContain("Authorization:", server.Requests[1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnapprovedModelAndOversizePromptNeverReachServer()
    {
        await using var server = new FakeServer();
        using var gateway = Gateway(server.Endpoint);
        Assert.Equal("MODEL_DENIED", (await gateway.GenerateAsync("other:1", "test")).Status);
        Assert.Equal("PROMPT_DENIED", (await gateway.GenerateAsync(Model, new string('x', 4097))).Status);
        Assert.Equal("PROMPT_DENIED", (await gateway.GenerateAsync(Model, " ")).Status);
        Assert.Empty(server.Requests);
    }

    [Theory]
    [InlineData("{\"models\":[]}")]
    [InlineData("{\"models\":[{\"name\":\"qwen2.5:3b\",\"digest\":\"wrong\"}]}")]
    [InlineData("{\"models\":[{\"name\":\"qwen2.5:3b\",\"digest\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"remote_host\":\"example.invalid\"}]}")]
    public async Task UnverifiedOrRemoteModelNeverGenerates(string tags)
    {
        await using var server = new FakeServer(tags);
        using var gateway = Gateway(server.Endpoint);
        var result = await gateway.GenerateAsync(Model, "fixture");
        Assert.Equal("MODEL_UNVERIFIED", result.Status);
        Assert.Null(result.Text);
        await server.Completion;
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task RedirectIsNotFollowed()
    {
        await using var destination = new FakeServer();
        await using var server = new FakeServer("redirect:" + destination.Endpoint);
        using var gateway = Gateway(server.Endpoint);
        var result = await gateway.GenerateAsync(Model, "fixture");
        Assert.Equal("UNAVAILABLE", result.Status);
        Assert.Null(result.Text);
        await server.Completion;
        Assert.Empty(destination.Requests);
        Assert.False(destination.HasPendingConnection);
    }

    [Theory]
    [InlineData("{\"model\":\"other:1\",\"response\":\"bad\",\"done\":true,\"prompt_eval_count\":3,\"eval_count\":1}")]
    [InlineData("{\"model\":\"qwen2.5:3b\",\"response\":\"bad\",\"done\":false,\"prompt_eval_count\":3,\"eval_count\":1}")]
    [InlineData("{\"model\":\"qwen2.5:3b\",\"response\":\"bad\",\"done\":true,\"prompt_eval_count\":3,\"eval_count\":65}")]
    [InlineData("{\"model\":\"qwen2.5:3b\",\"response\":\"bad\",\"done\":true,\"prompt_eval_count\":3,\"eval_count\":1,\"remote_model\":\"cloud\"}")]
    [InlineData("{\"model\":\"qwen2.5:3b\",\"response\":\"bad\",\"done\":true,\"done\":false,\"prompt_eval_count\":3,\"eval_count\":1}")]
    [InlineData("{\"model\":\"qwen2.5:3b\",\"response\":\"bad\",\"done\":true,\"prompt_eval_count\":512,\"eval_count\":1}")]
    [InlineData("{invalid-json")]
    public async Task InvalidResponseCannotEscape(string response)
    {
        await using var server = new FakeServer(Tags, response);
        using var gateway = Gateway(server.Endpoint);
        var result = await gateway.GenerateAsync(Model, "fixture");
        Assert.Equal("INVALID_RESPONSE", result.Status);
        Assert.Null(result.Text);
    }

    [Fact]
    public async Task OversizeResponseIsRejected()
    {
        await using var server = new FakeServer(Tags, new string('x', 33000));
        using var gateway = Gateway(server.Endpoint);
        Assert.Equal("INVALID_RESPONSE", (await gateway.GenerateAsync(Model, "fixture")).Status);
    }

    [Fact]
    public async Task GenerationStallHonorsDeadlineAndNeverReturnsText()
    {
        await using var server = new FakeServer(Tags, "stall");
        using var gateway = Gateway(server.Endpoint, TimeSpan.FromSeconds(1));
        var result = await gateway.GenerateAsync(Model, "fixture");
        Assert.Equal("TIMEOUT", result.Status);
        Assert.Null(result.Text);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task SharedDeadlineAndConcurrencyFailClosed()
    {
        await using var server = new FakeServer("stall");
        using var gateway = Gateway(server.Endpoint, TimeSpan.FromMilliseconds(500));
        var first = gateway.GenerateAsync(Model, "fixture");
        await server.Accepted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("BUSY", (await gateway.GenerateAsync(Model, "other fixture")).Status);
        Assert.Equal("TIMEOUT", (await first).Status);
        Assert.Single(server.Requests);
    }

    private static RacLocalOllamaGateway Gateway(string endpoint, TimeSpan? timeout = null) =>
        new(endpoint, new Dictionary<string, string> { [Model] = Digest }, timeout ?? TimeSpan.FromSeconds(5), 512, 64);

    private sealed class FakeServer : IAsyncDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly CancellationTokenSource stop = new();
        public readonly List<string> Requests = [];
        public readonly TaskCompletionSource Accepted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Endpoint { get; }
        public Task Completion { get; }
        public bool HasPendingConnection => listener.Pending();

        public FakeServer(params string[] responses)
        {
            listener.Start();
            Endpoint = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
            Completion = Serve(responses);
        }

        async Task Serve(string[] responses)
        {
            try
            {
                foreach (var response in responses)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
                    var request = new StringBuilder();
                    int length = 0;
                    while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 } line)
                    {
                        request.AppendLine(line);
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            length = int.Parse(line.Split(':', 2)[1]);
                    }
                    var body = new char[length];
                    if (length > 0) await reader.ReadBlockAsync(body.AsMemory(), stop.Token);
                    request.Append(body);
                    Requests.Add(request.ToString());
                    Accepted.TrySetResult();
                    if (response == "stall") { await Task.Delay(Timeout.Infinite, stop.Token); continue; }
                    var bytes = Encoding.UTF8.GetBytes(response);
                    var headers = response.StartsWith("redirect:", StringComparison.Ordinal)
                        ? "HTTP/1.1 302 Found\r\nLocation: " + response[9..] + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                        : $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), stop.Token);
                    if (!response.StartsWith("redirect:", StringComparison.Ordinal))
                        await stream.WriteAsync(bytes, stop.Token);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (SocketException) when (stop.IsCancellationRequested) { }
        }

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            listener.Stop();
            await Completion;
            stop.Dispose();
        }
    }
}
