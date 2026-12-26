# Double-Entry Ledger and Wallet API

A wallet API built on a double-entry ledger, in C# with ASP.NET Core 10, EF Core and PostgreSQL. Every movement is a debit in one account and an equal credit in another. Retrying a request never pays twice, and parallel requests can't spend the same balance twice.

![Operations console after a double-spend race](docs/screenshots/console.png)

## The problem

A wallet looks like one number that goes up and down. If you store it that way, three things go wrong:

- **Double spends.** Two payments read a balance of R100 at the same moment, both see enough money, and both go through.
- **Double payments.** A phone loses signal after sending a payment. The app retries, and the customer pays twice.
- **No explanation.** The balance is wrong and nothing shows how it got there.

These matter in South Africa, where instant payments such as PayShap are expected to clear in seconds and mobile connections drop often, so retries are routine. I wanted to build the part of a payment system that has to be right every time, and then prove that it is.

## Results

I measured these on 26 December 2026 on my laptop (Intel i5, 4 cores), with the API, PostgreSQL 17 and the test clients all on the same machine. The raw output is in [`docs/results/results.txt`](docs/results/results.txt).

**Load test with k6: no double spends.** I funded one wallet for exactly 500 payments, then 25 clients tried to spend from it for 20 seconds, sending every request twice at the same moment.

| Check | Result |
|---|---|
| Payments accepted | 500 of 4,735 different payments, leaving a balance of zero |
| Duplicate requests | 4,735 sent, 4,735 answered with the original result |
| Random transfers between 100 wallets | Total money unchanged |
| Failed requests | 0 of 25,437 |
| p95 response time | 153 ms on the contested wallet, 52 ms for the transfers |

**Real bank data: balances match.** I replayed 24,986 transactions from 100 accounts of a Czech bank (the anonymised [PKDD'99 "Berka" dataset](https://sorry.vse.cz/~berka/challenge/pkdd1999/berka.htm)) and compared my balances with the ones the bank recorded.

- In the 94 accounts with no declines, all 18,371 daily closing balances matched. The largest difference was 0.90 koruna, which comes from the bank rounding interest.
- My ledger declined 7 withdrawals in the other 6 accounts. The bank's own file shows that all 6 went into overdraft, which my wallets don't allow.
- Settlement reconciliation reported exactly those 7 as differences. When I damaged a copy of the statement in 10 places, it found those 10 as well.

The file has dates but no times. I post money in before money out within a day, and count a day as matching if my closing balance is within 2 koruna of any balance the bank printed that day.

## How it works

```mermaid
flowchart LR
    app[Client app] -->|X-Api-Key<br/>Idempotency-Key| api
    console[Operations console] --> api
    replay[Berka replay tool] --> api
    subgraph api[WalletLedger.Api]
        endpoints[Endpoints, validation, API keys]
    end
    subgraph core[WalletLedger.Core]
        posting[PostingService]
        reconciliation[ReconciliationService]
        domain[Domain: Wallet, JournalEntry, Posting]
    end
    endpoints --> posting
    endpoints --> reconciliation
    posting --> domain
    posting --> db[(PostgreSQL)]
    reconciliation --> db
```

Each payment runs in one database transaction:

```mermaid
sequenceDiagram
    participant C as Client
    participant S as PostingService
    participant D as PostgreSQL
    C->>S: Withdraw R30, key "abc"
    S->>D: Insert key "abc"
    Note over D: A second request with "abc" waits here
    S->>D: SELECT wallet FOR UPDATE
    Note over D: Other payments from this wallet wait here
    S->>S: Enough money? Post or decline
    S->>D: Entry, balance, audit event and result, then commit
    S-->>C: 201 posted, or 422 declined
```

### Idempotency keys

Every call that moves money needs an `Idempotency-Key` header. The key commits together with the payment, so a crash can't leave one without the other. A retry gets the first answer back with an `Idempotency-Replayed: true` header. Declines are remembered too. Using a key again for a different request is refused.

### Concurrency control

I lock the wallet row with `SELECT ... FOR UPDATE` before reading its balance. Locks are taken in id order, so two opposite transfers can't deadlock. A request that waits longer than 5 seconds gets a 503 and can safely retry.

I chose locks over optimistic concurrency because a busy wallet would cause many optimistic retries, and a queue is easier to reason about. Settlement accounts take part in every deposit and withdrawal, so they have no stored balance and are never locked. Their totals come from the postings.

The database is a second line of defence. A check constraint keeps balances at zero or more, and a unique index stops two postings from taking the same place in a wallet's history. When I removed the row lock to see what would happen, four concurrency tests failed. In the double-spend race, the unique index blocked the second payment with an error.

### Audit trail

- Journal entries, postings and audit events are append-only. PostgreSQL triggers reject updates, deletes and truncates.
- A deferred trigger refuses to commit an entry whose debits and credits differ.
- Mistakes are fixed with a reversal, which is a new, opposite entry. An entry can be reversed once.
- Audit events record who did what, including declined attempts, in the same transaction as the change.

### Reconciliation

- **Ledger check:** recomputes every balance from the postings and replays each wallet's history from its first posting. It reads one consistent snapshot, so it is safe to run while payments arrive.
- **Settlement check:** matches the settlement account against a bank statement by reference, and reports missing lines and wrong amounts.

Every run is stored with its differences. The tests damage the ledger on purpose, even with the triggers switched off, to confirm that the damage is found.

## API

| Method and path | What it does | Who |
|---|---|---|
| `POST /api/v1/wallets` | Open a wallet | Client |
| `GET /api/v1/wallets/{id}` | Balance and status | Client |
| `GET /api/v1/wallets/{id}/statement` | Postings with running balance | Client |
| `POST /api/v1/deposits`, `/withdrawals`, `/transfers` | Move money | Client |
| `GET /api/v1/entries/{id}` | Journal entry and its postings | Client |
| `POST /api/v1/entries/{id}/reversal` | Reverse an entry | Operator |
| `GET /api/v1/wallets` | Newest wallets | Operator |
| `POST /api/v1/wallets/{id}/freeze`, `/unfreeze` | Block or allow movements | Operator |
| `GET /api/v1/trial-balance` | Debits and credits per account type | Operator |
| `POST /api/v1/reconciliations/ledger`, `/settlement` | Run a check | Operator |
| `GET /api/v1/reconciliations`, `/audit-events` | History | Operator |

Operators can also use the client endpoints. Amounts are whole cents (`amountMinor: 3000` is R30.00), so there are no rounding errors. Errors use the standard problem details format with a `code` such as `insufficient_funds`. The OpenAPI document is at `/openapi/v1.json`, and [`docs/requests.http`](docs/requests.http) has an example of every call.

## Run it locally

You need:

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- PostgreSQL 17, running locally
- [k6](https://grafana.com/docs/k6/latest/set-up/install-k6/), only for the load test

```bash
make setup      # restore and build
make migrate    # create the double_entry_ledger_wallet_api database
make run        # http://localhost:5080
```

Open http://localhost:5080, enter the local operator key `dev-operator-key`, and try the double-spend race.

If your PostgreSQL needs a user or password, copy `.env.example` to `.env` and edit it. The two development keys are in `appsettings.Development.json` and only load in the Development environment.

### Tests

```bash
make test               # 19 unit tests, no database
make test-integration   # 48 tests against PostgreSQL
make lint
```

Each integration test class creates its own `double_entry_ledger_wallet_api_test_...` database and drops it afterwards. For a server that needs a password, set `LEDGER_TEST_CONNECTION="Host=localhost;Username=...;Password=..."`. The user must be a superuser, because one test switches the triggers off to simulate tampering.

### Reproduce the results

```bash
make download           # 68 MB, checked by SHA-256, git-ignored
make reset-db           # deletes every wallet in the project database
make release            # keep this running and use a second terminal for the rest
make replay             # 100 accounts, about 1 minute
make load-test          # about 45 seconds
```

## Project layout

```
src/WalletLedger.Core     domain rules, EF Core mappings and migrations, posting, reconciliation
src/WalletLedger.Api      HTTP endpoints, API keys, validation, operations console (wwwroot)
src/WalletLedger.Replay   downloads the bank data and replays it through the API
tests/                    unit tests, and integration tests on real PostgreSQL
load/                     k6 load test
```

The console is plain HTML, CSS and JavaScript with no build step. Its colours are all in `wwwroot/css/tokens.css`.

## Limits and next steps

- API keys identify an application, not a customer, so any client can read or use any wallet. A real product needs per-customer access, for example with OAuth.
- One wallet handles one payment at a time. A merchant wallet with heavy traffic would need sub-wallets or batched credits.
- The full ledger check reads every posting. With millions of rows I'd check only what changed since the last clean run.
- Idempotency keys are kept forever. I'd archive them after an agreed period.
- A database superuser can switch the triggers off. Chaining a hash through the postings would make tampering evident without trusting the database.
- Fees and currency exchange would be entries with three or more lines. The ledger already supports those, but there are no endpoints for them yet.
