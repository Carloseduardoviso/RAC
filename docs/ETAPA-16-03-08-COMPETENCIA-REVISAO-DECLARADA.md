# Stage 16.03-08: scoped competency review increment

Base ae475da; Stage16-CompetencyReview detached. No operational changes.

## Existing implementation audit

- 16.03: RAC University curriculum and formation-demand API/Web; Brain lesson nomination is declaration, not validation.
- 16.04: canonical role-specific curriculum, practice declaration integrity, owner-only practice counts, synthetic V1-V5 policy rehearsals, dedicated disposable security-scope lab. No genuine agent exercise proof.
- 16.05: role plans define common and specialist modules; specialization exercises V1-V5 cover part of roles.
- 16.06: RacCompetencyCertification already verifies declared criterion, observations, review bindings, expiry, policy change and revocation; no authenticated practical/reviewer proof or authority; not yet called by runtime.
- 16.07: succession policy and read-only preview, with separate continuity constraints; no promotion authorization or integration from competency certification.
- 16.08: declared policy change/expiry/revocation and failed evidence trigger retraining in base evaluator; no automated suspension or recertification program.

## Increment

Compose existing canonical curriculum, RacCompetencyCertification, RacOrganizationHierarchy and V1-V5 policy rehearsal catalogs in RacCompetencyTrainingReview. No API, DB, runtime registration or duplicate training system. The number of distinct already-existing synthetic case IDs per module provides a minimum declared practical criterion floor only, not an independent practical protocol. Missing catalog coverage is an explicit gap. Known aggregate input/result/evidence hashes from these current-plan policy exercises cannot be relabeled as practical observations.

A bounded declared roster must preserve founding reporting graph; candidate matches member and role. Per-module reviewer nomination must bind plan, policy, criterion, exact reviewer and role prior to observation; reviewer must be declared active; self or subordinate cannot review their supervisor. A distinct nomination evidence digest cannot duplicate criterion, practice, review or known synthetic artifact. These are structural checks, not role-authority grants, genuine reviewer expertise or identity authentication. Expiry, policy change, revocation, and any failed existing certification check are preserved; complete documentary evidence can only request further review, never be certified.

All practice verification, reviewer independence, certification, career, activation and trading authority flags remain false; validity is only declared review readiness. No actual lab SQL instantiation: fixture lab receipt is also not agent evidence, and transformed/historical/foreign synthetic hashes cannot be authenticated by a deny list. Real independent proofs, authenticated custody, role reviewer competence/grants, practice/lesson integration, revocation persistence, Web integration and homologation remain open. Do not mark any of 16.03-08 complete from this increment alone.
## Evidence
- RED PID 24604: cache-only restore 0; compile failed expected CS0246 (new class absent), exit 1. No tests or SQL.
- GREEN PID 32552: Release 59/59 passed, zero failed/skipped (9 new, 50 regression), xUnit 7.12s, process 37.04s; CPU 26/14%, RAM >=8.5 GiB, zero other logical dotnet jobs. Guard aborts PID 10712/36192 before restore/tests when CPU reached 81/80%. No DB, model, external access, privileges, activation, orders or runtime change.
