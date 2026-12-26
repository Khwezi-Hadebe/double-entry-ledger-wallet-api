# Double-Entry Ledger and Wallet API: common commands. Run `make help` for the list.

API  := src/WalletLedger.Api
CORE := src/WalletLedger.Core
# Loads .env when there is one. The app itself only reads environment variables and appsettings.
WITH_ENV := set -a; [ ! -f .env ] || . ./.env; set +a;

.PHONY: help setup migrate run test test-integration test-all lint format clean

help:  ## Show this help
	@grep -E '^[a-z-]+:.*## ' $(MAKEFILE_LIST) | awk 'BEGIN {FS = ":.*## "}; {printf "  %-18s %s\n", $$1, $$2}'

setup:  ## Restore tools and NuGet packages, then build
	dotnet tool restore
	dotnet restore
	dotnet build --no-restore

migrate:  ## Create or upgrade the double_entry_ledger_wallet_api database
	$(WITH_ENV) dotnet ef database update --project $(CORE)

run:  ## Start the API on http://localhost:5080
	$(WITH_ENV) dotnet run --project $(API)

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
