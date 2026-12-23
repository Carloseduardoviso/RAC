# Stage 13.04–06: owner-only persisted knowledge preflight (TDD plan)
Base 963f135. No runtime registration, endpoint, schema modification, model call, real data, external access or operational database.

## Evidence from the source audit
- Collective memory references knowledge ID or quantitative execution ID; no owner/department ACL, vector or rights metadata.
- ResearchKnowledge holds DOI and title-derived evidence (not full-text abstract); ResearchLicenseStore persists a digest of [URL, contentVersion], not source bytes, rights confirmation or a signed license.
- RacCollectiveMemoryReviewRecord is a recorded opinion, not independently authenticated reviewer evidence. Existing authorization inspection explicitly refuses research sharing.
- Brain registry rechecks active owner and RacSession, but registry membership is not research-document access.
- No embedding schema. Never retrofit vector data into ResearchKnowledge.Evidence, agent text, or Brain registry receipt.
- Proposed future schema (separate review): explicit authorized scope grants and immutable source custody/rights/reviewer/model receipts, exact content/source digest, model digest + dimensions, finite normalized vector, source validity, retention and revocation, SQL constraints/FKs/unique receipt and append-only controls. Must establish independent authentication and legal right to embed before acceptance. No migration here.

## Contract under test
Internal RacPersistedKnowledgePreflight(IDbContextFactory<RacDbContext>). InspectAsync(ClaimsPrincipal authenticatedOwner, Guid memoryId, CancellationToken) requires an already authenticated owner supplied by the existing authenticated boundary. Principal is not itself cryptographic proof; reuse RacBrainDepartmentGraphReader.RequirePrincipal and RequireActiveOwnerAsync before source lookup and immediately before commit inside Serializable transaction. Read only metadata via AsNoTracking; fixed exact memory ID, no caller-supplied scope/document/vector. Reuse RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync and history reader/evaluator with bound counts; require persisted source and exact temporal consistency. Only review recording state and license metadata state, no raw contents, URLs, DOI, identity/session, source hashes, vector or review identifiers. Missing/invalid source returns unavailable; no catch-all swallowing authorization/cancellation.

Result SourceKind, RecordedReviewState, LicenseMetadataState, Blockers, CanPersistEmbedding=false, ScopeVerified=false, LicenseVerified=false, ReviewerIdentityVerified=false, CanRetrieve=false, TradingAuthorized=false. Mandatory blockers SCOPE_ACL_REQUIRED, ABSTRACT_RIGHTS_REQUIRED, AUTHENTICATED_REVIEW_REQUIRED, EMBEDDING_RECEIPT_REQUIRED. Knowledge source: bounded 16 license rows (fetch 17 to detect overflow), exact DOI casing, require nonfuture observations <=30d, canonical SHA256 of serialized URL/version matches stored digest; candidate CC0 URI only means structurally declared license metadata, never accepted rights (ResearchAbstractUsagePolicy.Evaluate(url,false)). Conflicting or expired rows fail closed. Quantitative execution has no abstract license evidence; never claim rights. No public endpoint or DI registration at this increment.

## Test-first checks
1. Existing source, CC0 metadata, unanimous recorded council = declared-only blockers remain; no embedded/quoted secret markers in output; no changes.
2. Unknown/missing source and no license -> explicit unavailable states.
3. Incorrect principal, wrong session/role, disabled user, expired/revoked session -> unauthorized before evidence queries.
4. Future/stale/tampered/conflicting license row -> metadata rejected; no rights inferred.
5. Dissent/pending council -> no candidate readiness; no authority.
6. Pre-cancelled token -> cancellation and no data mutation.
7. Exact synthetic LocalDB GUID-named catalog only; migrations on disposable database solely fixture setup; no live SQL, no credentials or private text. Windows test should not silently bypass proof; run in local Windows environment. RED expected missing class. GREEN filter isolated plus existing council/provenance/graph regressions serial when granted heavy slot. Review query counts and SQL scope. No master change until validation.

## Isolated validation (Windows RDC, base 963f135)
- Cache-only restore exited 0; RED compile PID 31184 failed as expected with CS0246 for absent implementation.
- Initial GREEN PID 21636 failed solely on projection-observation assertion; exact reproduction PID 36544 (1/1 failed) showed interceptor omitted actual EF schema [rac]. Corrected test matcher to schema-qualified tables, no production relaxation.
- Final GREEN PID 17760: Release, 32 passed, zero failures/skipped (9 new plus 23 regressions). 38.66 s test execution, 55.83 s process; fresh CPU 25/69%, RAM >=8.5 GiB, one other logical dotnet job, max two build hosts and serial test assemblies.
- Added command interceptor regression: confirms both actual provenance SELECTs and rejects selecting Evidence, ResultJson, ParametersJson without logging SQL or data. Existing provenance reader now projects only fields in existing metadata result.
- Unique synthetic LocalDB fixture catalogs independently verified against SELECT DB_NAME() before cleanup; exact prefix-only catalog inspection returned zero remaining test databases (PID 6908). No production/live SQL or source retrieval.
- Technical increment only: source metadata reconciliation is not custody proof, CC0 declaration is not abstract permission, recorded council is not authenticated review. Neither embeddings nor retrieval can be authorized; no model, financial actions, runtime registration or endpoint added. Full Stage13.04-06 implementation/homologation remains pending.
