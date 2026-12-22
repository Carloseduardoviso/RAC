using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacPaperCapitalReinvestmentReaderSqlTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    private static PaperAccount Account() => new()
    {
        Id = 1, CashBrl = 101.78m, TotalContributionsBrl = 100m, LastEquityBrl = 101.78m,
        DailyStartEquityBrl = 100m, PeakEquityBrl = 101.78m, UpdatedUtc = Now
    };

    private static PaperFill[] Fills() =>
    [
        new() { Symbol = "BTCUSDT", Side = "BUY", Reason = "synthetic", Quantity = 1m,
            PriceBrl = 10m, FeeBrl = .10m, ExecutedUtc = Now.AddMinutes(-3), SignalClosedUtc = Now.AddMinutes(-4) },
        new() { Symbol = "BTCUSDT", Side = "SELL", Reason = "synthetic", Quantity = 1m,
            PriceBrl = 12m, FeeBrl = .12m, RealizedPnlBrl = 1.78m, ExecutedUtc = Now.AddMinutes(-1),
            SignalClosedUtc = Now.AddMinutes(-2) }
    ];

    private static RacPaperCapitalReinvestmentReader.Declaration Declaration() => new(
        new RacTreasuryAccount("paper", "paper-account-1", "BRL", 101.78m, 101.78m, Now), [],
        true, 100m, 0m);

    [Fact]
    public async Task Persisted_ledger_is_reconciled_without_fabricating_statement_or_mutating_account()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(Account(), Fills());
        await using var db = f.CreateDbContext();
        var original = await db.PaperAccounts.AsNoTracking().SingleAsync();
        var report = await f.Reader().ReadAsync(Now, Fresh, null, default);
        Assert.Equal("PAPER", report.Mode);
        Assert.Equal("BRL", report.Currency);
        Assert.Equal("TREASURY_EVIDENCE_REQUIRED", report.Status);
        Assert.Equal(1.78m, report.Ledger!.RealizedNetPnlBrl);
        Assert.Equal(2, report.Ledger.FillCount);
        Assert.Equal(101.78m, report.CashBrl);
        Assert.Equal(100m, report.TotalContributionsBrl);
        Assert.Null(report.Planning);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.RiskIncreaseAuthorized);
        Assert.False(report.IndependentReviewAuthenticated);
        var after = await db.PaperAccounts.AsNoTracking().SingleAsync();
        Assert.Equal(original.RowVersion, after.RowVersion);
        Assert.Equal(original.CashBrl, after.CashBrl);
        Assert.Equal(2, await db.PaperFills.CountAsync());
        Assert.Empty(await db.PaperPositions.ToListAsync());
    }

    [Fact]
    public async Task Declared_matching_statement_reuses_motor_but_cannot_approve_risk_or_project()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(Account(), Fills());
        var declaration = Declaration();
        var report = await f.Reader().ReadAsync(Now, Fresh, declaration, default);
        Assert.Equal("RISK_REVIEW_REQUIRED", report.Status);
        Assert.Equal(1.78m, report.Planning!.RealizedNetProfitBrl);
        Assert.Equal(0m, report.Planning.ResearchReinvestmentCeilingBrl);
        Assert.Null(report.Planning.HypotheticalProjection);
        Assert.False(report.Planning.IndependentEvidenceAuthenticated);
        Assert.False(report.TradingAuthorized);
        Assert.NotNull(report.Planning.EvidenceSha256);
        var optOut = await f.Reader().ReadAsync(Now, Fresh, declaration with { OptIn = false }, default);
        Assert.Equal("REINVESTMENT_OPT_OUT", optOut.Status);
        Assert.Equal(0m, optOut.Planning!.ResearchReinvestmentCeilingBrl);
    }

    [Fact]
    public async Task Treasury_scope_mismatch_or_missing_cash_evidence_does_not_become_eligible()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(Account(), Fills());
        var declaration = Declaration();
        var otherAccount = await f.Reader().ReadAsync(Now, Fresh, declaration with
        {
            Treasury = declaration.Treasury with { AccountId = "external-1" }
        }, default);
        Assert.Equal("TREASURY_SCOPE_MISMATCH", otherAccount.Status);
        Assert.Null(otherAccount.Planning);
        var otherCommitment = await f.Reader().ReadAsync(Now, Fresh, declaration with
        {
            Commitments = [new("foreign", "external", "account", "BRL", "pf", 1m, "RESERVE")]
        }, default);
        Assert.Equal("TREASURY_SCOPE_MISMATCH", otherCommitment.Status);
        Assert.Null(otherCommitment.Planning);
        var unmatched = await f.Reader().ReadAsync(Now, Fresh, declaration with
        {
            Treasury = declaration.Treasury with { StatementSettledCash = 100m }
        }, default);
        Assert.Equal("TREASURY_NOT_RECONCILED", unmatched.Status);
        Assert.Equal(0m, unmatched.Planning!.ResearchReinvestmentCeilingBrl);
    }

    [Fact]
    public async Task Risk_lock_is_preserved_and_no_approval_can_be_synthesized()
    {
        if (!OperatingSystem.IsWindows()) return;
        var account = Account();
        account.RiskLocked = true;
        await using var f = await Fixture.CreateAsync(account, Fills());
        var report = await f.Reader().ReadAsync(Now, Fresh, Declaration(), default);
        Assert.True(report.RiskLocked);
        Assert.Equal("RISK_BLOCKED", report.Status);
        Assert.Equal(0m, report.Planning!.ResearchReinvestmentCeilingBrl);
        Assert.False(report.TradingAuthorized);
        await using var db = f.CreateDbContext();
        Assert.True((await db.PaperAccounts.AsNoTracking().SingleAsync()).RiskLocked);
    }

    [Fact]
    public async Task Missing_and_multi_account_ledger_is_never_attributed_to_account_one()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(null, []);
        var missing = await f.Reader().ReadAsync(Now, Fresh, null, default);
        Assert.Equal("PAPER_ACCOUNT_MISSING", missing.Status);
        Assert.Null(missing.CashBrl);
        Assert.Null(missing.Ledger);
        await using var db = f.CreateDbContext();
        var one = Account();
        var two = Account();
        two.Id = 2;
        db.PaperAccounts.AddRange(one, two);
        await db.SaveChangesAsync();
        var ambiguous = await f.Reader().ReadAsync(Now, Fresh, null, default);
        Assert.Equal("PAPER_ACCOUNT_AMBIGUOUS", ambiguous.Status);
        Assert.Null(ambiguous.CashBrl);
        Assert.Null(ambiguous.Ledger);
    }

    [Fact]
    public async Task Stale_future_and_unreconciled_fills_do_not_supply_profit()
    {
        if (!OperatingSystem.IsWindows()) return;
        var account = Account();
        account.UpdatedUtc = Now.AddHours(-1);
        await using var f = await Fixture.CreateAsync(account, Fills());
        var stale = await f.Reader().ReadAsync(Now, Fresh, Declaration(), default);
        Assert.Equal("CAPITAL_EVIDENCE_STALE", stale.Status);
        Assert.Null(stale.CashBrl);
        Assert.Null(stale.Ledger);
        await using var db = f.CreateDbContext();
        var stored = await db.PaperAccounts.SingleAsync();
        stored.UpdatedUtc = Now;
        var exit = await db.PaperFills.SingleAsync(x => x.Side == "SELL");
        exit.ExecutedUtc = Now.AddMinutes(1);
        await db.SaveChangesAsync();
        var future = await f.Reader().ReadAsync(Now, Fresh, Declaration(), default);
        Assert.Equal("LEDGER_NOT_RECONCILED", future.Status);
        Assert.Null(future.Ledger);
        Assert.Null(future.Planning);
        exit.ExecutedUtc = Now.AddMinutes(-1);
        exit.RealizedPnlBrl = 999m;
        await db.SaveChangesAsync();
        var inconsistent = await f.Reader().ReadAsync(Now, Fresh, Declaration(), default);
        Assert.Equal("LEDGER_NOT_RECONCILED", inconsistent.Status);
        Assert.Null(inconsistent.Ledger!.RealizedNetPnlBrl);
        Assert.Null(inconsistent.Planning);
    }

    [Fact]
    public async Task Ledger_limit_overflow_never_returns_truncated_metrics()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(Account(), []);
        await using var db = f.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            WITH digits(n) AS (SELECT n FROM (VALUES(0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) v(n)),
            numbers(n) AS (
                SELECT TOP (20001) CONVERT(int,ROW_NUMBER() OVER(ORDER BY a.n,b.n,c.n,d.n,e.n))
                FROM digits a CROSS JOIN digits b CROSS JOIN digits c CROSS JOIN digits d CROSS JOIN digits e
            )
            INSERT INTO rac.PaperFills
                (Symbol,Side,Reason,Quantity,PriceBrl,FeeBrl,ExecutedUtc,SignalClosedUtc,RealizedPnlBrl)
            SELECT 'BTCUSDT','BUY','synthetic',1,1,0,
                DATEADD(second,n,CONVERT(datetimeoffset,'2026-12-20T00:00:00+00:00')),
                DATEADD(second,n,CONVERT(datetimeoffset,'2026-12-19T00:00:00+00:00')),NULL
            FROM numbers;
            """);
        var report = await f.Reader().ReadAsync(Now, Fresh, Declaration(), default);
        Assert.Equal("LEDGER_READ_LIMIT_EXCEEDED", report.Status);
        Assert.Null(report.Ledger);
        Assert.Null(report.Planning);
        Assert.False(report.TradingAuthorized);
        Assert.Equal(20001, await db.PaperFills.CountAsync());
    }

    private sealed class Fixture : IDbContextFactory<RacDbContext>, IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options =
            new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
                @"Server=(localdb)\MSSQLLocalDB;Database=RAC_STAGE12_REINVESTMENT_TEST_" +
                Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True").Options;
        public RacDbContext CreateDbContext() => new(options);
        public RacPaperCapitalReinvestmentReader Reader() => new(this);
        public static async Task<Fixture> CreateAsync(PaperAccount? account, PaperFill[] fills)
        {
            var f = new Fixture();
            try
            {
                await using var db = f.CreateDbContext();
                await db.Database.EnsureCreatedAsync();
                if (account is not null) db.PaperAccounts.Add(account);
                if (fills.Length > 0) db.PaperFills.AddRange(fills);
                await db.SaveChangesAsync();
                return f;
            }
            catch { await f.DisposeAsync(); throw; }
        }

        public async ValueTask DisposeAsync()
        {
            await using var db = CreateDbContext();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
