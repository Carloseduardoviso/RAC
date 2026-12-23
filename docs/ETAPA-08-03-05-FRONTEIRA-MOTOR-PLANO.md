# RAC 08.03/08.05 — accepted research engine namespace boundary
Implemented isolated validation; detached Stage08-ResearchEngineBoundary base 423754c. Release build and focused tests executed; no operational changes.

## 08.01–15 mapping at 423754c
- 08.01 ETAPA-08-01-CATALOGO-EXPERIMENTOS: planned catalog, 21 targeted tests, 288 legacy /480 expanded identities. No executed evidence.
- 08.02–04 quantitative memory (2880 synthetic results, idempotency/recovery), engine/catalog, manifest V2 result digest. Isolated SQL proofs, not independent authenticity or current operational deployment.
- 08.05 historical archive replay 144/144 matching stored executions via dedicated research DB read-only; no independent prospective approval.
- 08.06–07 exact official V1/V2 window and consultative gates, 42 focused tests. No artificial shortened profitability window.
- 08.08 negative outcomes retained; no qualified economic evidence. 08.09 diagnostic hypothesis backlog 17 focused tests, no parameter promotion.
- 08.10 separate V2 freeze and identity verified, 08.11 collector recovery/future independent evidence scheduling, 08.12 consultative human evidence binding; 08.13 profitability/independent evidence still pending. 08.14–15 technical consultation/Ana safe refusal verified with 0/12 independent evidence at original checkpoint, PAPER stopped due no qualified strategy (18 targeted tests). These historical docs are evidence scope only, not new runtime status.
- 16.01–02 Stage16-CounterfactualLab separate pending test plan integrates pure SHADOW trace/resampling. It is not ResearchExperimentReplay REPLAY_V1 and cannot substitute historical or prospective records or enter the existing release gate.

## Concrete provenance/versioning gap
ResearchEngineCatalog only registers REPLAY_V1. ResearchExperimentExecutionIdentity.Create intentionally supports arbitrary syntactically valid namespace to preserve stable distinct identities (tests explicitly check REPLAY_V2), not authority. ResearchExecutionManifest.Create requires known registered engine, but ResearchQuantitativeExecutionStore.SaveAsync currently only calls identity; a caller can supply unsupported formatted engine and reach/create an orphan row, unable to enter complete manifest. Existing GabrielDynamicHistoricalSource supplies Current.Id correctly, so no claim actual corruption or exploit.
RacCollectiveQuantitativeIdentity.Verify currently checks matching digest and declared engine format, not resolver; a rehashed unsupported engine can pass identity/structure and RacCollectiveEvidenceInspection may label STRUCTURE_VALID. Actual RacCollectiveQuantitativeReplay/PublicReplay already reject non-current engine before replay, so no claim of independent approval or financial authority. P2 provenance consistency gap and unsupported results at memory handoff.

## Implemented test-first change
- New tests ResearchEngineBoundaryTests.cs. ForbiddenFactory throws/counts before any DbContext construction; unsupported REPLAY_V2/SHADOW_TRACE_V1/SYNTHETIC_COUNTERFACTUAL_V1 must fail ArgumentException and zero factory calls; known REPLAY_V1 must hit factory once (no write). Existing general identity function stays unchanged.
- Rehashed unsupported engine record must fail collective identity and structural result checks; registered current identity/range checks still pass, replay on empty archive remains false. No source authenticity/promotion implication.
- After RED added ResearchEngineCatalog.Resolve(engineVersion) before store identity/persistence and ResearchEngineCatalog.Resolve(record.EngineVersion) inside existing structural verifier's try/catch. Preserve identity generation namespace, existing stored rows, manifests/replay versions, schema, authorization, and all existing historical evidence. Never convert/migrate/delete existing records. No database or network test; targeted filters for new pure tests, ResearchEngineCatalog, identity and structural tests. No live SQL or financial action.
- Future engine integration requires separately cataloged version, actual replay semantics/trace schema and evidence; no auto-registration of the synthetic counterfactual laboratory.

Current scope does not settle 08.13 prospective profitability or operational homologation. No external data, DB, credentials, model, orders, deployment, or push.

## Evidence 2026-12-23
- RED PID 20096: cache-only restore exit 0; CPU 8/4%, RAM 9.41/9.40 GiB. 5 expected failures and 2 approved. Unsupported 3 engine namespaces reached ForbiddenFactory and 2 unsupported recomputed collective identities were accepted; no actual DbContext constructed.
- Added catalog resolver guards to store and collective structural identity validator. Existing namespace identity generation, registered engine behavior, persisted records and manifest logic remain unchanged.
- GREEN PID 32016: Release, CPU 31/7%, RAM 8.78/8.75 GiB, 38 approved (7 new +31 focused existing), 0 failures or skipped. Existing unrelated compiler/analyzer warnings only. Git diff check approved.
- No live database, credentials, market, network, order, deployment, migration or independent prospective evidence produced. This guard does not establish source authenticity or economic acceptance.
