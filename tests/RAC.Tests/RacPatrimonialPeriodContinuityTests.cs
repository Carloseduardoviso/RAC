using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacPatrimonialCashFlowAudit;

namespace RAC.Tests;

public sealed class RacPatrimonialPeriodContinuityTests
{
    private static readonly DateTimeOffset Start=new(2026,11,1,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Middle=Start.AddMonths(1);
    private static readonly DateTimeOffset End=Start.AddMonths(2);
    private static readonly DateTimeOffset At=End.AddDays(2);
    private const string Owner="fixture-owner";
    private static readonly Account A=new(Owner,"fixture-bank-a","cash-a","BRL");
    private static readonly Account B=new(Owner,"fixture-bank-b","cash-b","BRL");
    private static readonly Account Usd=new(Owner,"fixture-bank-c","cash-c","USD");
    private static readonly string Proof=new('A',64);
    private static RacPatrimonialPeriodContinuity.Request Request()=>new("SYNTHETIC_PAPER",Owner,Start,2,At,[A,B,Usd]);

    private static AccountStatement Statement(Account account,DateTimeOffset month,long opening,long closing,int count)=>
        new(account,"statement-"+month.ToString("yyyyMM")+"-"+account.AccountId,Proof,month,month.AddMonths(1),
            month.AddMonths(1).AddDays(1),opening,closing,count);
    private static Movement Entry(Account account,DateTimeOffset month,string id,MovementKind kind,long amount,int day=0,string? transfer=null)=>
        new(account,id,"line-"+id,Proof,month.AddDays(day),month.AddDays(day).AddHours(1),kind,amount,transfer);
    private static RacPatrimonialPeriodContinuity.MonthInput[] Fixture()=>
    [
        new(Start,[Statement(A,Start,1000,1200,1),Statement(B,Start,500,500,0),Statement(Usd,Start,300,300,0)],
            [Entry(A,Start,"contribution",MovementKind.Contribution,200)]),
        new(Middle,[Statement(A,Middle,1200,1100,1),Statement(B,Middle,500,550,1),Statement(Usd,Middle,300,400,1)],
            [Entry(A,Middle,"expense",MovementKind.Expense,100),Entry(B,Middle,"dividend",MovementKind.Dividend,50),
             Entry(Usd,Middle,"usd-deposit",MovementKind.Contribution,100)])
    ];

    private static void NoAuthority(RacPatrimonialPeriodContinuity.Report r)
    {
        Assert.False(r.TradingAuthorized);Assert.False(r.TransferAuthorized);Assert.False(r.SpendingAuthorized);
        Assert.False(r.CustodyVerified);Assert.False(r.RealBalancesVerified);Assert.False(r.ReturnGuaranteed);
    }

    private static void Refused(RacPatrimonialPeriodContinuity.Report r,string reason)
    {
        Assert.False(r.Reconciled);Assert.Equal("RECONCILIATION_REQUIRED",r.Status);
        Assert.Contains(reason,r.Findings);Assert.Empty(r.Months);Assert.Empty(r.Currencies);Assert.Null(r.EvidenceSha256);
        var json=JsonSerializer.Serialize(r);Assert.DoesNotContain("fixture-bank",json);Assert.DoesNotContain("cash-a",json);
        NoAuthority(r);
    }

    [Fact]
    public void Reconciles_each_account_and_cumulative_cash_by_currency_without_summing_balances_across_months()
    {
        var r=RacPatrimonialPeriodContinuity.Evaluate(Request(),Fixture());
        Assert.True(r.Reconciled);Assert.Equal("CONTIGUOUS_DECLARED_CASH_FLOW",r.Status);
        Assert.Empty(r.Findings);Assert.Equal(2,r.Months.Count);Assert.Equal(Start,r.Months[0].StartUtc);
        Assert.Equal(End,r.Months[1].EndUtc);Assert.All(r.Months,m=>Assert.Matches("^[A-F0-9]{64}$",m.AuditSha256));
        Assert.Equal(2,r.Currencies.Count);
        var brl=Assert.Single(r.Currencies,x=>x.Currency=="BRL");
        Assert.Equal(1500,brl.OpeningMinorUnits);Assert.Equal(1650,brl.ClosingMinorUnits);
        Assert.Equal(200,brl.ContributionsMinorUnits);Assert.Equal(100,brl.ExpensesMinorUnits);
        Assert.Equal(50,brl.DividendsMinorUnits);Assert.Equal(150,brl.NetExternalMinorUnits);
        var usd=Assert.Single(r.Currencies,x=>x.Currency=="USD");
        Assert.Equal(300,usd.OpeningMinorUnits);Assert.Equal(400,usd.ClosingMinorUnits);
        Assert.Equal(100,usd.NetExternalMinorUnits);Assert.Matches("^[A-F0-9]{64}$",r.EvidenceSha256!);
        NoAuthority(r);
        var f=Fixture();var replay=RacPatrimonialPeriodContinuity.Evaluate(Request() with{ExpectedAccounts=[Usd,B,A]},
            [f[1] with{Statements=f[1].Statements.Reverse().ToArray(),Movements=f[1].Movements.Reverse().ToArray()},f[0]]);
        Assert.Equal(JsonSerializer.Serialize(r),JsonSerializer.Serialize(replay));
    }

    [Fact]
    public void Two_individually_reconciled_months_cannot_hide_compensating_native_account_discontinuities()
    {
        var f=Fixture();
        f[1]=f[1] with{Statements=[Statement(A,Middle,1300,1200,1),Statement(B,Middle,400,450,1),
            Statement(Usd,Middle,300,400,1)]};
        var independent=Evaluate(new(Owner,Middle,End,At,[A,B,Usd]),f[1].Statements,f[1].Movements);
        Assert.True(independent.Reconciled);
        Assert.Equal(1700,Assert.Single(independent.Currencies,x=>x.Currency=="BRL").OpeningMinorUnits);
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),f),"ACCOUNT_CONTINUITY_MISMATCH");
    }

    [Fact]
    public void Missing_duplicate_or_out_of_range_month_never_publishes_partial_financial_values()
    {
        var f=Fixture();
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),[f[0]]),"MONTH_PARTITION_MISMATCH");
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),[f[0],f[0]]),"MONTH_PARTITION_MISMATCH");
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),[f[0],f[1] with{StartUtc=End}]),"MONTH_PARTITION_MISMATCH");
    }

    [Fact]
    public void Failed_underlying_audit_suppresses_every_month_and_total_including_matching_month()
    {
        var f=Fixture();
        f[1]=f[1] with{Statements=f[1].Statements.Where(x=>x.Account!=Usd).ToArray()};
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),f),"MONTH_RECONCILIATION_REQUIRED");
    }

    [Theory]
    [InlineData("EVIDENCE_ID_REUSED")]
    [InlineData("SOURCE_LINE_REUSED")]
    public void Cross_period_duplicate_reference_rejected_even_when_each_month_reconciles(string expected)
    {
        var f=Fixture();var movement=f[1].Movements[0];
        movement=expected=="EVIDENCE_ID_REUSED"?movement with{EvidenceId=f[0].Movements[0].EvidenceId}:
            movement with{SourceLineId=f[0].Movements[0].SourceLineId};
        f[1]=f[1] with{Movements=[movement,f[1].Movements[1],f[1].Movements[2]]};
        Assert.True(Evaluate(new(Owner,Middle,End,At,[A,B,Usd]),f[1].Statements,f[1].Movements).Reconciled);
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),f),expected);
    }

    [Fact]
    public void Future_evidence_excluded_and_within_month_exact_duplicates_are_idempotent()
    {
        var f=Fixture();var initial=RacPatrimonialPeriodContinuity.Evaluate(Request(),f);
        var m=f[1].Movements[0] with{EvidenceId="private-future",AvailableUtc=At.AddTicks(1)};
        f[1]=f[1] with{Movements=[..f[1].Movements,f[1].Movements[0],m],
            Statements=[..f[1].Statements,f[1].Statements[0]]};
        var result=RacPatrimonialPeriodContinuity.Evaluate(Request(),f);
        Assert.Equal(JsonSerializer.Serialize(initial),JsonSerializer.Serialize(result));
        f[1]=f[1] with{Movements=[..Fixture()[1].Movements,m with{AvailableUtc=At}]};
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),f),"MONTH_RECONCILIATION_REQUIRED");
    }

    [Fact]
    public void Reused_transfer_identity_across_two_individually_valid_months_is_rejected()
    {
        var f=Fixture();
        f[0]=new(Start,[Statement(A,Start,1000,900,1),Statement(B,Start,500,600,1),Statement(Usd,Start,300,300,0)],
            [Entry(A,Start,"out-1",MovementKind.TransferOut,100,0,"same-transfer"),Entry(B,Start,"in-1",MovementKind.TransferIn,100,1,"same-transfer")]);
        f[1]=new(Middle,[Statement(A,Middle,900,800,1),Statement(B,Middle,600,700,1),Statement(Usd,Middle,300,300,0)],
            [Entry(A,Middle,"out-2",MovementKind.TransferOut,100,0,"same-transfer"),Entry(B,Middle,"in-2",MovementKind.TransferIn,100,1,"same-transfer")]);
        Assert.True(Evaluate(new(Owner,Start,Middle,At,[A,B,Usd]),f[0].Statements,f[0].Movements).Reconciled);
        Assert.True(Evaluate(new(Owner,Middle,End,At,[A,B,Usd]),f[1].Statements,f[1].Movements).Reconciled);
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),f),"TRANSFER_ID_REUSED");
        f[1]=f[1] with{Movements=f[1].Movements.Select(m=>m with{TransferId="other-transfer"}).ToArray()};
        var valid=RacPatrimonialPeriodContinuity.Evaluate(Request(),f);
        Assert.True(valid.Reconciled);
        var brl=Assert.Single(valid.Currencies,x=>x.Currency=="BRL");Assert.Equal(200,brl.InternalTransferredMinorUnits);
        Assert.Equal(0,brl.NetExternalMinorUnits);
    }

    [Fact]
    public void Transfer_in_transit_across_month_boundary_remains_blocked_not_invented()
    {
        var f=Fixture();
        f[0]=new(Start,[Statement(A,Start,1000,900,1),Statement(B,Start,500,500,0),Statement(Usd,Start,300,300,0)],
            [Entry(A,Start,"out-1",MovementKind.TransferOut,100,0,"cross-month")]);
        f[1]=new(Middle,[Statement(A,Middle,900,900,0),Statement(B,Middle,500,600,1),Statement(Usd,Middle,300,300,0)],
            [Entry(B,Middle,"in-1",MovementKind.TransferIn,100,0,"cross-month")]);
        Refused(RacPatrimonialPeriodContinuity.Evaluate(Request(),f),"MONTH_RECONCILIATION_REQUIRED");
    }

    [Fact]
    public void Twelve_month_horizon_preserves_exact_stock_and_flow_totals_and_canonical_utc_partition()
    {
        var offset=TimeSpan.FromHours(-4);
        var slots=Enumerable.Range(0,12).Select(i=>
        {
            var month=Start.AddMonths(i);
            return new RacPatrimonialPeriodContinuity.MonthInput(month.ToOffset(offset),
                [Statement(A,month,1000+i*100,1100+i*100,1)],
                [Entry(A,month,"annual-"+i,MovementKind.Contribution,100)]);
        }).ToArray();
        var req=Request() with{Months=12,StartUtc=Start.ToOffset(offset),EvaluatedUtc=Start.AddMonths(12).AddDays(2),
            ExpectedAccounts=[A]};
        var r=RacPatrimonialPeriodContinuity.Evaluate(req,slots);
        Assert.True(r.Reconciled);Assert.Equal(12,r.Months.Count);
        Assert.Equal(Start,r.StartUtc);Assert.Equal(Start.AddMonths(12),r.EndUtc);
        var row=Assert.Single(r.Currencies);Assert.Equal("BRL",row.Currency);
        Assert.Equal(1000,row.OpeningMinorUnits);Assert.Equal(2200,row.ClosingMinorUnits);
        Assert.Equal(1200,row.ContributionsMinorUnits);Assert.Equal(1200,row.NetExternalMinorUnits);
        NoAuthority(r);
    }

    [Fact]
    public void Foreign_scope_even_future_and_malformed_request_fail_without_details()
    {
        var f=Fixture();var hidden=f[0].Movements[0] with
            {Account=A with{OwnerId="PRIVATE_FOREIGN"},AvailableUtc=At.AddDays(1)};
        f[0]=f[0] with{Movements=[..f[0].Movements,hidden]};
        var ex=Assert.Throws<ArgumentException>(()=>RacPatrimonialPeriodContinuity.Evaluate(Request(),f));
        Assert.DoesNotContain("PRIVATE_",ex.Message);
        foreach(var r in new[]{Request() with{Mode="LIVE"},Request() with{Months=1},Request() with{Months=13},
            Request() with{StartUtc=Start.AddTicks(1)},Request() with{EvaluatedUtc=End.AddTicks(-1)},
            Request() with{ExpectedAccounts=[A,A]},Request() with{ExpectedAccounts=[A with{OwnerId="PRIVATE_FOREIGN"}]}})
            Assert.Throws<ArgumentException>(()=>RacPatrimonialPeriodContinuity.Evaluate(r,Fixture()));
    }
}