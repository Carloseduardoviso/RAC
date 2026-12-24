# 13.04–06 — isolated inert receipt transport

Design approved by coordinator agent: candidate feb143c1 only, no Program registration, migration/model/grant change, external source, embedding, retrieval or authority.

- API explicit opt-in registration and mapping; four bounded POSTs declare/inspect/review/revoke. Exact raw target, canonical lower-case GUIDs, UTF-8 JSON ≤1024 bytes, no encodings/chunks, exact acknowledgement true and strict required names/casing/duplicates. No query parameters, no document body. All requests require CSRF and cookie-only owner or exact independent local reviewer role; no-store on all candidate-path outcomes, private fields omitted.
- Registration gate starts default-off, permanently revoked upon reload or changed flag. Require gate before transaction and immediately before commit, then before response. If dispatch/commit outcome uncertain never retry automatically. Existing internal store remains authoritative for session, exact source binding, append-only validation; public minimal facade maps only fixed receipt and conflict outcomes. All six authority flags remain false. No new grants.
- RED: real loopback ASP.NET Core cookie auth test with disposable GUID LocalDB demonstrates missing transport; store gate test ensures rollback if revoked after save before commit.
- GREEN: implement minimal facade, gate and routes, rerun HTTP lifecycle and ACL store/preflight regressions serially. Confirm fixture cleanup and no tracked config/migration/schema modifications.
- Operational adoption remains separate: explicit review, deployment with least-privilege object access and real authority/custody proof; no runtime flag or route enabled by this change. Prior migration adoption remains separately gated.

## Candidate evidence (2026-12-23, Porto Velho)

- RED PID19016: cache-only restore exit 0, compile failed as expected (CS1061 three absent transport extensions, CS1501 missing commit-gate overload); exit 1.
- GREEN PID22904: Release build/test, 44/44 passed including 4 new tests, zero failures/skips, 72 s tests / 102.72 s total. Matching GUID LocalDB fixture count 0 before and after. Existing unrelated test compiler/analyzer warnings only.
- Actual loopback cookie login, owner/reviewer boundaries, exact binding, private receipt projection and six false flags, CSRF, strict duplicate/unknown JSON, canonical route/query, size/content-type, manual acknowledgement, owner session revocation, observed flag revocation/non-resumption, and complete append-only inert lifecycle covered. SQL gate revoked at precommit causes rollback. Startup reload-token checks implemented; the test specifically exercised current-flag changes, not an external configuration-file reload event. Once commit begins a later revocation may leave an inert local receipt with uncertain response, not authority; never automatically retry.
- No operational registration, grant, migration/model/config change, live source/rights access or proof, embedding, retrieval, model call or financial effect. No full-project regression rerun here; targeted regression only. Candidate requires independent code review and explicit operational adoption before use.
