# 08.16.05-06 / 16.03: University lesson reference access (isolated plan)

Base 3073d01; implementation and isolated verification completed. No operational DB, operational status or authority change.

Existing curriculum, synthetic lab, practice declaration/evidence and competency-gap already have owner API + Web. Brain separately has a persisted owner reference nomination for one exact accepted-for-further-review decision and metadata digest, with source/license/content/sharing deliberately unverified. There is no University route binding that current reference nomination to a registered curriculum/module. This increment adds that scoped read boundary rather than creating another training assessment.

## Contract and safety

- Exact GET only /api/admin/university/lesson-reference?memberId=<canonical>&moduleId=COLLECTIVE_MEMORY_PROVENANCE&decisionId=<lowercase GUID D>&packetDigest=<uppercase SHA256>. Reject raw aliases, percent encoding, duplicates, extras, request body, transfer/content encodings. Bounded target <= 320 and response explicit allowlist; no-store for all mapped outcomes. Existing RacWalletOwner policy, not agent/risk reviewer. No caller role/plan/authority fields.
- For the sole purpose of reference provenance review, require current registered member and that fixed common module in current curriculum; no assertion of suitable lesson contents, no use outside that module. Resolve authoritative plan ID using existing ReadCurrentCurriculumAsync and owner/session checks, inside one Serializable snapshot.
- Reuse nomination store's exact current metadata and reviewer checks, without duplicate implementation, by extracting its common inspection logic into existing-transaction helper. The public University-facing method is read-only and requires a Serializable transaction, exact principal/session and current nomination belonging to the owner. No capture parameter, no store writes, no inner independent transaction; revalidate owner/session before returning. Require registry and nomination migrations. Reject missing/un-nominated/stale/drift/negative/cross-owner/wrong packet as generic 409; malformed 400, auth 401/403, unavailable SQL/schema generic 503.
- Successful status REFERENCE_CANDIDATE_REVIEW_REQUIRED. Only memberId, moduleId, planId, status, referenceNominationVerified=true (existing record and current metadata consistency only), sourceContentVerified=false, independentReviewVerified=false, lessonValidated=false, sharingAuthorized=false, practiceVerified=false, certificationAuthorized=false, activationAuthorized=false, tradingAuthorized=false. No raw decision/memory/reviewer/owner IDs, packet/hash, source content/metadata, title/DOI or timestamps. No source reads beyond currently permitted nomination metadata, no training or source authorization from nomination.
- Actual source-specific permission/licensing/custody, content and independent lesson review remain absent. This route cannot provide validated lessons, retrieval, certificate, practice, promotion, activation or orders. Existing Brain nomination and University APIs unchanged in behavior. Web consumer after scoped API verification.

## Tests prepared

RacUniversityLessonReferenceHttpTests.cs (partial existing Brain nomination fixture) four HTTP tests:
1. Owner preview/un-nominated fails; actual synthetic owner nomination then current curriculum context returns exact safe projection, flags false, no leaked IDs/digest/sentinel, idempotent read with zero assessment/review/order writes.
2. Anonymous, risk reviewer and other authenticated admin denied; fixed module scope, unknown member, raw malformed query, body and wrong packet reject.
3. Revoked reviewer, changed metadata and revoked owner session fail closed, prior nomination remains unchanged.
4. Missing nomination schema 503. Existing fixture now uses ephemeral DataProtection and synthetic second admin; only newly named RAC_BRAIN_NOMINATION_TEST_ GUID DBs when explicitly released for SQL. No build or SQL performed in preparation; only isolated GUID databases during test execution.
After explicit slot: RED expected missing route 404, implement minimum read-only extraction/API, GREEN same tests + Brain nomination and University curriculum regressions (serial SQL only, disposable fixture count zero), review and local commit. No claims of integral stage/homologation.


## Verified isolated implementation (2026-12-23)

- RED PID 29956: cached restore exit 0; Release build succeeded; all four newly added HTTP tests failed with expected missing route HTTP 404, exit 1. Exact fixture count 0 (PID 24496).
- GREEN PID 19428: Release build succeeded, 34/34 HTTP tests passed (4 new and 30 existing Brain nomination, University curriculum and practice evidence regressions); 0 failed, 0 skipped, exit 0, test duration 2m05s. Both resource guards passed. Pre-existing nullable/analyzer warnings only.
- Disposable LocalDB fixture count 0 for each exact prefix RAC_BRAIN_NOMINATION_TEST_, RAC_UNIVERSITY_HTTP_TEST_, RAC_UNIVERSITY_PRACTICE_TEST_ after GREEN (PID 13520). No operational schema changes, external source access, content/lesson creation, certificates, grants, activation or trading.
- Review: explicit owner-only GET and canonical target, same Serializable snapshot, revalidated owner/session, exact existing nomination consistency, no persistence in the new route and bounded projection; pre-existing nomination behavior covered by regression tests. Actual content validation, source permission, independent review, lesson formation and Web integration remain pending; no stage-wide homologation claimed.
