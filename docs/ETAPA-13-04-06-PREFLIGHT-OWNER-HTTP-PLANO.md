# 13.04-06: owner-only knowledge preflight consumer (test-first plan)

Base b53b3ba; detached Stage13-KnowledgeOwnerPreflight. No operational read/source retrieval, model, SQL migration on live database, dependency, privilege grant, deployment or actual trading.

## Audit
- RacScopedKnowledgeReview composes declared graph, memory, evidence and vectors, but is not a runtime retrieval service.
- RacPersistedKnowledgePreflight reads exact collective memory metadata with existing persisted owner session check in a serializable transaction; abstract rights, ACL, authenticated reviews and embedding receipts remain mandatory blockers.
- RacBrainOwnerGraphAccess bridges authenticated owner endpoints. Department graph is registry-only and its identifiers cannot be repurposed as grants to research documents, making a separate narrow metadata diagnostic preferable to changing graph response or request scope.
- Existing RacAgent collective/scientific assessment APIs authenticate agents and bind declared records to evidence hash. Neither role capability nor a documentary record proves independent source custody, abstract rights or permission to share/retrieve. Their binding fingerprint currently reads source objects and cannot be used for this no-raw-input diagnostic.
- No source-scoped ACL table, embedding model/custody receipt, authenticated reviewer receipt linked to concrete source bytes or independent rights proof presently exists. Any actual retrieval authorization requires explicit owner-approved schema/design, revocation/expiration semantics, authenticated custody and licensing, scoped vector persistence, and consumer tests. Never derive access from department membership, registry role or DECLARED_CC0_METADATA.

## Proposed implementation (after RED)
GET /api/admin/brain/knowledge-preflight?memoryId=<canonical lowercase GUID D-format>. Exactly one nonempty ID, no alternate spelling, request body, transfer/content encoding, duplicate or other parameters; no search/list or client-supplied scope. Existing mapped Brain owner boundary (RacWalletOwner) and no-store response; middleware and preflight recheck persisted session/owner in same snapshot, no additional authority. Purpose-specific read-only bridge in RacBrainOwnerGraphAccess calls existing internal preflight; return explicit fixed fields and allowlisted machine states. No memory ID, hashes, reviewer identities, DOI, URL, source document text, embedding vector, content or default object serialization. Unknown/missing source returns only unavailable state; all permission and verification flags false. Keep unavailable/schema failures normalized and reject canceled request. No Web/proxy or model integration in this increment.

## RED cases written
Append three HTTP tests to existing RacBrainDepartmentGraphHttpTests fixture, using GUID-named isolated LocalDB prefix RAC_BRAIN_HTTP_TEST_, no operational connection string:
1. Synthetic knowledge and recorded council with CC0 publication metadata; exact projection of fixed blockers, no private values, all six false authority flags, no mutations.
2. Anonymous, operator and risk reviewer denied; synthetic authenticated RacAgent bearer cannot cross owner boundary.
3. Exact canonical GUID only, unknown scope returns unavailable, malformed/duplicate parameters rejected, revoked owner session denied.
Run focused RED (new routes currently absent), then GREEN plus Brain owner graph, persisted preflight regressions when root releases SQL slot; check exact disposable prefix before/after. These tests are not homologation; they only establish the owner metadata diagnostic and no ability to retrieve.
## Isolated validation
- Cache-only restore: exit 0. RED PID33496: three HTTP tests failed exactly as expected (404 route absent; expected 200, 400 and 401), exit1, 63.55s process; CPU20/19%, RAM >=9.2GiB, no other logical dotnet session.
- GREEN PID9628: 35/35 passing, zero failures/skipped, three new HTTP plus 32 existing Brain, scoped retrieval and persisted knowledge regressions. xUnit 65.15s, process88.54s; CPU15/28%, RAM >=8.7GiB, zero other logical dotnet sessions. Serial SQL test fixtures. Both exact disposable LocalDB prefixes inspected after completion and zero matching catalogs remain.
- Owner path proves read-only metadata diagnostic with synthetic source, recorded review and declared CC0 license; nonowner and active synthetic agent bearer denied, canonical GUID aliases rejected and revoked owner rejected. No memory ID or private source in response; all retrieval flags remain false. No operational SQL, model or external retrieval, deployment, rights or ACL grant; no 13.04-06 checkbox changed.
