# Double-Entry Ledger and Wallet API: common commands. Run `make help` for the list.

API  := src/WalletLedger.Api
CORE := src/WalletLedger.Core
REPLAY := src/WalletLedger.Replay
# Loads .env when there is one. The app itself only reads environment variables and appsettings.
WITH_ENV := set -a; [ ! -f .env ] || . ./.env; set +a;

.PHONY: help setup migrate reset-db run release download replay load-test test test-integration test-all lint format clean

help:  ## Show this help
	@grep -E '^[a-z-]+:.*## ' $(MAKEFILE_LIST) | awk 'BEGIN {FS = ":.*## "}; {printf "  %-18s %s\n", $$1, $$2}'

setup:  ## Restore tools and NuGet packages, then build
	dotnet tool restore
	dotnet restore
	dotnet build --no-restore

migrate:  ## Create or upgrade the double_entry_ledger_wallet_api database
	$(WITH_ENV) dotnet ef database update --project $(CORE)

reset-db:  ## Drop the double_entry_ledger_wallet_api database and create it again (deletes all wallets)
	$(WITH_ENV) dotnet ef database drop --force --project $(CORE)
	$(MAKE) migrate

run:  ## Start the API on http://localhost:5080
	$(WITH_ENV) dotnet run --project $(API)

release:  ## Start the API as an optimised Release build (use this for replay and load-test)
	$(WITH_ENV) dotnet run --configuration Release --project $(API)

download:  ## Download the Berka bank transactions (68 MB) and verify the checksum
	dotnet run --project $(REPLAY) -- download

replay:  ## Replay real bank transactions through the running API, e.g. make replay ACCOUNTS=100
	dotnet run --configuration Release --project $(REPLAY) -- run $(ACCOUNTS)

load-test:  ## Run the k6 double-spend load test against the running API (about 45 seconds)
	k6 run load/wallets.js

test:  ## Run the unit tests (no database needed)
	dotnet test --project tests/WalletLedger.UnitTests

test-integration:  ## Run the PostgreSQL tests (each class creates and drops its own database)
	dotnet test --project tests/WalletLedger.IntegrationTests

test-all: test test-integration  ## Run unit and integration tests

lint:  ## Check formatting and analyzer rules
	dotnet format --verify-no-changes

format:  ## Apply formatting and analyzer fixes
	dotnet format

clean:  ## Remove build output
	rm -rf src/*/bin src/*/obj tests/*/bin tests/*/obj TestResults
