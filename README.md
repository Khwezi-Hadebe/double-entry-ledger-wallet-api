# Double-Entry Ledger and Wallet API

A wallet API built on a proper double-entry ledger. Every rand that moves is recorded as a debit in one account and an equal credit in another, retries never pay twice, and parallel requests can't spend the same balance twice.

I'm building this in C# with ASP.NET Core 10, EF Core and PostgreSQL.

## Status

- [x] Solution skeleton, pinned dependencies, linting and a health endpoint
- [x] Domain model and database schema, with append-only and must-balance rules enforced by PostgreSQL triggers
- [x] Posting engine: idempotency keys, row locks, audit trail, reconciliation
- [x] HTTP API and operations console
- [ ] Replay of real bank transactions, load test and results

## The model so far

- `accounts` is the chart of accounts. Each currency has one settlement account that mirrors the business's bank account.
- `wallets` adds an owner, status and stored balance to a customer's account. A check constraint keeps the balance at zero or more.
- `journal_entries` and `postings` record every movement. Triggers reject updates and deletes, and reject any entry whose debits and credits differ when the transaction commits.
- Amounts are whole cents in `bigint` columns, so there is no rounding.

## How a payment is posted

`PostingService` runs every command in one database transaction:

1. Insert the client's idempotency key. A second request with the same key waits here, then gets the first result back.
2. Lock the wallet rows with `SELECT ... FOR UPDATE`, always in id order so opposite transfers can't deadlock.
3. Decide: post the entry, or decline it (for example, insufficient funds).
4. Write the entry, balances, audit event and result, then commit them together.

Reconciliation recomputes every balance from the postings, and can also match the settlement account against a bank statement.

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and a running PostgreSQL 17 server. The project creates one database, `double_entry_ledger_wallet_api`. If your server needs a user or password, set `PGUSER` and `PGPASSWORD`.

```bash
make setup
make migrate
make test-all
make run      # http://localhost:5080
```

Open http://localhost:5080 for the operations console and enter the local operator key, `dev-operator-key`. `docs/requests.http` has example calls for every endpoint, and the OpenAPI document is at `/openapi/v1.json`.

Every ledger call needs an `X-Api-Key` header, and every call that moves money needs an `Idempotency-Key` header. The two development keys live in `appsettings.Development.json` and only work locally. For anything else, copy `.env.example` to `.env`.
