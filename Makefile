# Double-Entry Ledger and Wallet API: common commands. Run `make help` for the list.

API := src/WalletLedger.Api

.PHONY: help setup run test lint format clean

help:  ## Show this help
	@grep -E '^[a-z-]+:.*## ' $(MAKEFILE_LIST) | awk 'BEGIN {FS = ":.*## "}; {printf "  %-18s %s\n", $$1, $$2}'

setup:  ## Restore tools and NuGet packages, then build
	dotnet tool restore
	dotnet restore
	dotnet build --no-restore

run:  ## Start the API on http://localhost:5080
	dotnet run --project $(API)

test:  ## Run the tests
	dotnet test

lint:  ## Check formatting and analyzer rules
	dotnet format --verify-no-changes

format:  ## Apply formatting and analyzer fixes
	dotnet format

clean:  ## Remove build output
	rm -rf src/*/bin src/*/obj tests/*/bin tests/*/obj TestResults
