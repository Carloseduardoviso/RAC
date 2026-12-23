using RAC.Application;
using RAC.Domain;

namespace RAC.Tests;

public sealed class PaperTradeHorizonTraceTests
{
    private static readonly DateTimeOffset Start=new(2027,1,1,0,0,0,TimeSpan.Zero);
    private static MarketCandlePoint[] Bars(decimal volume=10000m,bool stop=false)
    {
        var rows=new List<MarketCandlePoint>();
        decimal previous=100m;
        for(int i=0;i<65;i++)
        {
            var t=Start.AddMinutes(i);
            var close=previous+(i%2==0?.3m:-.2m);
            var low=Math.Min(previous,close)-.1m;
            if(stop&&i==35)low=95m;
            rows.Add(new("BTCUSDT",t,t.AddMinutes(1).AddMilliseconds(-1),previous,
                Math.Max(previous,close)+.1m,low,close,volume,volume*previous,100));
            previous=close;
        }
        return rows.ToArray();
    }

    private static void Safe(PaperTradeHorizonResearch.TraceReport r)
    {
        Assert.Equal("USDT",r.Currency);
        Assert.Equal(100m,r.InitialCashUsdt);
        Assert.False(r.OrderPlacementEnabled);
        Assert.False(r.PromotionAllowed);
        Assert.False(r.PaperModified);
        Assert.False(r.ActualFillsVerified);
        Assert.False(r.SettlementVerified);
    }

    private static void Reconciled(PaperTradeHorizonResearch.TraceReport r, MarketCandlePoint[] bars)
    {
        Assert.Equal("COMPLETE",r.Summary.Status); Safe(r);
        Assert.True(r.Summary.CompletedTrades>0);
        Assert.Equal(r.Summary.CompletedTrades*2,r.Fills.Count);
        Assert.Equal(r.Summary.CompletedTrades,r.Fills.Count(x=>x.Side=="SELL"));
        decimal cash=r.InitialCashUsdt;
        PaperTradeHorizonResearch.TraceFill? entry=null;
        int sequence=0;
        foreach(var f in r.Fills)
        {
            Assert.Equal(++sequence,f.Sequence);
            Assert.Equal("BTCUSDT",f.Symbol);
            Assert.Equal(cash,f.CashBeforeUsdt);
            Assert.True(f.Quantity>0m);
            Assert.True(f.ReferenceQuoteUsdt>0m);
            Assert.True(f.ExecutionQuoteUsdt>0m);
            Assert.True(f.FeeUsdt>=0m);
            Assert.True(f.ExtraStressHaircutUsdt>=0m);
            Assert.InRange(f.CashAfterUsdt,0m,decimal.MaxValue);
            Assert.Equal(bars[f.CandleIndex].OpenUtc,f.CandleOpenUtc);
            Assert.Equal(bars[f.CandleIndex].CloseUtc,f.CandleCloseUtc);
            if(f.ExecutionPhase=="INTRABAR_UNKNOWN")Assert.Null(f.ExecutionUtc);
            else Assert.Equal(f.ExecutionPhase=="OPEN"?f.CandleOpenUtc:f.CandleCloseUtc,f.ExecutionUtc);
            if(f.Side=="BUY")
            {
                Assert.Null(entry); entry=f;
                Assert.Equal("OPEN",f.ExecutionPhase);
                Assert.Equal(bars[f.CandleIndex-1].CloseUtc,f.SignalClosedUtc);
                Assert.True(f.SignalClosedUtc<f.CandleOpenUtc);
                Assert.Equal(0m,f.ExtraStressHaircutUsdt);
                Assert.True(f.ExecutionQuoteUsdt>=f.ReferenceQuoteUsdt);
                Assert.InRange(Math.Abs((f.CashBeforeUsdt-f.CashAfterUsdt)-
                    (f.Quantity*f.ExecutionQuoteUsdt+f.FeeUsdt)),0m,.00000000000000000001m);
            }
            else
            {
                Assert.NotNull(entry);
                Assert.Equal(entry!.Quantity,f.Quantity);
                Assert.True(f.CandleIndex>=entry.CandleIndex);
                Assert.True(f.ExecutionQuoteUsdt<=f.ReferenceQuoteUsdt);
                Assert.InRange(Math.Abs((f.CashAfterUsdt-f.CashBeforeUsdt)-
                    (f.Quantity*f.ExecutionQuoteUsdt-f.FeeUsdt-f.ExtraStressHaircutUsdt)),0m,.00000000000000000001m);
                entry=null;
            }
            cash=f.CashAfterUsdt;
        }
        Assert.Null(entry);
        Assert.Equal(cash,r.FinalCashUsdt);
        Assert.Equal(r.Summary.ReturnPct,Math.Round((cash/100m-1m)*100m,4));
    }

    [Theory]
    [InlineData(1,false,10000)]
    [InlineData(2,false,10000)]
    [InlineData(1,true,200)]
    [InlineData(2,true,10000)]
    public void Trace_preserves_existing_engine_summary_and_reconciles_modeled_cash(int multiplier,bool stress,int volume)
    {
        var bars=Bars(volume);
        var expected=PaperTradeHorizonResearch.SimulateSlice("BTCUSDT",bars,5,multiplier,"BASELINE",stress);
        var r=PaperTradeHorizonResearch.TraceSlice("BTCUSDT",bars,5,multiplier,"BASELINE",stress);
        Assert.Equal(expected,r.Summary);
        Reconciled(r,bars);
        var repeated=PaperTradeHorizonResearch.TraceSlice("BTCUSDT",bars,5,multiplier,"BASELINE",stress);
        Assert.Equal(r.Fills.ToArray(),repeated.Fills.ToArray());
        Assert.Equal(r.FinalCashUsdt,repeated.FinalCashUsdt);
        if(stress)
        {
            Assert.Contains(r.Fills,f=>f.Side=="SELL"&&f.ExtraStressHaircutUsdt>0m);
            if(volume==200)Assert.True(r.Summary.PartialEntryFills>0);
        }
    }

    [Fact]
    public void Trace_timestamps_are_canonical_utc_for_offset_equivalent_candles()
    {
        var bars=Bars();
        var shifted=bars.Select(b=>b with { OpenUtc=b.OpenUtc.ToOffset(TimeSpan.FromHours(-4)),
            CloseUtc=b.CloseUtc.ToOffset(TimeSpan.FromHours(-4)) }).ToArray();
        var original=PaperTradeHorizonResearch.TraceSlice("BTCUSDT",bars,5);
        var offset=PaperTradeHorizonResearch.TraceSlice("BTCUSDT",shifted,5);
        Assert.Equal(original.Summary,offset.Summary);
        Assert.Equal(original.Fills.ToArray(),offset.Fills.ToArray());
        Assert.All(offset.Fills,f=>{
            Assert.Equal(TimeSpan.Zero,f.CandleOpenUtc.Offset);
            Assert.Equal(TimeSpan.Zero,f.CandleCloseUtc.Offset);
            if(f.ExecutionUtc.HasValue)Assert.Equal(TimeSpan.Zero,f.ExecutionUtc.Value.Offset);
            if(f.SignalClosedUtc.HasValue)Assert.Equal(TimeSpan.Zero,f.SignalClosedUtc.Value.Offset);
        });
        Reconciled(offset,bars);
    }

    [Fact]
    public void Stop_trace_preserves_candle_interval_without_inventing_intrabar_timestamp()
    {
        var bars=Bars(stop:true);
        var r=PaperTradeHorizonResearch.TraceSlice("BTCUSDT",bars,5);
        Reconciled(r,bars);
        Assert.Equal(PaperTradeHorizonResearch.SimulateSlice("BTCUSDT",bars,5),r.Summary);
        var stop=Assert.Single(r.Fills,f=>f.Reason=="ATR_STOP"&&f.CandleIndex==35);
        Assert.Equal("INTRABAR_UNKNOWN",stop.ExecutionPhase);
        Assert.Null(stop.ExecutionUtc);
        Assert.True(r.Summary.AtrStopExits>0);
    }

    [Fact]
    public void No_trade_and_zero_liquidity_do_not_fabricate_cash_events()
    {
        var inactive=PaperTradeHorizonResearch.TraceSlice("BTCUSDT",Bars(),5,1m,"NO_TRADE");
        var zero=PaperTradeHorizonResearch.TraceSlice("BTCUSDT",Bars(0m),5,1m,"BASELINE",true);
        foreach(var r in new[]{inactive,zero})
        {
            Safe(r);Assert.Equal("COMPLETE",r.Summary.Status);
            Assert.Empty(r.Fills);Assert.Equal(100m,r.FinalCashUsdt);
            Assert.Equal(0m,r.Summary.ReturnPct);
        }
        Assert.True(zero.Summary.LiquidityBlockedEntries>0);
    }

    [Fact]
    public void Invalid_candle_sequence_has_no_trace_or_final_cash()
    {
        var bars=Bars();var gap=bars.Where((_,i)=>i!=40).ToArray();
        var r=PaperTradeHorizonResearch.TraceSlice("BTCUSDT",gap,5);
        Safe(r);Assert.Equal("BLOCKED",r.Summary.Status);
        Assert.Empty(r.Fills);Assert.Null(r.FinalCashUsdt);
    }
}
