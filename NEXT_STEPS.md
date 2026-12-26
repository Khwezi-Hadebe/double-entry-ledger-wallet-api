# Next steps (by hand)

No accounts, credentials or paid services are needed. Everything below is checking, pushing and presenting.

## Before pushing

- [ ] Read the README from top to bottom and change anything you wouldn't say in an interview. The PayShap and mobile connection paragraph is general context, with no source linked.
- [ ] Push the five commits one at a time, oldest first. After the last one, check that both Mermaid diagrams render on GitHub.
- [ ] Open the Actions tab after the last push. `.github/workflows/ci.yml` has never run on GitHub.

## Run it yourself once

```bash
make setup && make migrate && make test && make test-integration
make run
```

- [ ] Open http://localhost:5080, enter `dev-operator-key` and run both races.
- [ ] Repeat the README measurements with the commands under "Reproduce the results". The counts should be identical for the replay. Timings and the number of load test requests will differ.

If you use Postgres.app, it may ask whether a new app (your terminal, or the API) can connect without a password. Until you allow it, `/health` reports Unhealthy and requests fail after about 15 seconds.

`make reset-db` deletes everything in the `double_entry_ledger_wallet_api` database. The replay needs it, because it refuses to run twice on the same ledger.

## Screenshots

See [`docs/screenshots/README.md`](docs/screenshots/README.md). `console.png` and `console-mobile.png` are done. The others are optional.

## Worth practising for interviews

- Why the balance check has to happen after the row lock, and why locks are taken in id order.
- Why the idempotency key is in the same transaction as the payment.
- What happens if you remove `FOR UPDATE` in `PostingService.cs`. Try it and run `make test-integration`: four concurrency tests fail. Put it back afterwards.
- Why settlement accounts have no stored balance.

## Not verified

- GitHub Actions, as noted above.
- Linux and Windows. I only ran this on macOS (Intel) with PostgreSQL 17 from Postgres.app and .NET SDK 10.0.404.
- `docs/requests.http` was not run in an editor. The integration tests cover the same endpoints.
- The replay used 100 of the 4,500 accounts in the bank's file. The other accounts have not been compared.
- The original dataset page (sorry.vse.cz) was offline when I built this, so the download uses a GitHub copy pinned to one commit and a checksum. I could not compare that copy with the original file, and it does not state a licence that I checked. The data itself is not in this repository.
