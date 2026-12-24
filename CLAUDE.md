# Working rules for this repository

Read `SPEC.md`, `docs/tool-contracts.md` and `docs/HANDOFF.md` before changing anything.

- **The spec is the source of truth.** Do not invent behavior. If something is missing or wrong, update `SPEC.md`, add a row to section 10 with the reason, then code.
- **Follow tasks T1-T6 in order** (SPEC section 8). One commit per task, only after its gate passes.
- **Keep it small.** The author must explain and change this code live in an interview. No extra features, layers or abstractions.
- **Never weaken these:** calculated balances (no stored totals), `BEGIN IMMEDIATE` for writes, database triggers as a second guard, tenant filter on every query, stderr-only logging.
- **Tests:** reference AC/R IDs in test names or comments. Each test uses its own temporary database. Build once, then run the Core and E2E suites at the same time with `--no-build`.
- **Report real results,** including failed or unrun checks. Never invent an AI mistake, a test result or a time.
- **Secrets:** never put a token in a file, git config, remote URL, commit or log. Scan the full history before every push.
- **Documentation:** about three pages across SPEC, README and VERIFICATION, excluding schemas, code and test output. Plain, direct English.
- Do not change repository visibility or add collaborators unless asked.
