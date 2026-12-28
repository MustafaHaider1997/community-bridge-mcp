# Community Bridge MCP server

A headless MCP server for emergency-assistance funding. Case workers submit requests, program managers approve or reject them, and finance records simulated payments. It cannot overspend a fund, pay twice, or show one nonprofit's records to another.

[SPEC.md](SPEC.md) defines the behavior, [docs/tool-contracts.md](docs/tool-contracts.md) the tool schemas, and [VERIFICATION.md](VERIFICATION.md) the evidence.

## Set up and run
You need the .NET 10 SDK (10.0.405 or a later 10.0 release). Run everything from the repository root.

```bash
dotnet restore --locked-mode
dotnet build --no-restore
dotnet run --no-build --project src/CommunityBridge.Admin -- reset   # create or reset the database
dotnet run --no-build --project demo/CommunityBridge.Demo            # demo, using its own database
```

Stop running servers before a reset. To run the tests, use two terminals, or `&` as here:

```bash
dotnet test --project tests/CommunityBridge.Core.Tests --no-build &
dotnet test --project tests/CommunityBridge.E2E.Tests --no-build
wait
```

An MCP client normally starts the server. To start it by hand:

```bash
COMMUNITY_BRIDGE_STAFF_ID=bridge-manager dotnet src/CommunityBridge.Server/bin/Debug/net10.0/CommunityBridge.Server.dll
```

**MCP client:** copy [.mcp.json.example](.mcp.json.example) and set the absolute paths. Start the built DLL, not `dotnet run`, which can print build output into the protocol stream.

| Variable | Value |
|---|---|
| `COMMUNITY_BRIDGE_STAFF_ID` | Required: `bridge-` or `harbor-` followed by `caseworker`, `manager` or `finance` |
| `COMMUNITY_BRIDGE_DB` | Optional; default `./data/community-bridge.db` |

## Design decisions
- **Balances are calculated, never stored.** Payment is one status change, so it cannot reduce funds twice.
- **Overspending is blocked twice.** The service checks funds while holding SQLite's write lock, and a database trigger checks again. The cost is that a rule change touches both.
- **A repeated approval or payment is an error** that includes the current status. Submission has an idempotency key because a duplicate there would be a new, valid-looking request.
- **All rules live in `FundingService`.** The MCP layer only maps calls, so another transport would reuse them.

## How AI was used
Claude Code drafted the specification, code and tests from my instructions. I approved the plan and the specification changes.

1. **Specification.** *Prompt:* "compare SPEC.md against [the brief] and list any gaps." *Result:* v1.1, which added acceptance criteria for lookups and `BUSY` and defined ID validation. *Evidence:* the brief itself, and tests AC-13, AC-17 and AC-18.
2. **Implementation.** *Prompt:* settle the SDK questions "using the SDK's current documentation or source, not memory." *Result:* the AI's plan to use Microsoft.Extensions.Hosting 10.0.x was wrong; the MCP SDK's package file requires 11.0.1 abstractions. A live probe also showed that JSON `null` reaches a required string, so the service checks for it. *Evidence:* the package file, the probe output and AC-13.
3. **Debugging.** *Prompt:* one commit per task, only "when the gate passes." *Result:* two failing tests found real faults. Re-approving a request tripped the overspend trigger instead of the transition trigger, and the server accepted a number as a `status`, because the SDK's enum converter replaced ours. A manual check then showed `status: 99` returning an empty list instead of an error. Both were fixed in the code, not the tests. *Evidence:* the failing runs, then AC-13 and AC-14 passing.

## Time, limitations and next steps
**Time:** 50 minutes of recorded session time, against a 3-hour limit: 20 for the first specification and 30 for its review, the build, tests and documents. Any time I spent reading outside those sessions is not included.

**Limitations**
- Whoever controls the environment variable controls the identity, and anyone who can write to the database file can bypass the service. The triggers do not cover a lowered fund allocation.
- One SQLite file means one writer at a time. A write that waits over 10 seconds returns `BUSY`.
- `list_requests` returns at most 200 rows and says when there are more, but has no paging.
- Tested only on macOS (Apple silicon).

**Next:** HTTP hosting with OAuth (SPEC section 9), then paging, rejection reasons, and automated builds on Linux and Windows.
