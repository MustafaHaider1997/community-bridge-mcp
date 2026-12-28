# Verification

## Requirement to code to test
Service methods are in `FundingService.cs` and triggers are in `schema.sql`. Tests named `AC…` match the acceptance criteria in SPEC section 7.

| Requirement | Implementation | Tests |
|---|---|---|
| R-01 Lookups | `ListParticipants`, `ListFunds` | AC17 |
| R-02 Submit | `CreateRequest` | AC01, `WorkflowTests` |
| R-03 Approve or reject | `ApproveRequest`, `RejectRequest` | AC01 to AC03 (one test), AC04, AC07 |
| R-04 Pay once | `RecordPayment` | AC01 to AC03, AC07, `WorkflowTests` |
| R-05 Retrieve and summarize | `GetRequest`, `ListRequests`, `GetFundingSummary` | AC17 |
| R-06 No overspending | `ApproveRequest`, `Run`; trigger `requests_no_overspend` | AC05, AC06, `DatabaseGuardTests` |
| R-07 Safe retries | `CreateRequest`, `FindInState`; `UNIQUE (created_by, idempotency_key)` | AC06, AC07, AC08 |
| R-08 Roles | Role check in `Run` | AC09 |
| R-09 Nonprofit boundary | Nonprofit filter in every query; composite foreign keys | AC10, `DatabaseGuardTests` |
| R-10 Trusted identity | `Program.cs`, `FindCaller` | AC11, AC12 |
| R-11 Exact money | `Money.cs` | `MoneyTests`, AC13 |
| R-12 Failures change nothing | Rollback in `Run` | Before-and-after snapshots in AC05, AC07, AC09, AC10; AC18 |
| R-13 No edits or deletes | Triggers | `DatabaseGuardTests` (AC-14) |
| R-14 Discoverable tools | `FundingTools.cs` | AC16 |
| R-15 Persistence and reset | `Database.cs`, `CommunityBridge.Admin` | AC15, `ResetTests` |
| R-16 Clean stdout | Logging in `Program.cs` | R16, AC11 |

## Competing approvals
**Protection.** An approval takes SQLite's write lock (`BEGIN IMMEDIATE`) before it reads the balance. A second process waits, then sees the new total and gets `INSUFFICIENT_FUNDS`. If that check were ever wrong, a trigger would still refuse the update.

**Test.** AC06 starts two real server processes on one database and sends both approvals together, for 100 rounds. Each round has a $500 fund and two $300 requests. Another 100 rounds approve the same request twice.

**Control.** To show the test can fail, I ran it in scratch copies with guards removed. "Service guard removed" means no transaction around the check and the update.

| Variant | Funds overspent | Same request approved twice | Test |
|---|---|---|---|
| Submitted code | 0 of 100 | 0 of 100 | Passes |
| Both guards removed | **55 of 100** | **53 of 100** | Fails |
| Service guard removed | 0 of 100 | 0 of 100 | Fails: the loser gets `INTERNAL_ERROR` in 64 and 63 rounds |
| Triggers removed | 0 of 100 | 0 of 100 | Passes |
| Deferred transaction, no triggers | 0 of 5 | 0 of 5 | Fails: `BUSY` errors |

The last row shows that SQLite prevents overspending inside any transaction. `BEGIN IMMEDIATE` is what turns a lock failure into a short wait and a clear answer.

## Results
Run on 2026-12-24, macOS 27.0.1 (arm64), SDK 10.0.405.

| Check | Result |
|---|---|
| Core tests | 62 passed, 0 failed |
| End-to-end tests | 13 passed, 0 failed |
| Demo | Passed: $300 paid, $0 committed, $9,700 available |
| README commands in a fresh clone | All passed: restore, build, reset, server start, tests (62 and 13), demo |

**Failed during development, then fixed:** the overspend trigger fired on a repeated approval (T2), and an unknown numeric `status` returned an empty list (T4).

**Not run:** Linux, Windows, load testing, and third-party MCP clients. Only the official C# client and raw JSON-RPC messages were used.
