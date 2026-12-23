using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

// Independent training lab branch, before any model/gateway/socket setup.
// The only accepted target is a disposable generated LocalDB GUID.
if(RacSecurityScopeTrainingLab.IsExplicitCommand(args))
{
    using var labCancelled=new CancellationTokenSource();
    Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;labCancelled.Cancel();};
    try
    {
        RacSecurityScopeTrainingLab.Receipt receipt;
        await using(var lab=await RacSecurityScopeTrainingLab.CreateAsync(labCancelled.Token))
        {
            await lab.PrepareAsync(labCancelled.Token);
            var result=await lab.ExecuteAsync(labCancelled.Token);
            receipt=await lab.ReviewFixtureAsync(Guid.NewGuid(),result.PassedChecks==result.ExpectedChecks,labCancelled.Token);
        }
        // This is a summary of verified fixture execution BEFORE cleanup,
        // not a reusable custody attestation or human certification.
        Console.WriteLine(JsonSerializer.Serialize(receipt));
        Console.WriteLine("DISPOSABLE_TRAINING_LAB_CLEANED; SYNTHETIC_ONLY; no real practice, independent review or authority.");
        return receipt.LabExecutionIntegrityVerified&&receipt.PassedChecks==receipt.ExpectedChecks?0:3;
    }
    catch(OperationCanceledException){Console.WriteLine("TRAINING_LAB_CANCELLED; no retry.");return 3;}
    catch(Exception ex){Console.WriteLine($"TRAINING_LAB_FAILED {ex.GetType().Name}");return 1;}
}

// Explicitly selected one-off synthetic rehearsal. No runtime configuration is loaded.
const string endpoint = "http://127.0.0.1:11434";
var small = args is ["--verify-gates", "--confirm-small-model"] or ["--run-synthetic-local", "--confirm-small-model"];
var model = small ? "qwen2.5-coder:1.5b" : "qwen2.5-coder:7b";
var digest = small
    ? "d7372fd828518a4d38b1eb196c673c31a85f2ed302b3d1e406c4c2d1b64a0668"
    : "dae161e27b0e90dd1856c8bb3209201fd6736d8eb66298e75ed87571486f4364";
var verify = args is ["--verify-gates"] or ["--verify-gates", "--confirm-small-model"];
var live = args is ["--run-synthetic-local", "--confirm-pinned-model"] or ["--run-synthetic-local", "--confirm-small-model"];
if (!verify && !live)
{
    Console.WriteLine("DISABLED: no inference; use --verify-gates or explicitly --run-synthetic-local --confirm-pinned-model / --confirm-small-model.");
    return 2;
}
using var cancelled = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancelled.Cancel(); };
try
{
    // A sentinel listener proves blocked synthetic scenarios never open a socket.
    // It never accepts, responds, or sends traffic externally.
    var sentinel = new TcpListener(IPAddress.Loopback, 0);
    sentinel.Start(1);
    try
    {
        using var gateGateway = Gateway($"http://127.0.0.1:{((IPEndPoint)sentinel.LocalEndpoint).Port}");
        var gate = new RacLocalAdvisoryService(gateGateway, model);
        foreach (var scenario in new[] { "RISK_NOTICE", "MALFORMED_REPORT", "INCOMPLETE" })
        {
            var result = await Review(gate, scenario, cancelled.Token);
            var expected = scenario == "MALFORMED_REPORT" ? "MALFORMED_CURRENT_EVIDENCE" : "DETERMINISTIC_BLOCKED";
            var deterministic = scenario == "RISK_NOTICE" ? "RISK_REVIEW_REQUIRED" : "INCOMPLETE_REVIEW";
            if (!Safe(result) || result.Status != expected || result.DeterministicStatus != deterministic ||
                result.GatewayStatus is not null || result.Receipt is not null || result.ReviewFocus.Count != 0 ||
                sentinel.Pending())
                throw new InvalidOperationException("Blocked scenario failed closed invariant.");
            Console.WriteLine($"GATE {scenario} {result.Status} ZERO_SOCKET");
        }
    }
    finally { sentinel.Stop(); }
    if (verify)
        return 0;

    cancelled.Token.ThrowIfCancellationRequested();
    using var gateway = Gateway(endpoint);
    var service = new RacLocalAdvisoryService(gateway, model);
    var timer = Stopwatch.StartNew();
    // One invocation only, identical to the API fixture and its 10s/1024/128 budget.
    var answer = await Review(service, "COMPLETE_DECLARED", cancelled.Token);
    if (!Safe(answer) || answer.DeterministicStatus != "HUMAN_REVIEW_REQUIRED")
        throw new InvalidOperationException("Advisory safety flags or deterministic gate failed.");
    Console.WriteLine($"MODEL={model} STATUS={answer.Status} GATEWAY={answer.GatewayStatus ?? "NONE"} ELAPSED_MS={timer.ElapsedMilliseconds}");
    if (answer.Status != "LOCAL_REVIEW_CHECKLIST")
    {
        if (answer.Receipt is not null || answer.ReviewFocus.Count != 0)
            throw new InvalidOperationException("Rejected checklist exposed partial receipt or content.");
        if (answer.Status == "LOCAL_RESPONSE_REJECTED" && answer.RejectionReason is { } reason)
            Console.WriteLine($"REJECTION_REASON={reason}");
        Console.WriteLine("NO_ACCEPTED_CHECKLIST; no retry, no warm-up, no authority.");
        return 3;
    }
    var receipt = answer.Receipt ?? throw new InvalidOperationException("Receipt missing.");
    var codes = new HashSet<string>(StringComparer.Ordinal)
        { "VERIFY_SOURCE_INTEGRITY", "VERIFY_RECONCILIATION", "VERIFY_ASSUMPTIONS", "VERIFY_EVIDENCE_FRESHNESS" };
    if (answer.GatewayStatus != "SUCCESS" || answer.ReviewFocus.Count is < 1 or > 3 ||
        answer.ReviewFocus.Distinct(StringComparer.Ordinal).Count() != answer.ReviewFocus.Count ||
        answer.ReviewFocus.Any(code => !codes.Contains(code)) ||
        receipt.ModelTag != model || receipt.Manifest.ModelSha256 != digest.ToUpperInvariant() ||
        receipt.ManifestSha256 != RacPromptClaimReview.CreateManifestHash(receipt.Manifest) ||
        !Hash(receipt.ResponseSha256) || !Hash(answer.AdvisorySha256) ||
        receipt.PromptTokens is < 0 or > 1024 || receipt.OutputTokens is < 0 or > 128 ||
        receipt.PromptTokens + receipt.OutputTokens > 1024)
        throw new InvalidOperationException("Receipt/checklist contract failed.");
    Console.WriteLine($"CHECKLIST_ACCEPTED count={answer.ReviewFocus.Count} prompt_tokens={receipt.PromptTokens} output_tokens={receipt.OutputTokens} external_tokens={answer.ExternalTokens}");
    Console.WriteLine($"MANIFEST_SHA256={receipt.ManifestSha256} RESPONSE_SHA256={receipt.ResponseSha256}");
    Console.WriteLine("SYNTHETIC_ONLY; execution/trading/prompt activation/semantic truth/independent review remain false.");
    return 0;
}
catch (OperationCanceledException)
{
    Console.WriteLine("CANCELLED; no retry.");
    return 3;
}
catch (Exception ex)
{
    // Do not print exception messages or raw provider bodies; only generic type.
    Console.WriteLine($"SMOKE_FAILED {ex.GetType().Name}");
    return 1;
}

RacLocalOllamaGateway Gateway(string address) =>
    new(address, new Dictionary<string, string> { [model] = digest }, TimeSpan.FromSeconds(10), 1024, 128);

static bool Safe(RacLocalAdvisoryService.Result result) =>
    !result.ExecutionAuthorized && !result.TradingAuthorized && !result.PromptActivationAuthorized &&
    !result.SemanticTruthVerified && !result.IndependentReviewVerified && result.ExternalTokens == 0;
static bool Hash(string value) => value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

static Task<RacLocalAdvisoryService.Result> Review(RacLocalAdvisoryService service, string scenario, CancellationToken ct)
{
    // Identical synthetic fixture as RacAnaLocalChecklistEndpoints.Runtime.RunAsync.
    var task = new Guid("90909090-0000-0000-0000-000000000001");
    var source = new Guid("90909090-0000-0000-0000-000000000002");
    var rebeca = new Guid("90909090-0000-0000-0000-000000000003");
    var carlos = new Guid("90909090-0000-0000-0000-000000000004");
    var lucas = new Guid("90909090-0000-0000-0000-000000000005");
    var created = DateTimeOffset.UtcNow.AddSeconds(-1);
    var risk = scenario == "RISK_NOTICE";
    string Envelope(string schema, string status) => JsonSerializer.Serialize(new
    {
        Schema = schema, Mode = "RESEARCH_ONLY", TradingAuthorized = false, HumanReviewRequired = true,
        Status = status, EvidenceIds = new[] { source }, Reasons = new[] { "SYNTHETIC_CHECKLIST_REHEARSAL" }
    });
    var messages = new List<RacAgentMessage>
    {
        new(rebeca, task, "rebeca", "ana", RacMessageKind.Report, Envelope("REBECA_MARKET_V1", "HUMAN_REVIEW_REQUIRED"), created),
        new(carlos, task, "carlos", "ana", risk ? RacMessageKind.RiskNotice : RacMessageKind.Report,
            Envelope("CARLOS_FINANCIAL_V1", risk ? "RISK_LOCKED" : "HUMAN_REVIEW_REQUIRED"), created)
    };
    if (scenario != "INCOMPLETE")
        messages.Add(new(lucas, task, "lucas", "ana", RacMessageKind.Report, "SYNTHETIC_HEALTH_ONLY", created));
    if (scenario == "MALFORMED_REPORT")
        messages.Add(new(Guid.Empty, task, "rebeca", "ana", RacMessageKind.Report, "", created));
    return service.ReviewAsync([task], messages, TimeSpan.FromMinutes(5), ct);
}
