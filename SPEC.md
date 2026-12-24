# Community Bridge funding server: specification

Status: v1.1. v1.0 was written before implementation. Later changes are recorded in section 10.
Tool schemas and error payloads: [docs/tool-contracts.md](docs/tool-contracts.md).

## 1. Purpose and scope
Community Bridge tracks assistance requests and grant spending in spreadsheets. This headless MCP server lets staff do that work from any MCP client, without overspending a fund, paying twice, or exposing another nonprofit's records.

**Users:** case workers submit requests; program managers approve or reject them; finance staff record simulated payments. All three can read their own nonprofit's records.

**Non-goals:** UI, real payments, OAuth implementation, hosting, participant intake, grant applications, partial payments, cancellations, refunds, editing requests, MCP resources or prompts.

## 2. Requirements
| ID | Requirement |
|---|---|
| R-01 | Look up the participants and funds of the caller's nonprofit. |
| R-02 | A case worker submits a request for an existing participant with purpose, amount and fund. It starts Pending and reserves nothing. |
| R-03 | A program manager approves a Pending request, reserving the full amount, or rejects it, leaving funding unchanged. |
| R-04 | Finance records one full payment against an Approved request, moving the amount from committed to paid. |
| R-05 | Retrieve requests, statuses and funding summaries. |
| R-06 | A fund's committed + paid never exceeds its allocation, including under competing approvals from separate processes. |
| R-07 | Retries never duplicate a request or a financial effect. |
| R-08 | Each write is limited to its role (section 6). |
| R-09 | Staff can neither read, reference nor detect another nonprofit's records. |
| R-10 | The server refuses to start with a missing or unknown identity. Tool arguments, prompts and stored text never grant permissions. |
| R-11 | Money is exact USD cents and always positive. |
| R-12 | A failed action leaves business state unchanged. |
| R-13 | Submitted requests cannot be edited or deleted. |
| R-14 | Tools are discoverable, with input and output schemas and structured results. |
| R-15 | Data persists locally. Reset/seed is a separate explicit command; normal startup never creates or resets data. |
| R-16 | stdout carries only MCP messages; logs go to stderr. |

## 3. Business behavior
**States.** `Pending → Approved → Paid` and `Pending → Rejected`. Rejected and Paid are final. Any other transition returns `INVALID_STATE` with the current status.

**Budget.** Balances are calculated, never stored:
```
committed = sum(amount of Approved requests)
paid      = sum(amount of Paid requests)
available = allocation - committed - paid
```
Payment is therefore a single status change. It cannot reduce available funds a second time, and there is no stored balance to drift.

**Approval** succeeds when `amount <= available`; exactly equal is allowed. Otherwise it returns `INSUFFICIENT_FUNDS` and the request stays Pending, so it can be approved later or rejected.

**Validation.** Amount is a decimal string matching `^[0-9]{1,9}(\.[0-9]{1,2})?$` and greater than zero, so `"300"`, `"300.5"` and `"300.00"` are valid. Signs, commas, exponents, spaces and a third decimal are rejected, never rounded. Purpose is 1-500 characters after trimming. The amount may exceed current availability at submission, because submission reserves nothing. An ID that is blank or over 100 characters is a `VALIDATION_ERROR`; any other unknown ID is `NOT_FOUND`. `limit` is 1-200.

**Listing order.** Newest first by creation time, then by insertion order.

**Retries**
| Action | Repeated call |
|---|---|
| Submit | `idempotencyKey` (1-100 characters) is required and unique per staff member. The same key with the same normalized participant, fund, amount and purpose returns the original request in its current state with `replayed: true`. Different content returns `IDEMPOTENCY_CONFLICT`. |
| Approve, reject, pay | Returns `INVALID_STATE` with the current status; nothing changes. A client that lost a response can treat `currentStatus` as confirmation. |

**Order of checks.** Identity, role, input format, tenant-scoped lookup, idempotency (submission only), state, funds. The first failure is returned. Arguments that do not fit a tool's input schema (missing, or the wrong JSON type) never reach these checks: the MCP layer returns `VALIDATION_ERROR`.

## 4. Data model
SQLite file. Every table except `nonprofits` carries `nonprofit_id`.

| Entity | Key fields |
|---|---|
| nonprofits | id, name |
| staff | id, nonprofit_id, name, role (`CaseWorker`, `ProgramManager`, `Finance`) |
| participants | id, nonprofit_id, name |
| funds | id, nonprofit_id, name, allocation_cents |
| requests | id, nonprofit_id, participant_id, fund_id, amount_cents, purpose, status, idempotency_key, created_by/at, decided_by/at, paid_by/at |

- **Ownership:** composite foreign keys on `(nonprofit_id, id)` mean a request cannot reference another nonprofit's participant, fund or staff, even through a service bug.
- **Money:** INTEGER cents in storage, `long` in code, decimal strings at the interface. No floating point anywhere.
- **Time:** UTC, ISO 8601.

**Two independent guards for R-06, R-07 and R-13**
1. *Service:* each write reads and changes data inside one `BEGIN IMMEDIATE` transaction. SQLite allows one writer at a time across processes, so a competing approval waits, then sees the updated totals.
2. *Database:* triggers reject an approval that would exceed the allocation, any transition outside section 3, any change to submitted fields, and any deletion. `UNIQUE(created_by, idempotency_key)` blocks duplicate submissions.

A lock wait over 10 seconds returns the retryable error `BUSY`. If a database guard fires, the service has a bug: the transaction rolls back, details go to stderr, and the caller sees `INTERNAL_ERROR`.

## 5. MCP interface
Transport is stdio. Full schemas are in [docs/tool-contracts.md](docs/tool-contracts.md).

| Tool | Effect | Role |
|---|---|---|
| `list_participants`, `list_funds` | Read | Any |
| `get_request`, `list_requests`, `get_funding_summary` | Read | Any |
| `create_assistance_request` | Creates a Pending request; reserves nothing | CaseWorker |
| `approve_request` | Reserves the full amount | ProgramManager |
| `reject_request` | Closes a Pending request | ProgramManager |
| `record_payment` | Moves committed to paid (simulated) | Finance |

Error codes: `FORBIDDEN`, `VALIDATION_ERROR`, `NOT_FOUND`, `INVALID_STATE`, `INSUFFICIENT_FUNDS`, `IDEMPOTENCY_CONFLICT`, `BUSY`, `INTERNAL_ERROR`.

## 6. Permissions
1. The launcher sets `COMMUNITY_BRIDGE_STAFF_ID`. At startup the server looks it up; missing or unknown exits non-zero with a message on stderr.
2. Role and nonprofit are read from the `staff` table on every call. No tool accepts a role, staff ID or nonprofit ID, and unrecognized arguments have no effect.
3. The service, not the MCP layer, checks the role and adds `nonprofit_id` to every query.
4. A record in another nonprofit returns exactly the same `NOT_FOUND` as one that does not exist.
5. Purpose and names are data. They are stored and returned, never interpreted.

The environment variable is trusted for this exercise only: anyone who controls the launcher controls the identity.

## 7. Acceptance criteria
| ID | Given / when | Then | Covers |
|---|---|---|---|
| AC-01 | $10,000 fund; $300 request submitted | Pending; available $10,000 | R-02 |
| AC-02 | It is approved | committed $300, paid $0, available $9,700 | R-03 |
| AC-03 | It is paid | committed $0, paid $300, available $9,700 | R-04 |
| AC-04 | A Pending request is rejected | Rejected; summary unchanged | R-03 |
| AC-05 | $500 available; approve $500.00, or $500.01 | First succeeds with $0 left; second `INSUFFICIENT_FUNDS`, still Pending | R-06, R-12 |
| AC-06 | Two processes each approve a $300 request against $500 | One Approved, one `INSUFFICIENT_FUNDS`; available $200. If both approve the *same* request: one Approved, one `INVALID_STATE` | R-06, R-07 |
| AC-07 | Approve, reject and pay are each tried from every state | Only the three transitions in section 3 succeed; others `INVALID_STATE`, totals unchanged | R-03, R-04, R-07 |
| AC-08 | Submit twice with one key; then again with a different amount | One request, `replayed: true`; then `IDEMPOTENCY_CONFLICT` | R-07 |
| AC-09 | Each role attempts each write | Only the pairs in section 5 succeed; others `FORBIDDEN` | R-08 |
| AC-10 | Harbor staff read, act on or reference a Bridge record | `NOT_FOUND`, identical to a nonexistent ID; lists omit it | R-09 |
| AC-11 | Start with no identity, or an unknown one | Non-zero exit; stderr message; empty stdout | R-10, R-16 |
| AC-12 | Case worker approves, passing `role: "ProgramManager"` | `FORBIDDEN` | R-10 |
| AC-13 | Amount `"0"`, `"-5"`, `"1.001"`, `"1e3"`, `"1,000"`, `""`; blank or too-long purpose, key or ID; unknown status; `limit` 0 or 201; a missing argument | `VALIDATION_ERROR`; nothing created | R-11, R-12 |
| AC-14 | Raw SQL overspends, skips a state, edits an amount, deletes, or crosses nonprofits | The database rejects it | R-06, R-09, R-13 |
| AC-15 | Restart the server after a write; start with no database | Data is still there; no database means a non-zero exit and a pointer to reset | R-15 |
| AC-16 | A client lists the tools | Nine tools, each with input and output schemas | R-14 |
| AC-17 | Look up participants, funds, requests (by ID, status and fund) and summaries | Only matching records of the caller's nonprofit, in the listing order; `hasMore` is true only when more exist | R-01, R-05 |
| AC-18 | Another process holds the write lock for over 10 seconds during an approval | `BUSY`; request still Pending | R-12 |

## 8. Implementation plan
Each task is one commit and starts only when the previous gate passes.

| Task | Done when |
|---|---|
| T0 Specification | Every rule in the brief maps to a requirement ID; committed before code |
| T1 Scaffold with pinned packages | One MCP call succeeds over stdio |
| T2 Money, schema, guards, reset command | AC-13 parsing and AC-14 pass |
| T3 Funding service | AC-01 to AC-05, AC-07 to AC-10, AC-17, AC-18 pass at service level |
| T4 MCP tools and identity | AC-11, AC-12, AC-15, AC-16 pass against the real process |
| T5 Competing processes, end-to-end demo | AC-06 passes, and fails when both guards are removed |
| T6 Documentation | Documented commands work from a fresh clone |

**Delegating to an AI agent.** Give it one task at a time with the relevant requirement IDs, the files it may change and the gate. It must not invent behavior: a gap in this document is raised and recorded in section 10. Review the diff against the requirement IDs, check that each test can actually fail, and rerun the gate independently of the agent's own report. Transaction, trigger and authorization code gets line-by-line review.

## 9. Production security, open questions and assumptions
**HTTP hosting with OAuth.** The server would act as an OAuth resource server for the existing authorization provider and publish protected-resource metadata so clients can find it. On every request it would validate the access token's signature against the provider's published keys, plus issuer, audience (this server specifically), expiry and scopes. An invalid token gets 401; a missing scope gets 403. It would never forward the client's token to other services. The token's issuer and subject would map to a staff membership row that supplies nonprofit and role. Scopes limit what a client may attempt; membership decides what the person may do, and both must allow the action. Someone in several nonprofits would select one explicitly, checked against their memberships. `FundingService` takes only a staff ID and resolves the rest itself, so only the step that supplies that ID changes.

| Open question | Assumption |
|---|---|
| Must a rejection include a reason? | No; only who and when are recorded. |
| Are there approval limits or second approvers? | No. |
| Do funds expire or restrict purposes? | No. |
| Are two similar requests under different keys duplicates? | No; the manager judges at approval. |
| Can one person hold several roles or nonprofits? | No; one of each. |
| Can allocations change? | Not through this server. |
| How long must history be kept? | Indefinitely; nothing is deleted. |

## 10. Revisions
| Version | Change | Reason |
|---|---|---|
| 1.0 | Initial specification | Written before implementation |
| 1.1 | Added AC-17 (lookups and filters) and AC-18 (`BUSY`) | R-01, R-05 and `BUSY` had no testable outcome |
| 1.1 | Widened AC-06, AC-07 and AC-13 | Same-request races, some transitions and non-amount inputs were untested |
| 1.1 | Defined ID format, `limit` range, listing tie-break and schema-mismatch errors | An implementer would have had to guess |
| 1.1 | Section 9: the service takes a staff ID, not a resolved caller | It contradicted section 6, which reads the role on every call |
