# 13.12-14 synthetic research context gate - implemented isolated synthetic increment
Base edf488f; detached Stage13-ContextTwin. User requested Local First Stage13.
Read existing 13 master, RacMacroVintageSnapshot (31.01/02), RebecaNewsEvidence,
ResearchSourceReliability and RacCapitalReinvestmentPlanning. These remain unchanged.
Implementation surface: src/RAC.Application/RacSyntheticMarketContext.cs, no runtime wiring.
Tests in RacSyntheticMarketContextTests.cs: RED (missing type) observed,
then pure contract implemented and targeted GREEN and regressions verified.
Heavy execution used the coordinator-released slot and cache-only restore. No network, real model, DB, actual market, orders.
Contract: only SYNTHETIC_ONLY, bounded explicit asOf; source declarations include ID,
publisher group and kind ON_CHAIN_ACTIVITY/SENTIMENT_SCORE/MACRO_SERIES; literal model digest
for sentiment declaration. Strict canonical IDs and SHA256, bounded source/rows, closed kinds.
Ignore future-unavailable rows before inspecting values, never affect known digest. Require evidence
chronology and max age, source membership, existing ResearchSourceReliability consultation
and declared independent/current. On-chain exactly one metric declaration, no aggregation of
unmatched variables. Sentiment [-1,1] score and uncertainty [0,1], abstain >.25; duplicate exact
row no extra weight; conflicting IDs/reposted payload/same publisher concentration (>half),
fewer than two publisher groups, disagreement range >1 abstain. Digest canonical ordering/time/
decimal. Require declared macro source scope and existing macro Build complete; latest per series
within configured maximum macro age for both availability and reference period closure. All findings withhold numeric context and macro output.
Any result flags false: TradingAuthorized, RecommendationProvided, SourceAuthenticated,
ModelInferenceVerified, RiskChangeAuthorized. Positive is DECLARED_CONTEXT_ONLY, no scientific
approval. Real alternative source, chain schema/licensing, local sentiment inference/quality,
independent evidence, Stage12 linkage and operational homologation remain open.

## Evidence 2026-12-23
- RED PID 34264, restore cache only exit 0; compiler failed on missing RacSyntheticMarketContext.
- GREEN preliminary PID 22624: 20 approved, 0 failures, 0 skipped.
- Review found an old reference period could appear fresh after recent publication.
  Regression PID 24420 reproduced failure; gate now checks both reference closure and release age.
- Final GREEN PID 35876: Release, 21 approved (13 new plus 8 existing focused tests),
  0 failures, 0 skipped; 2 preexisting warnings in unrelated tests.
- The isolated increment is implemented/tested, not operational homologation.
  No real data source, endpoint/worker registration, model invocation, credentials,
  database access, production changes, or order execution performed.
