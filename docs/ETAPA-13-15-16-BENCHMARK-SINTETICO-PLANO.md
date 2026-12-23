# 13.15-16 synthetic portfolio benchmark - implemented isolated synthetic increment
Base edf488f; detached Stage13-VirtualBenchmark. Separate from context worktree.
Tests in RacSyntheticPortfolioBenchmarkTests.cs; RED verified first, then implemented
RacSyntheticPortfolioBenchmark.cs after coordinator slot release.
Compose existing PaperLedgerAssessment: declared complete FIFO/single-open-symbol paper ledger,
not execution, no order paths. Explicit synthetic frozen plan same start/end, initial BRL
capital, fee rate for all; one champion, at least one challenger, one cash benchmark. Exact
GUID-free canonical roster and plan digest, must freeze strictly before window. Caller cannot
add/remove/rename members or change plan without digest mismatch; all candidates same scope,
no external flows. Bounded 16 members, 2000 fills/member, 10000 total. Window <=366 days.
Availability known by close, exact chronological fill IDs, supported symbols, nonnegative
bounded monetary quantities, fees exactly decimal.Round(qty*price*fee,2,ToEven); BUY immediate
settlement cash debit, SELL net proceeds pending until declared settlement, <=7 days from fill.
Chronological release pending cash before each event, only once both settlement and evidence are available; cannot borrow or spend unsettled/unavailable sale proceeds.
Require existing PaperLedgerAssessment match fills and explicit positions; accept NO_CLOSED_TRADES
only when existing evaluator confirms ledger consistent. Additional exact decimal P&L validation disallows persisted ledger cent tolerance and requires entry evidence by exit. Common market marks unique by symbol,
fresh within one hour and observed/available <=close, all positions marked. Cash benchmark
no trades/positions, preserve no leverage. Equity = settled cash + unsettled sale receivables +
marked long positions, net % vs initial and delta vs common cash benchmark. If any roster
missing/reconciliation/fee/mark issue, withhold entire family. Canonical hash confirmed.
No ranking/winner, promotion, risk/transfer/trading/independent acceptance flags all false;
IndependentFamilyReviewRequired always true, descriptive not statistical test. Existing
RacScientificFamilyProtocol remains independent multiple comparison framework, no contradiction.
Lacks full digital twin market engine, authentic settlement custody, real benchmarks,
scientific significance/multiple family review and operational acceptance.

## Evidence 2026-12-23
- Initial RED attempt PID 22372 stopped before restore on second CPU gate 100%.
- RED PID 16848: CPU 6/9%, RAM 9.35/9.34 GiB; restore cache-only exit 0;
  8 CS0246 errors for missing RacSyntheticPortfolioBenchmark, as expected.
- GREEN PID 23872: Release build, CPU 25/40%, RAM 9.17/9.15 GiB,
  18 approved total (12 new and 6 existing filtered regressions), no failures or skips.
- Review: 3 additional test-first cases check exact realized P&L, entry evidence by exit,
  and unavailable sale proceeds not funding subsequent purchases. All authorization flags false.
- Canonical digest covers admitted declared ledgers and marks; it is not independent custody
  or proof of real financial events. No ranking, strategy validation or recommendations.
- No live model, market data/source, API/Worker registration, SQL, credentials,
  production change, real or Testnet operation. Operational homologation remains pending.
