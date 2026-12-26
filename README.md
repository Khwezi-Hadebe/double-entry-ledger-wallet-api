# Double-Entry Ledger and Wallet API

A wallet API built on a proper double-entry ledger. Every rand that moves is recorded as a debit in one account and an equal credit in another, retries never pay twice, and parallel requests can't spend the same balance twice.

I'm building this in C# with ASP.NET Core 10, EF Core and PostgreSQL.

## Status

- [x] Solution skeleton, pinned dependencies, linting and a health endpoint
- [x] Domain model and database schema, with append-only and must-balance rules enforced by PostgreSQL triggers
- [ ] Posting engine: idempotency keys, row locks, audit trail, reconciliation
- [ ] HTTP API and operations console
- [ ] Replay of real bank transactions, load test and results

## The model so far

- `accounts` is the chart of accounts. Each currency has one settlement account that mirrors the business's bank account.
- `wallets` adds an owner, status and stored balance to a customer's account. A check constraint keeps the balance at zero or more.
- `journal_entries` and `postings` record every movement. Triggers reject updates and deletes, and reject any entry whose debits and credits differ when the transaction commits.
- Amounts are whole cents in `bigint` columns, so there is no rounding.

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and a running PostgreSQL 17 server. The project creates one database, `double_entry_ledger_wallet_api`. If your server needs a user or password, set `PGUSER` and `PGPASSWORD`.

```bash
make setup
make migrate
make test-all
make run      # http://localhost:5080/health
```
