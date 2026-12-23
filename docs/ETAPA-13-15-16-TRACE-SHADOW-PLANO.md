# RAC 13.15–16 — deterministic SHADOW trace seam (implemented isolated trace increment)
Base 4fa1622; detached Stage13-HorizonTrace. No operational changes; isolated Release build and tests completed.

## Existing execution paths and scope
- RacPaperTradingService.RunCycleAsync is the operational PAPER fill producer, uses concrete public-price HTTP client, EF DbContext, account Id=1, UtcNow, actual persisted risk/market state and immediate cash credit. Existing PaperExecutionCaptureSqlTests exercises isolated SQL with mocked HTTP; no new SQL or duplication of Stage04.
- PaperTradeHorizonResearch.SimulateSlice is existing pure closed-candle SHADOW simulator, initial 100 USDT, fixed horizons/costs/entry gates, no order/DB. It returns aggregate and optional exit intents, not actual/modeled fill rows. ResearchExperimentReplay similarly returns aggregates. No settlement contract, BRL conversion, operational fills, or new strategy selection.
- Prior RacSyntheticPortfolioBenchmark is BRL declared ledger with cent-rounded fees. Neither its currency nor settlement nor fee assumptions match this SHADOW engine. Do not force integration or infer fills from summary.

## Implemented additive seam
- Preserve exact SimulateSlice signature, Slice record and equality, and all aggregate semantics. Extract body into single private core with optional internal TraceFill collector and optional final cash result, wrapper TraceSlice exposes only synthetic/declared modeled trace. No second simulation logic, no changing strategy/risk/fees/market assumptions, no selection or ranking.
- TraceReport: Summary (original Slice), Currency=USDT, InitialCashUsdt=100, nullable FinalCashUsdt (null when blocked), read-only Fills. Flags PaperModified, OrderPlacementEnabled, PromotionAllowed, ActualFillsVerified, SettlementVerified false. No wire-up, service, persistence, source retrieval or external data.
- TraceFill sequence/side/symbol/candle index, open and close timestamps, ExecutionPhase (OPEN/CLOSE/INTRABAR_UNKNOWN), nullable ExecutionUtc; stop cannot know exact intrabar event time, label interval and null, never assign imaginary tick. SignalClosedUtc from actual prior closed signal on buy. Reason ATR_STOP, HORIZON_EXIT, FINAL_LIQUIDATION, BUY signal. No buy observed before its prior closed candle. Stress model uses full candle range/volume only for hypothetical execution, not signal; modeled price phase is not authenticated event time.
- Capture existing buy branch values and existing PaperExecutionAudit.BuyAll or PaperLiquidityStressAudit.Assess result; exact cash before/after, qty, reference quote, adjusted quote, modeled fee and extra stress haircut. Exit captures existing SellAll result before stress haircut and final actual cash credit; haircut = before haircut proceeds minus after haircut proceeds. Do not recompute ledger independently or round away real decimal behavior. No liquidity guarantee or settlement claim. All exits close modeled quantity. Exact cash chain and rounded aggregate return, toleranced decimal identity check for qty multiplication only.
- No caller-provided external fill stream, no unbounded processing: existing 2000 candle limit, at most two trace events per candle plus final liquidation; readonly result. Preserve existing NO_TRADE and BLOCKED aggregate/status semantics and no fabricated rows/final cash.

## Test-first verification
PaperTradeHorizonTraceTests.cs — four parameterized cases (1x/2x costs, normal/partial/full stress) with deterministic alternating +0.3/-0.2 fictional prices, fixed 5-min horizon, >0 trades required, exact original aggregate equality, deterministic trace and cash chain, bounded time and fees. Forced candle 35 low stop with unresolved intrabar exact time; NO_TRADE/zero volume; malformed gap blocked (7 cases). No test claims strategy quality or independent acceptance.
- Fresh RED only after coordinator slot: build expected missing TraceReport/TraceFill/TraceSlice, no product before RED.
- GREEN target trace, horizon, fixed holdout, cost/liquidity audit tests; cache-only restore, resource guard, serial -m2. No DB/provider or network tests.
- Follow-up review: aggregate comparisons across fixed existing parameter labels are descriptive only; no BRL benchmark integration without independently specified currency/settlement/custody rules.

## Acceptance limits
Real digital twin and champion/challenger scientific validation, actual market liquidity and settlement, source licensing/authenticity, operational PAPER equivalence and adoption remain unverified. This seam adds visibility into actual existing pure SHADOW execution arithmetic only. No financial recommendations or actions.

## Evidence 2026-12-23
- RED PID 21924: CPU 31/37%, RAM 9.15/9.15 GiB, cache-only restore exit 0; expected 2 CS0426 errors (missing TraceReport).
- GREEN PID 19688: 30 approved, no failures or skips, 7 new and 23 focused regression tests.
- Review added canonical UTC trace for equivalent offset timestamps and fixed test analyzer warning. PID 20636 expected one test failure (offset -04:00 instead of UTC).
- Final GREEN PID 11216: CPU 32/34%, RAM 8.56/8.55 GiB; Release build, 31 approved (8 new + 23 existing focused), no failures, skips or new warnings.
- Synthetic nonzero modeled trades, original aggregate equal, cash chain/costs reconciled, 1x/2x and partial/full stress paths, no fictitious exact stop time, no trade/zero volume/gap fail closed. Offset-equivalent timestamps canonical UTC.
- Production, runtime DB, external network/market inputs, account operations, actual execution and financial advice not used. All authority flags false. No real strategy or independent operational validation.
