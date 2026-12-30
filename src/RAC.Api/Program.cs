using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RAC.Api;
using RAC.Api.Models;
using RAC.Api.Security;
using RAC.Api.Services;
using RAC.Infrastructure;
using RAC.Domain;
using RAC.Application;

var builder = WebApplication.CreateBuilder(args);
var requireProtectedSql = builder.Configuration.GetValue<bool>("Rac:Sql:RequireProtectedRuntime");
var racConnection = requireProtectedSql
    ? RacSqlConnectionSecret.ReadProtectedRuntime()
    : RacSqlConnectionSecret.Read()
    ?? builder.Configuration.GetConnectionString("RAC");
if (string.IsNullOrWhiteSpace(racConnection))
    throw new InvalidOperationException("RAC requer conexÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o SQL Server configurada; execuÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o bloqueada.");

if (requireProtectedSql)
    await RacSqlRuntimePermissionProbe.ValidateAsync(racConnection);

builder.Services.AddDbContextFactory<RacDbContext>(options => options.UseSqlServer(racConnection));
builder.Services.AddRacAuthentication(builder.Environment.IsDevelopment());
builder.Services.AddScoped<RacImprovementDecisionStore>();
builder.Services.AddRacAgentAuthentication();
builder.Services.AddSingleton<RacAgentHeartbeatMonitor>();
builder.Services.AddHostedService<RacAgentHomologationExpiryWorker>();
RacDataProtection.Configure(builder.Services, builder.Configuration);
builder.Services.AddSingleton(builder.Configuration.GetSection("Rac:Risk").Get<RiskPolicy>() ?? new RiskPolicy());
builder.Services.AddSingleton<ProductionRiskPolicyStore>();
builder.Services.AddSingleton<RacSimulator>();
builder.Services.AddSingleton<RacPersistentEngine>();
builder.Services.AddHostedService<RacWorker>();
builder.Services.AddHttpClient<BinancePublicMarketClient>(client =>
{
    client.BaseAddress = new Uri("https://data-api.binance.vision/");
    client.Timeout = TimeSpan.FromSeconds(12);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("RAC-MarketObserver/0.7");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }).AddHttpMessageHandler(sp => new RacPublicRequestHandler(sp.GetRequiredService<RacPublicRequestGate>(), TimeProvider.System, sp.GetRequiredService<RacPublicWeightBudget>()));
builder.Services.AddBrokerAccountMetadata();
builder.Services.AddSingleton<RacMarketDataService>();
builder.Services.AddSingleton<RacStrategyService>();
builder.Services.AddSingleton<RacWalkForwardService>();
builder.Services.AddSingleton<RacExtendedHistoryService>();
builder.Services.AddSingleton<RebecaNewsCalendar>();
builder.Services.AddHostedService<RebecaFeedWorker>();
builder.Services.AddHttpClient<FederalReserveNewsClient>(c => c.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHostedService<RebecaOfficialNewsWorker>();
builder.Services.AddSingleton<ResearchSourceCandidates>();
builder.Services.AddSingleton<ResearchSourceStore>();
builder.Services.AddSingleton<ResearchSourceReviewStore>();
builder.Services.AddSingleton<ResearchPublicationStore>();
builder.Services.AddSingleton<ResearchExecutionStore>();
builder.Services.AddSingleton<ResearchProductivityReader>();
builder.Services.AddSingleton<ResearchKnowledgeStore>();
builder.Services.AddSingleton<ResearchLicenseStore>();
builder.Services.AddHttpClient<CrossrefResearchClient>(c => c.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHostedService<RebecaResearchWorker>();
builder.Services.AddSingleton(sp => RacValidationChain.CreateDefault(sp.GetRequiredService<RebecaNewsCalendar>(),
    builder.Configuration.GetSection("Rac:ValidationChain").Get<RacValidationOptions>()));
builder.Services.AddSingleton<RacPaperTraderHeartbeat>();
builder.Services.AddSingleton<RacPaperTradingService>(sp=>new RacPaperTradingService(
    sp.GetRequiredService<IDbContextFactory<RacDbContext>>(),
    sp.GetRequiredService<BinancePortfolioPricesClient>(),
    sp.GetRequiredService<ILogger<RacPaperTradingService>>(),
    sp.GetRequiredService<RacValidationChain>(),
    builder.Configuration.GetValue<bool>("Paper:IndividualMemoryEnabled",false)
        ?new RacIndividualMemoryReader(sp.GetRequiredService<IDbContextFactory<RacDbContext>>())
        :null,
    sp.GetRequiredService<RacPaperTraderHeartbeat>(),
    builder.Configuration.GetValue<decimal?>("Paper:MinimumNetProfitPct")));
builder.Services.AddHostedService<RacPaperTradingWorker>();
builder.Services.AddSingleton<RacPaperMonitoringService>();
builder.Services.AddSingleton<RacSafetyMonitoringService>();
builder.Services.AddScoped<PaperRiskReviewService>();
builder.Services.AddScoped<PaperRecoveryDecisionService>();
builder.Services.AddHostedService<RacPaperMonitoringWorker>();
// No mainnet order endpoint can be injected into this hard-pinned Testnet client.
builder.Services.AddSingleton<BinanceTestnetCredentialStore>();
builder.Services.AddHttpClient<BinanceTestnetOrderClient>(client =>
{
    client.BaseAddress = new Uri("https://testnet.binance.vision/");
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("RAC-Testnet-Only/1.2");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    UseCookies = false, AllowAutoRedirect = false
});
builder.Logging.AddFilter("System.Net.Http.HttpClient.BinanceTestnetOrderClient", LogLevel.None);
builder.Services.AddSingleton<RacTestnetExecutor>();
builder.Services.AddHostedService<RacTestnetWorker>();
builder.Services.AddHostedService<RacMarketDataWorker>();
builder.Services.AddHttpClient<BinancePortfolioPricesClient>(client =>
{
    client.BaseAddress = new Uri("https://data-api.binance.vision/");
    client.Timeout = TimeSpan.FromSeconds(12);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("RAC-Spot-Portfolio-0.8");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }).AddHttpMessageHandler(sp => new RacPublicRequestHandler(sp.GetRequiredService<RacPublicRequestGate>(), TimeProvider.System, sp.GetRequiredService<RacPublicWeightBudget>()));
builder.Services.AddSingleton<RacSpotPortfolioService>();

// Real account inspection is read-only, explicitly requested and never scheduled.
builder.Services.AddSingleton<BinanceSpotCredentialStore>();
builder.Services.AddHttpClient<BinanceSpotAccountClient>(client =>
{
    client.BaseAddress = new Uri("https://api.binance.com/");
    client.Timeout = TimeSpan.FromSeconds(12);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("RAC-Spot-Wallet-ReadOnly/0.7");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    UseCookies = false,
    AllowAutoRedirect = false
});
builder.Services.AddSingleton<RacSpotActivityService>();
builder.Services.AddHttpClient<BinanceSpotActivityClient>(client =>
{
    client.BaseAddress = new Uri("https://api.binance.com/");
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("RAC-Spot-Activity-ReadOnly/0.9");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    UseCookies = false,
    AllowAutoRedirect = false
});
builder.Logging.AddFilter("System.Net.Http.HttpClient.BinanceSpotActivityClient", LogLevel.None);
// Signed URLs contain HMAC signatures: never log outgoing request URIs.
builder.Logging.AddFilter("System.Net.Http.HttpClient.BinanceSpotAccountClient", LogLevel.None);
builder.Services.AddHttpClient("binance", client =>
{
    client.BaseAddress = new Uri("https://testnet.binance.vision/");
    client.Timeout = TimeSpan.FromSeconds(8);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }).AddHttpMessageHandler(sp => new RacPublicRequestHandler(sp.GetRequiredService<RacPublicRequestGate>(), TimeProvider.System, sp.GetRequiredService<RacPublicWeightBudget>()));
RacIndividualMemoryReader? SpecialistMemory(IServiceProvider services,string specialist) =>
    builder.Configuration.GetValue<bool>($"Specialists:{specialist}:IndividualMemoryEnabled",false)
        ?new RacIndividualMemoryReader(services.GetRequiredService<IDbContextFactory<RacDbContext>>())
        :null;

var danielEnabled = builder.Configuration.GetValue<bool>("Specialists:Daniel:Enabled");
var gabrielEnabled = builder.Configuration.GetValue<bool>("Specialists:Gabriel:Enabled");
var rafaelEnabled = builder.Configuration.GetValue<bool>("Specialists:Rafael:Enabled");
var samuelEnabled = builder.Configuration.GetValue<bool>("Specialists:Samuel:Enabled");
var miguelEnabled = builder.Configuration.GetValue<bool>("Specialists:Miguel:Enabled");
var lucasEnabled = builder.Configuration.GetValue<bool>("Specialists:Lucas:Enabled");
var enabledSpecialists = new[] { danielEnabled ? "daniel" : null, gabrielEnabled ? "gabriel" : null,
    rafaelEnabled ? "rafael" : null, samuelEnabled ? "samuel" : null, miguelEnabled ? "miguel" : null, lucasEnabled ? "lucas" : null }.OfType<string>().ToArray();
if (enabledSpecialists.Length > 0)
{
    builder.Services.AddSingleton<RacAgentTaskStore>();
    builder.Services.AddSingleton<RacAgentMessageStore>();
    builder.Services.AddSingleton<RacSpecialistDispatcher>(sp =>
        new RacSpecialistDispatcher(sp.GetRequiredService<IDbContextFactory<RacDbContext>>(),
            enabledSpecialists[0], enabledSpecialists.ElementAtOrDefault(1), enabledSpecialists.ElementAtOrDefault(2), enabledSpecialists.ElementAtOrDefault(3), enabledSpecialists.ElementAtOrDefault(4), enabledSpecialists.ElementAtOrDefault(5)));
    builder.Services.AddHostedService<RAC.Api.RacSpecialistDispatchWorker>();
}
builder.Services.AddSingleton(new RacPublicRequestGate(TimeProvider.System));
builder.Services.AddSingleton(new RacPublicWeightBudget(TimeProvider.System));
if (danielEnabled)
{
    builder.Services.AddSingleton<DanielDiscoveryStore>();
    builder.Services.AddSingleton<DanielDiscoveryReporter>();
    builder.Services.AddSingleton<DanielBinancePublicClient>(sp => new DanielBinancePublicClient(RacPublicRequestHandler.CreateClient(sp.GetRequiredService<RacPublicRequestGate>(),32*1024*1024,sp.GetRequiredService<RacPublicWeightBudget>())));
    builder.Services.AddSingleton<DanielTaskExecutor>(sp=>new DanielTaskExecutor(
        sp.GetRequiredService<IDbContextFactory<RacDbContext>>(),
        sp.GetRequiredService<DanielBinancePublicClient>(),sp.GetRequiredService<RacAgentTaskStore>(),
        sp.GetRequiredService<DanielDiscoveryStore>(),sp.GetRequiredService<DanielDiscoveryReporter>(),
        SpecialistMemory(sp,"Daniel")));
    builder.Services.AddHostedService<RAC.Api.DanielDiscoveryWorker>();
}
if (gabrielEnabled)
{
    var matrixPath = builder.Configuration["Specialists:Gabriel:MatrixPath"];
    if (string.IsNullOrWhiteSpace(matrixPath) || !Path.IsPathFullyQualified(matrixPath) || !File.Exists(matrixPath))
        throw new InvalidOperationException("Gabriel requires an existing absolute research matrix path.");
    builder.Services.AddSingleton<RacAgentMessageStore>();
    builder.Services.AddSingleton<GabrielResearchReporter>();
    builder.Services.AddSingleton<Func<CancellationToken,Task<string>>>(_ => async ct =>
    {
        await using var stream = File.OpenRead(matrixPath);
        if (stream.Length > 8*1024*1024) throw new InvalidDataException("Matrix too large.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(ct);
    });
    RAC.Api.GabrielDynamicHistoricalRegistration.AddGabrielDynamicHistoricalSource(builder.Services,builder.Configuration);
    builder.Services.AddSingleton<GabrielTaskExecutor>(sp=>new GabrielTaskExecutor(
        sp.GetRequiredService<RacAgentTaskStore>(),sp.GetRequiredService<RacAgentMessageStore>(),
        sp.GetRequiredService<GabrielResearchReporter>(),
        sp.GetRequiredService<Func<CancellationToken,Task<string>>>(),
        sp.GetService<Func<IReadOnlyList<string>,CancellationToken,Task<string>>>(),
        SpecialistMemory(sp,"Gabriel")));
    builder.Services.AddHostedService<RAC.Api.GabrielResearchWorker>();
}

if (rafaelEnabled)
{
    var section = builder.Configuration.GetSection("Specialists:Rafael");
    var limits = new RafaelAllocationLimits(
        section.GetValue<decimal>("ReservePercent",100m),
        section.GetValue<decimal>("MaxExposurePercent",0m),
        section.GetValue<decimal>("MaxPositionPercent",0m));
    var age = TimeSpan.FromSeconds(section.GetValue<int>("MaximumAgeSeconds",120));
    var tolerance = section.GetValue<decimal>("ReconciliationToleranceBrl",0.01m);
    RafaelAllocationCapacity.Evaluate(new RafaelCapitalSnapshot(0,0,0,true),limits);
    RafaelFinancialHealth.Evaluate(new RafaelCapitalSnapshot(0,0,0,true),0,
        DateTimeOffset.UtcNow,null,false,DateTimeOffset.UtcNow,age,tolerance);
    builder.Services.AddSingleton<RafaelCapitalReader>();
    builder.Services.AddSingleton<RafaelFinancialReporter>();
    builder.Services.AddSingleton<RafaelTaskExecutor>(sp => new RafaelTaskExecutor(
        sp.GetRequiredService<RacAgentTaskStore>(),sp.GetRequiredService<RacAgentMessageStore>(),
        sp.GetRequiredService<RafaelFinancialReporter>(),sp.GetRequiredService<RafaelCapitalReader>(),
        limits,age,tolerance,SpecialistMemory(sp,"Rafael")));
    builder.Services.AddHostedService<RAC.Api.RafaelCapitalWorker>();
}

if (samuelEnabled)
{
    var section = builder.Configuration.GetSection("Specialists:Samuel");
    var symbol = section["Symbol"] ?? "BTCUSDT";
    var quantities = section.GetSection("Quantities").Get<decimal[]>() ?? new decimal[] { 0.0001m };
    var fee = section.GetValue<decimal>("FeePercent",0.1m);
    var impact = section.GetValue<decimal>("MaxImpactPercent",0m);
    var cost = section.GetValue<decimal>("MaxCostPercent",0m);
    if (!System.Text.RegularExpressions.Regex.IsMatch(symbol,@"\A[A-Z0-9]{2,16}USDT\z") ||
        quantities.Length<1 || quantities.Length>5 || quantities.Any(q=>q<=0) ||
        quantities.Distinct().Count()!=quantities.Length || fee<0 || fee>=100 ||
        impact<0 || impact>100 || cost<0 || cost>100)
        throw new InvalidOperationException("Invalid Samuel research configuration.");
    builder.Services.AddSingleton<SamuelBinanceDepthClient>(sp => new SamuelBinanceDepthClient(RacPublicRequestHandler.CreateClient(sp.GetRequiredService<RacPublicRequestGate>(),1024*1024,sp.GetRequiredService<RacPublicWeightBudget>())));
    builder.Services.AddSingleton<SamuelLiquidityReporter>();
    builder.Services.AddSingleton<SamuelTaskExecutor>(sp => new SamuelTaskExecutor(
        sp.GetRequiredService<RacAgentTaskStore>(),sp.GetRequiredService<RacAgentMessageStore>(),
        sp.GetRequiredService<SamuelLiquidityReporter>(),sp.GetRequiredService<SamuelBinanceDepthClient>().ReadAsync,
        symbol,quantities,fee,impact,cost,SpecialistMemory(sp,"Samuel")));
    builder.Services.AddHostedService<RAC.Api.SamuelLiquidityWorker>();
}

if (miguelEnabled)
{
    var section = builder.Configuration.GetSection("Specialists:Miguel");
    var moneyTolerance = section.GetValue<decimal>("MoneyToleranceBrl",0.01m);
    var quantityTolerance = section.GetValue<decimal>("QuantityTolerance",0.000001m);
    var maximumAgeSeconds = section.GetValue<int>("MaximumAgeSeconds",120);
    if (moneyTolerance<0 || moneyTolerance>0.01m || quantityTolerance<0 ||
        quantityTolerance>0.000001m || maximumAgeSeconds<1 || maximumAgeSeconds>300)
        throw new InvalidOperationException("Invalid Miguel audit configuration.");
    builder.Services.AddSingleton<MiguelAuditReader>();
    builder.Services.AddSingleton<MiguelAuditReporter>();
    builder.Services.AddSingleton<MiguelTaskExecutor>(sp => new MiguelTaskExecutor(
        sp.GetRequiredService<RacAgentTaskStore>(),sp.GetRequiredService<RacAgentMessageStore>(),
        sp.GetRequiredService<MiguelAuditReporter>(),sp.GetRequiredService<MiguelAuditReader>(),
        moneyTolerance,quantityTolerance,TimeSpan.FromSeconds(maximumAgeSeconds),SpecialistMemory(sp,"Miguel")));
    builder.Services.AddHostedService<RAC.Api.MiguelAuditWorker>();
}

if (lucasEnabled)
{
    var section = builder.Configuration.GetSection("Specialists:Lucas");
    var age = section.GetValue<int>("MaximumAgeSeconds",60);
    var latency = section.GetValue<int>("MaximumLatencyMilliseconds",1000);
    var offset = section.GetValue<int>("MaximumClockOffsetMilliseconds",1000);
    if(age<30 || age>120 || latency<100 || latency>10000 || offset<100 || offset>5000)
        throw new InvalidOperationException("Invalid Lucas connectivity configuration.");
    builder.Services.AddKeyedSingleton<HttpClient>("lucas-probe",(sp,_)=>RacPublicRequestHandler.CreateClient(sp.GetRequiredService<RacPublicRequestGate>(),4096,sp.GetRequiredService<RacPublicWeightBudget>()));
    builder.Services.AddSingleton<LucasExchangeProbeRegistry>(sp=>
    {
        var http=sp.GetRequiredKeyedService<HttpClient>("lucas-probe");
        return new LucasExchangeProbeRegistry(new ILucasExchangeProbe[]{
            new LucasBinancePublicClient(http),new LucasBinanceTestnetClient(http)});
    });
    builder.Services.AddSingleton<LucasConnectivityService>(sp=>new LucasConnectivityService(
        sp.GetRequiredService<LucasExchangeProbeRegistry>(),TimeSpan.FromSeconds(age),
        TimeSpan.FromMilliseconds(latency),TimeSpan.FromMilliseconds(offset)));
    builder.Services.AddSingleton<LucasConnectivityReporter>();
    builder.Services.AddSingleton<LucasTaskExecutor>(sp=>new LucasTaskExecutor(
        sp.GetRequiredService<RacAgentTaskStore>(),sp.GetRequiredService<RacAgentMessageStore>(),
        sp.GetRequiredService<LucasConnectivityReporter>(),sp.GetRequiredService<LucasConnectivityService>().AssessAsync,
        SpecialistMemory(sp,"Lucas")));
    builder.Services.AddHostedService<RAC.Api.LucasConnectivityWorker>();
}

RAC.Api.RacAnaAdvisoryRegistration.AddRacAnaAdvisory(builder.Services,builder.Configuration);
builder.Services.AddRacLocalModelDraftManagement(builder.Configuration);
builder.Services.AddRacLocalChecklistQueueDiagnostic(builder.Configuration);
RAC.Api.RacLocalGatewayObservationEndpoints.AddRacLocalGatewayObservation(builder.Services,builder.Configuration);
RAC.Api.RacResearchCustodyStatusRegistration.AddRacResearchCustodyStatus(builder.Services,builder.Configuration);
RAC.Api.RacResearchCustodyMonitorRegistration.AddRacResearchCustodyMonitor(builder.Services,builder.Configuration);
RAC.Api.RacResearchCustodyAlertRegistration.AddRacResearchCustodyAlerts(builder.Services,builder.Configuration);
RAC.Api.RacResearchCustodyReceiptRegistration.AddRacResearchCustodyReceipts(builder.Services,builder.Configuration);
RAC.Api.RacResearchCustodyIncidentRegistration.AddRacResearchCustodyIncidents(builder.Services,builder.Configuration);

var app = builder.Build();
app.UseRacSecurity();
app.MapRacAuthentication();
app.MapRacLocalModelDraftManagement();
app.MapRacLocalChecklistQueueDiagnostic();
app.MapBrokerAccountMetadataEndpoints();
app.MapRacPatrimonialSimulation();
app.MapRacExecutiveReportDemoEndpoint();
app.MapRacExecutiveReportPreviewEndpoint();
app.MapRacPaperCapitalReviewEndpoint();
app.MapRacInstrumentCatalogHistoryEndpoint();
app.MapRacAgentAuthentication();
app.MapProductionRiskPolicyEndpoints();
RAC.Api.RacAnaAdvisoryEndpoints.MapRacAnaAdvisories(app);
RAC.Api.RacLocalGatewayObservationEndpoints.MapRacLocalGatewayObservation(app);
RAC.Api.RacResearchCustodyStatusRegistration.MapRacResearchCustodyStatus(app);
RAC.Api.RacResearchCustodyMonitorRegistration.MapRacResearchCustodyMonitor(app);
RAC.Api.RacResearchCustodyHistoryEndpoints.MapRacResearchCustodyHistory(app);
RAC.Api.RacResearchCustodyReceiptRegistration.MapRacResearchCustodyReceipts(app);
RAC.Api.RacResearchCustodyIncidentRegistration.MapRacResearchCustodyIncidents(app);
var improvementRoot = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", ".."));
RAC.Api.RacImprovementDashboard.MapRacImprovements(app, improvementRoot);
app.MapRacImprovementDecisions(improvementRoot);

app.MapGet("/api/health", async (IDbContextFactory<RacDbContext> factory, CancellationToken ct) =>
{
    await using var db=await factory.CreateDbContextAsync(ct);
    var testnetEnabled=await db.TestnetExecutionStates.AsNoTracking()
        .AnyAsync(x=>x.Id==1 && x.Enabled && !x.CircuitLocked && !x.EmergencyStopped,ct);
    return new
    {
        status = "ok", project = "RAC", environment = "SIMULACAO_LOCAL",
        realOrdersEnabled = false, testnetOrderEnabled = testnetEnabled
    };
}).AllowAnonymous();

app.MapGet("/api/research/robustness", () =>
{
    try
    {
        var monthly = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "RAC", "research", "monthly");
        return Results.Ok(RacRobustnessDashboardReport.Load(monthly));
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException or
        ArgumentException or InvalidOperationException or KeyNotFoundException or
        FormatException or OverflowException)
    {
        return Results.Ok(new { available = false, mode = "ROBUSTNESS_INVALID",
            paperModified = false, orderPlacementEnabled = false,
            promotionAllowed = false,
            notice = "RelatÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â³rio SHADOW invÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¡lido ou incompleto. Nenhuma estratÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â©gia aprovada." });
    }
}).RequireAuthorization();

app.MapGet("/api/research/frozen-decisions", () =>
{
    try
    {
        var monthly = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "RAC", "research", "monthly");
        return Results.Ok(RacFrozenDecisionAudit.Load(monthly));
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException or
        ArgumentException or InvalidOperationException or KeyNotFoundException or
        FormatException or OverflowException)
    {
        return Results.Ok(new { available = false, mode = "FROZEN_DECISION_INVALID",
            paperModified = false, orderPlacementEnabled = false,
            promotionAllowed = false, notice = "Auditoria congelada invÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¡lida. Nenhuma estratÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â©gia aprovada." });
    }
}).RequireAuthorization();

app.MapGet("/api/research/six-month-validation", () =>
{
    try
    {
        var monthly = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
            "RAC", "research", "monthly");
        return Results.Ok(RacShadowSixMonthValidation.Load(monthly));
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException or
        ArgumentException or InvalidOperationException or KeyNotFoundException or
        FormatException or OverflowException)
    {
        return Results.Ok(new {
            available = false, mode = "SIX_MONTH_VALIDATION_FAILED",
            paperModified = false, orderPlacementEnabled = false,
            promotionAllowed = false,
            notice = "Pesquisa longitudinal incompleta ou invÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¡lida: nenhuma aprovaÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o."
        });
    }
}).RequireAuthorization();

app.MapGet("/api/research/overfit-screen", () =>
{
    try
    {
        var monthly = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
            "RAC", "research", "monthly");
        var history = RacShadowThreeMonthDashboard.Load(monthly);
        return Results.Ok(RacShadowOverfitDiagnostics.Assess(history));
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException or
        ArgumentException or InvalidOperationException or KeyNotFoundException or
        FormatException or OverflowException)
    {
        return Results.Ok(new {
            available = false, mode = "OVERFIT_SCREEN_INVALID",
            paperModified = false, orderPlacementEnabled = false,
            promotionAllowed = false,
            notice = "EvidÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âªncia estatÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â­stica indisponÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â­vel ou invÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¡lida. Nenhuma aprovaÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o."
        });
    }
}).RequireAuthorization();

app.MapGet("/api/research/three-month-dashboard", () =>
{
    try
    {
        var monthly = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
            "RAC", "research", "monthly");
        return Results.Ok(RacShadowThreeMonthDashboard.Load(monthly));
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException or
        ArgumentException or InvalidOperationException or KeyNotFoundException or
        FormatException or OverflowException)
    {
        return Results.Ok(new {
            available = false, mode = "REPORT_VALIDATION_FAILED",
            orderPlacementEnabled = false, promotionAllowed = false,
            notice = "ComparaÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o histÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â³rica invÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¡lida ou incompleta. Nenhuma estratÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â©gia autorizada."
        });
    }
}).RequireAuthorization();

app.MapGet("/api/research/shadow-dashboard", () =>
{
    try
    {
        var monthly = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
            "RAC", "research", "monthly");
        return Results.Ok(RacShadowDashboardReport.Load(monthly, "2026-10"));
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException or
        ArgumentException or InvalidOperationException or KeyNotFoundException or
        FormatException or OverflowException)
    {
        return Results.Ok(new {
            available = false, mode = "REPORT_VALIDATION_FAILED",
            month = "2026-10", agents = 0,
            orderPlacementEnabled = false, promotionAllowed = false,
            notice = "RelatÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â³rio SHADOW invÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¡lido ou indisponÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â­vel. Nenhum resultado autorizado."
        });
    }
}).RequireAuthorization();

app.MapGet("/api/state", (RacPersistentEngine engine, CancellationToken ct) =>
    engine.SnapshotAsync(ct)).RequireAuthorization();

app.MapPost("/api/control/start", (RacPersistentEngine engine, ClaimsPrincipal user, CancellationToken ct) =>
    HandleControlAsync(() => engine.StartAsync(ct, user.Identity?.Name))).RequireAuthorization("RacOperator");
app.MapPost("/api/control/pause", (RacPersistentEngine engine, ClaimsPrincipal user, CancellationToken ct) =>
    HandleControlAsync(() => engine.PauseAsync(ct, user.Identity?.Name))).RequireAuthorization("RacOperator");
app.MapPost("/api/control/step", (RacPersistentEngine engine, ClaimsPrincipal user, CancellationToken ct) =>
    HandleControlAsync(() => engine.StepAsync(ct, user.Identity?.Name))).RequireAuthorization("RacOperator");
app.MapPost("/api/control/reset", (RacPersistentEngine engine, ClaimsPrincipal user, CancellationToken ct) =>
    HandleControlAsync(() => engine.ResetAsync(ct, user.Identity?.Name))).RequireAuthorization("RacOperator");

app.MapPost("/api/risk/review", (RacRiskReviewRequest request,
    RacPersistentEngine engine, ClaimsPrincipal user, CancellationToken ct) =>
    HandleControlAsync(() => engine.ReviewAndResetAsync(
        user.Identity?.Name ?? "reviewer", request?.Justification ?? string.Empty, ct)))
    .RequireAuthorization("RacRiskReviewer");

app.MapGet("/api/history", async (RacDbContext db, CancellationToken ct) => new
{
    equity = await db.EquitySnapshots.AsNoTracking().OrderByDescending(x => x.Id).Take(100)
        .Select(x => new { x.EquityBrl, x.TotalContributionsBrl, x.DrawdownPercent, x.RecordedUtc }).ToListAsync(ct),
    orders = await db.Orders.AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(30)
        .Select(x => new { x.ClientOrderId, x.Symbol, x.Side, x.Quantity, x.Price, x.CreatedUtc, x.Mode }).ToListAsync(ct),
    contributions = await db.Contributions.AsNoTracking().OrderByDescending(x => x.OccurredUtc).Take(30)
        .Select(x => new { x.AmountBrl, x.IsVirtual, x.OccurredUtc }).ToListAsync(ct),
    riskLocks = await db.RiskLocks.AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(20)
        .Select(x => new { x.Reason, x.Active, x.CreatedUtc, x.ReleasedUtc }).ToListAsync(ct)
}).RequireAuthorization();

app.MapGet("/api/market/overview", async (
    RacDbContext db, RacMarketDataService feed, CancellationToken ct) =>
{
    var quotes = await db.MarketQuotes.AsNoTracking().OrderBy(x => x.Symbol)
        .Select(x => new { x.Symbol, x.PriceUsdt, x.ObservedUtc, x.Source })
        .ToListAsync(ct);
    return Results.Ok(new
    {
        feed = feed.Health, unit = "USDT",
        simulationLinked = false, orderPlacementEnabled = false,
        quotes = quotes.Select(q => new {
            q.Symbol, q.PriceUsdt, q.ObservedUtc, q.Source,
            stale = q.ObservedUtc < DateTimeOffset.UtcNow.AddMinutes(-3)
        })
    });
}).RequireAuthorization();

app.MapGet("/api/market/candles/{symbol}", async (
    string symbol, int? limit, RacDbContext db, CancellationToken ct) =>
{
    if (!RacMarketSymbols.IsSupported(symbol))
        return Results.BadRequest(new { error = "Par nÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o monitorado pelo RAC." });
    if (limit is < 1 or > 120)
        return Results.BadRequest(new { error = "Limite permitido: 1 a 120 candles." });
    var candles = await db.MarketCandles.AsNoTracking()
        .Where(x => x.Symbol == symbol && x.Interval == RacMarketSymbols.CandleInterval)
        .OrderByDescending(x => x.OpenUtc).Take(limit ?? 40)
        .Select(x => new { x.OpenUtc, x.CloseUtc, x.Open, x.High,
            x.Low, x.Close, x.Volume, x.QuoteVolume, x.Trades })
        .ToListAsync(ct);
    candles.Reverse();
    return Results.Ok(new { symbol, interval = "1m", source = RacMarketSymbols.Source,
        onlyClosed = true, candles });
}).RequireAuthorization();

app.MapGet("/api/strategy/overview", async (
    RacStrategyService strategies, CancellationToken ct) =>
    Results.Ok(await strategies.OverviewAsync(ct)))
    .RequireAuthorization();

app.MapGet("/api/strategy/walk-forward", async (
    RacWalkForwardService service, CancellationToken ct) =>
    Results.Ok(await service.AnalyzeAsync(ct)))
    .RequireAuthorization();

app.MapGet("/api/strategy/extended-history", async (
    RacExtendedHistoryService service, CancellationToken ct) =>
    Results.Ok(await service.AnalyzeAsync(ct)))
    .RequireAuthorization();

app.MapGet("/api/strategy/shadow-comparison", async (
    RacStrategyService strategies, CancellationToken ct) =>
    Results.Ok(await strategies.ShadowComparisonAsync(ct)))
    .RequireAuthorization();

app.MapGet("/api/strategy/validation", async (
    RacStrategyService strategies, CancellationToken ct) =>
    Results.Ok(await strategies.ValidationAsync(ct)))
    .RequireAuthorization();

app.MapGet("/api/strategy/backtest/{symbol}", async (
    string symbol, RacStrategyService strategies, CancellationToken ct) =>
{
    if (!RacMarketSymbols.IsSupported(symbol))
        return Results.BadRequest(new { error = "Par nÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o monitorado pelo RAC." });
    return Results.Ok(await strategies.BacktestAsync(symbol, ct));
}).RequireAuthorization();

app.MapGet("/api/paper/status", async (RacPaperTradingService paper, CancellationToken ct) =>
    Results.Ok(await paper.SnapshotAsync(ct))).RequireAuthorization();

app.MapGet("/api/paper/validation-chain", async (
    IDbContextFactory<RacDbContext> factory, RacValidationChain chain,
    HttpContext http, CancellationToken ct, int take = 40) =>
{
    http.Response.Headers.CacheControl = "no-store";
    take = Math.Clamp(take, 1, 200);
    await using var db = await factory.CreateDbContextAsync(ct);
    var rows = await db.PaperChainDecisions.AsNoTracking()
        .OrderByDescending(x => x.Id).Take(take).ToArrayAsync(ct);
    var total = await db.PaperChainDecisions.AsNoTracking().CountAsync(ct);
    var approved = await db.PaperChainDecisions.AsNoTracking().CountAsync(x => x.Approved, ct);
    var byValidator = await db.PaperChainDecisions.AsNoTracking()
        .Where(x => !x.Approved && x.FirstBlockedBy != null)
        .GroupBy(x => x.FirstBlockedBy!)
        .Select(g => new { validator = g.Key, blocked = g.Count() }).ToArrayAsync(ct);
    return Results.Ok(new
    {
        mode = chain.Options.Enforce ? "ENFORCED" : "SHADOW",
        realOrdersEnabled = false, testnetOrdersEnabled = false,
        opportunities = total, approved, blocked = total - approved, blockedByValidator = byValidator,
        recent = rows.Select(x => new
        {
            x.Symbol, x.CandleClosedUtc, x.RecordedUtc, x.Approved, x.Enforced,
            x.FirstBlockedBy, x.FirstBlockReason,
            results = System.Text.Json.JsonDocument.Parse(x.ResultsJson).RootElement
        })
    });
}).RequireAuthorization();

app.MapPost("/api/paper/start", async (RacPaperTradingService paper,
    ClaimsPrincipal user, CancellationToken ct) =>
    await HandlePortfolioAsync(() => paper.SetRunningAsync(true,
        user.Identity?.Name ?? "operator", ct))).RequireAuthorization("RacOperator");

app.MapPost("/api/paper/pause", async (RacPaperTradingService paper,
    ClaimsPrincipal user, CancellationToken ct) =>
    await HandlePortfolioAsync(() => paper.SetRunningAsync(false,
        user.Identity?.Name ?? "operator", ct))).RequireAuthorization("RacOperator");

app.MapGet("/api/risk/safety-monitoring", async (
    RacSafetyMonitoringService monitor, HttpContext http, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "no-store";
    try { return Results.Ok(await monitor.SnapshotAsync(ct)); }
    catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or
        Microsoft.EntityFrameworkCore.DbUpdateException)
    {
        return Results.Json(new { status = "UNAVAILABLE",
            mode = "READ_ONLY_SAFETY_DIAGNOSTICS", realOrdersEnabled = false,
            error = "SQL monitoring unavailable. No order actions permitted." },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization("RacRiskReviewer");

// Separate from /api/risk/review (legacy simulator). Evidence only:
 // no POST/review/unlock endpoint, and no PAPER state mutation.
app.MapGet("/api/paper/risk-review", async (
    PaperRiskReviewService review, HttpContext http, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "no-store";
    try { return Results.Ok(await review.SnapshotAsync(ct)); }
    catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or
        Microsoft.EntityFrameworkCore.DbUpdateException)
    {
        return Results.Json(new { status = "UNAVAILABLE",
            mode = "READ_ONLY_PAPER_RISK_REVIEW", reviewApproved = false,
            unlockPermitted = false, realOrdersEnabled = false,
            error = "SQL review unavailable; no risk approval." },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization("RacRiskReviewer");

// Records an authenticated human recommendation only; it cannot unlock PAPER or execute orders.
app.MapPost("/api/paper/recovery-decision", async (
    PaperRecoveryDecisionService.Decision decision, ClaimsPrincipal user,
    PaperRecoveryDecisionService service, HttpContext http, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "no-store";
    try
    {
        var receipt = await service.RecordAsync(user, decision, ct);
        return Results.Ok(new { recorded = receipt.Recorded, duplicate = receipt.Duplicate,
            recommendation = decision.Recommendation,
            unlockPermitted = false, paperRunning = false, realOrdersEnabled = false,
            message = receipt.Duplicate
                ? "Recomendacao ja registrada para esta revisao. Nenhuma alteracao operacional foi executada."
                : "Recomendacao registrada para auditoria. Nenhuma alteracao operacional foi executada." });
    }
    catch (UnauthorizedAccessException) { return Results.Forbid(); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
}).RequireAuthorization("RacRiskReviewer");
app.MapGet("/api/paper/monitoring", async (
    RacPaperMonitoringService monitor, CancellationToken ct) =>
    Results.Ok(await monitor.ReportAsync(ct)))
    .RequireAuthorization();

app.MapGet("/api/testnet/execution/status", async (RacTestnetExecutor executor,CancellationToken ct) =>
    Results.Ok(await executor.StatusAsync(ct))).RequireAuthorization("RacOperator");

app.MapPost("/api/testnet/execution/start", async (RacTestnetExecutor executor,CancellationToken ct) =>
    await HandlePortfolioAsync(() => executor.SetEnabledAsync(true,ct)))
    .RequireAuthorization("RacOperator");

app.MapPost("/api/testnet/execution/pause", async (RacTestnetExecutor executor,CancellationToken ct) =>
    await HandlePortfolioAsync(() => executor.SetEnabledAsync(false,ct)))
    .RequireAuthorization("RacOperator");

app.MapPost("/api/testnet/execution/emergency", async (RacTestnetExecutor executor,CancellationToken ct) =>
    await HandlePortfolioAsync(() => executor.EmergencyStopAsync(ct)))
    .RequireAuthorization("RacOperator");

app.MapGet("/api/binance/spot/status", (BinanceSpotCredentialStore store,
    HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new { configured = store.IsConfigured,
        source = "BINANCE_SPOT_REAL", mode = "READ_ONLY",
        realOrdersEnabled = false, note = "Apenas saldos Spot; sem ordens ou transferÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âªncias." });
}).RequireAuthorization("RacWalletOwner");

app.MapGet("/api/binance/spot/balances", async (BinanceSpotAccountClient wallet,
    BinanceSpotCredentialStore store, HttpContext context, CancellationToken ct) =>
{
    context.Response.Headers.CacheControl = "no-store";
    if (!store.IsConfigured)
        return Results.Json(new { error = "Configure uma chave Binance somente leitura no terminal local." },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    try { return Results.Ok(await wallet.GetWalletAsync(ct)); }
    catch (BinanceUnsafePermissionsException)
    {
        return Results.BadRequest(new { error =
            "A chave Binance possui permissÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âµes de movimentaÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o ou nÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o comprovou acesso somente leitura. Desative trading, saques e transferÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âªncias e configure outra chave." });
    }
    catch (BinanceWalletRequestException)
    {
        return Results.Json(new { error =
            "A Binance recusou a consulta da carteira. Verifique a chave, IP permitido e permissÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âµes somente leitura." },
            statusCode: StatusCodes.Status502BadGateway);
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or
        CryptographicException or InvalidOperationException or FormatException or
        System.Text.Json.JsonException)
    {
        return Results.Json(new { error =
            "NÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o foi possÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â­vel consultar a carteira. Verifique a rede e o usuÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¡rio Windows que protege as credenciais." },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization("RacWalletOwner");

app.MapGet("/api/portfolio/history", async (
    ClaimsPrincipal user, RacSpotPortfolioService portfolio, HttpContext context, CancellationToken ct) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(await portfolio.HistoryAsync(
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), ct));
}).RequireAuthorization("RacWalletOwner");

app.MapPost("/api/portfolio/snapshot", async (
    ClaimsPrincipal user, RacSpotPortfolioService portfolio, HttpContext context, CancellationToken ct) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return await HandlePortfolioAsync(() => portfolio.CaptureAsync(
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), ct));
}).RequireAuthorization("RacWalletOwner");

app.MapPost("/api/portfolio/plan", async (
    SpotPlanRequest request, ClaimsPrincipal user,
    RacSpotPortfolioService portfolio, HttpContext context, CancellationToken ct) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return await HandlePortfolioAsync(() => portfolio.SavePlanAsync(
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), request, ct));
}).RequireAuthorization("RacWalletOwner");

app.MapPost("/api/portfolio/cashflows", async (
    SpotContributionRequest request, ClaimsPrincipal user,
    RacSpotPortfolioService portfolio, HttpContext context, CancellationToken ct) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return await HandlePortfolioAsync(() => portfolio.AddCashFlowAsync(
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), request, ct));
}).RequireAuthorization("RacWalletOwner");

app.MapGet("/api/portfolio/activity/history", async (
    ClaimsPrincipal user, RacSpotActivityService history, HttpContext context, CancellationToken ct) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(await history.HistoryAsync(
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), ct));
}).RequireAuthorization("RacWalletOwner");

app.MapPost("/api/portfolio/activity/import", async (
    SpotActivityImportRequest request, ClaimsPrincipal user,
    RacSpotActivityService history, HttpContext context, CancellationToken ct) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return await HandlePortfolioAsync(() => history.ImportAsync(
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), request, ct));
}).RequireAuthorization("RacWalletOwner");

app.MapGet("/api/binance/testnet/ping", async (IHttpClientFactory factory, CancellationToken ct) =>
{
    try
    {
        using var response = await factory.CreateClient("binance").GetAsync("api/v3/ping", ct);
        return Results.Ok(new { connected = response.IsSuccessStatusCode, httpStatus = (int)response.StatusCode,
            mode = "TESTNET_PUBLIC_READ_ONLY", orderPlacementEnabled = false });
    }
    catch (HttpRequestException) { return Results.Json(new { connected = false, reason = "Falha de rede ou DNS" }, statusCode: 503); }
    catch (TaskCanceledException) { return Results.Json(new { connected = false, reason = "Tempo limite" }, statusCode: 503); }
}).RequireAuthorization();

app.MapGet("/api/binance/testnet/symbol/{symbol}", async (string symbol, IHttpClientFactory factory, CancellationToken ct) =>
{
    var allowed = new[] { "BTCUSDT", "ETHUSDT", "SOLUSDT", "BNBUSDT", "XRPUSDT", "ADAUSDT",
        "DOGEUSDT", "LINKUSDT", "AVAXUSDT", "LTCUSDT", "DOTUSDT", "TRXUSDT" };
    if (!allowed.Contains(symbol, StringComparer.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "Par nao autorizado" });
    try
    {
        using var response = await factory.CreateClient("binance")
            .GetAsync($"api/v3/exchangeInfo?symbol={symbol.ToUpperInvariant()}", ct);
        if (!response.IsSuccessStatusCode)
            return Results.Json(new { error = "Falha na consulta de filtros", httpStatus = (int)response.StatusCode }, statusCode: 502);
        var json = await response.Content.ReadAsStringAsync(ct);
        return Results.Content(json, "application/json");
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        return Results.Json(new { error = "Nao foi possivel consultar a Testnet" }, statusCode: 503);
    }
}).RequireAuthorization();

// No routes for real orders, credentials or Testnet order placement.
await app.RunAsync();

static async Task<IResult> HandlePortfolioAsync(Func<Task<object>> operation)
{
    try { return Results.Ok(await operation()); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (InvalidOperationException ex) when (
        ex.Message.StartsWith("Aguarde 45 segundos", StringComparison.Ordinal))
    { return Results.Conflict(new { error = ex.Message }); }
    catch (BinanceUnsafePermissionsException)
    { return Results.BadRequest(new { error = "A chave Binance deve ter permissÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â£o exclusivamente de leitura." }); }
    catch (Exception)
    { return Results.Json(new { error = "Falha ao consultar ou registrar o patrimÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â´nio. Verifique a Binance e o SQL Server." }, statusCode: 503); }
}

static async Task<IResult> HandleControlAsync(Func<Task<RacState>> change)
{
    try { return Results.Ok(await change()); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
}
