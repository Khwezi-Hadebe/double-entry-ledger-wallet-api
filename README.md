# Double-Entry Ledger and Wallet API

A wallet API built on a proper double-entry ledger. Every rand that moves is recorded as a debit in one account and an equal credit in another, retries never pay twice, and parallel requests can't spend the same balance twice.

I'm building this in C# with ASP.NET Core 10, EF Core and PostgreSQL.

## Status

- [x] Solution skeleton, pinned dependencies, linting and a health endpoint
- [ ] Domain model and database schema
- [ ] Posting engine: idempotency keys, row locks, audit trail, reconciliation
- [ ] HTTP API and operations console
- [ ] Replay of real bank transactions, load test and results

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
make setup
make test
make run      # http://localhost:5080/health
```
