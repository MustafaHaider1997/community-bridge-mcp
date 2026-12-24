# Tool contracts

Common rules:
- Success returns `structuredContent` matching the output schema, plus the same JSON as text.
- Failure returns `isError: true` with JSON text. It has no `structuredContent`, because errors do not match the tool's output schema:
  `{"error":{"code":"INVALID_STATE","message":"...","currentStatus":"Paid"}}`. `currentStatus` appears only for `INVALID_STATE`.
- Fields are required unless marked `?`. Amounts are strings with two decimals in USD. Times are UTC ISO 8601.
- `BUSY` and `INTERNAL_ERROR` are possible from every tool, and so is `VALIDATION_ERROR` when arguments do not fit the input schema.
- IDs and `idempotencyKey` are 1-100 characters and not blank. `purpose` is 1-500 characters after trimming.

## Shared types
```
Status  = "Pending" | "Approved" | "Rejected" | "Paid"

Request = { id, participantId, participantName, fundId, fundName,
            amount, purpose, status: Status,
            createdBy, createdAt,
            decidedBy: string|null, decidedAt: string|null,
            paidBy: string|null,    paidAt: string|null }

FundSummary = { fundId, fundName, allocation, committed, paid, available }
```

## Tools
| Tool | Description given to clients | Input | Output | Errors |
|---|---|---|---|---|
| `list_participants` | List participants in your nonprofit. | none | `{ participants: [{ id, name }] }` | |
| `list_funds` | List funds in your nonprofit. | none | `{ funds: [{ id, name, allocation }] }` | |
| `create_assistance_request` | Submit an assistance request for an existing participant. It starts Pending and reserves no money. Reuse the same idempotencyKey when retrying. Case workers only. | `participantId`, `fundId`, `amount`, `purpose`, `idempotencyKey` | `{ request: Request, replayed: boolean }` | FORBIDDEN, VALIDATION_ERROR, NOT_FOUND, IDEMPOTENCY_CONFLICT |
| `approve_request` | Approve a Pending request and reserve its full amount against the fund. Program managers only. | `requestId` | `{ request: Request, fund: FundSummary }` | FORBIDDEN, VALIDATION_ERROR, NOT_FOUND, INVALID_STATE, INSUFFICIENT_FUNDS |
| `reject_request` | Reject a Pending request. Funding is unchanged. Program managers only. | `requestId` | `{ request: Request, fund: FundSummary }` | FORBIDDEN, VALIDATION_ERROR, NOT_FOUND, INVALID_STATE |
| `record_payment` | Record one simulated payment for the full amount of an Approved request. No real money moves. Finance only. | `requestId` | `{ request: Request, fund: FundSummary }` | FORBIDDEN, VALIDATION_ERROR, NOT_FOUND, INVALID_STATE |
| `get_request` | Get one request by ID. | `requestId` | `{ request: Request }` | VALIDATION_ERROR, NOT_FOUND |
| `list_requests` | List requests in your nonprofit, newest first. | `status?: Status`, `fundId?`, `limit?: integer 1-200, default 50` | `{ requests: Request[], hasMore: boolean }` | VALIDATION_ERROR, NOT_FOUND (fund) |
| `get_funding_summary` | Show allocation, committed, paid and available for one fund, or for all funds. | `fundId?` | `{ funds: FundSummary[] }` | VALIDATION_ERROR, NOT_FOUND |

## Annotations
| Tools | readOnly | destructive | idempotent | openWorld |
|---|---|---|---|---|
| All `list_*` and `get_*` | true | false | true | false |
| `create_assistance_request` | false | false | true (same key) | false |
| `approve_request`, `reject_request`, `record_payment` | false | true (cannot be undone) | true (a repeat changes nothing) | false |

Annotations are hints for clients. The server never relies on them for enforcement.
