# Handoff: state at the end of session 1

## Status
| Task | State |
|---|---|
| T0 Specification | Written and committed before any code. The author approved v1.1 on 2026-12-24, from a summary, a gap list against the brief and the proposed changes. |
| T1-T6 | Not started. No code, build or test exists yet. |

## Time log (cap: 3 hours of active work)
| Session | UTC | Work |
|---|---|---|
| 1 | 2026-12-24, 13:20 to 13:40 | Brief analysis, planning, specification, handoff |
| 2 | 2026-12-24, 15:14 to (open) | Spec review and v1.1, then T1-T6 |

This is elapsed session time. The author's reading and review time outside it is not included; add it before submission.

## The brief, condensed
Deliver: the specification with revisions; a working stdio MCP server; pinned dependencies; seed data for two nonprofits; a reset command separate from startup; automated tests including one end to end through MCP; a client demo (discover, create, approve, pay, final summary, using the right identities); a requirement-to-code-to-test map with actual results; three AI-use examples (specification, implementation, debugging or verification), each with prompt excerpt, resulting change and independent evidence; actual time, limitations and next priorities. Explain how competing approvals are handled and how that was verified.

The interview will cover explaining the spec, tracing a requirement through code and tests, investigating a failure, and making a small requirement change.

## Decisions already made
| Decision | Reason |
|---|---|
| C# on .NET 10 | Author's choice of language. .NET 9 was planned first, but its support ended in November 2026. |
| SQLite through Microsoft.Data.Sqlite | Local, persistent, no server to install, and one writer at a time across processes. |
| Balances calculated from request status | Removes a class of bugs: no stored total can drift or be applied twice. |
| Guards in both service and database | Each can be tested alone, and the second catches a bug in the first. |
| Repeated approval or payment is an error | The brief says payment "can succeed only once per request". |
| Submission needs an idempotency key | Otherwise a retried submission could be approved and paid twice. |

## Planned layout
```
global.json, Directory.Build.props, Directory.Packages.props, packages.lock.json
src/CommunityBridge.Core/     Money, FundingService, Database, schema.sql, Seed
src/CommunityBridge.Server/   Program.cs (stdio host), Tools.cs, identity
src/CommunityBridge.Admin/    reset command
demo/CommunityBridge.Demo/    MCP client script
tests/CommunityBridge.Core.Tests/
tests/CommunityBridge.E2E.Tests/
README.md, VERIFICATION.md, .mcp.json.example
```
Environment: `COMMUNITY_BRIDGE_STAFF_ID` (required), `COMMUNITY_BRIDGE_DB` (default `./data/community-bridge.db`).

**Seed**
- Community Bridge: General Assistance fund $10,000, Utilities fund $500.
- Harbor Relief: Housing fund $5,000.
- Each: two or three participants and staff `bridge-caseworker`, `bridge-manager`, `bridge-finance`, or the `harbor-` equivalents.

**Reset** must refuse to replace a file that is not a Community Bridge database (check SQLite `application_id`).

## Package versions
Latest on NuGet on 2026-12-24. They exist, but restoring and running them together is **unproven**; T1 settles it.

ModelContextProtocol 2.5.0, Microsoft.Data.Sqlite 11.0.1, Microsoft.Extensions.Hosting 11.0.1, xunit.v3 4.0.4, xunit.runner.visualstudio 4.0.2, Microsoft.NET.Test.Sdk 18.13.0. If the 11.x packages do not suit .NET 10, use the latest 10.0.x and record it.

## Check early, do not assume
1. The SDK's current API for output schemas, structured content and annotations. Read its docs or source, not memory.
2. How the SDK returns `isError` results, and whether it adds `structuredContent` to them (the contract says it must not).
3. Whether the SDK's argument-binding failures match our `VALIDATION_ERROR` format.
4. That `BeginTransaction(deferred: false)` really issues `BEGIN IMMEDIATE`, and that lock waits stop near 10 seconds.
5. That foreign keys are enabled on every connection.

## Competing-approval proof (AC-06)
Start two server processes on one database, with funds for only one request. Release both approvals together and repeat for many rounds. Exactly one must succeed each time. Then, in a scratch copy, remove both guards and confirm the test fails. If it still passes, the test is not creating real overlap: fix the test. Also run with each guard removed alone.

## AI-use evidence so far (real)
- **Specification.** Context: the brief's rule that payment must not reduce funding "a second time". Suggestion: store no balances; calculate them from request status. Evidence still needed: AC-01 to AC-03 and AC-14 passing.
- **Planning correction.** The AI's approved plan targeted .NET 9 because it was installed, and flagged that its support had ended. The author chose .NET 10.
- **Specification correction.** The AI's first draft of T0 said "Reviewed by a human" before that had happened. It was corrected before the first commit.

An implementation example and a debugging or verification example still have to come from the real work.
