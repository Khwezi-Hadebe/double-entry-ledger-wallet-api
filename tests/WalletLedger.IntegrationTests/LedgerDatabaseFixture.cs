using Microsoft.EntityFrameworkCore;
using Npgsql;
using WalletLedger.Core.Data;
using WalletLedger.Core.Domain;
using WalletLedger.Core.Reconciliation;
using WalletLedger.Core.Services;

namespace WalletLedger.IntegrationTests;

/// <summary>
/// Creates a throwaway, fully migrated PostgreSQL database for one test class and drops it afterwards.
/// Set LEDGER_TEST_CONNECTION if your server needs a host, user or password.
/// </summary>
public sealed class LedgerDatabaseFixture : IAsyncLifetime
{
    public LedgerDatabaseFixture()
    {
        var server = Environment.GetEnvironmentVariable("LEDGER_TEST_CONNECTION") ?? "Host=localhost";
        ConnectionString = new NpgsqlConnectionStringBuilder(server)
        {
            Database = $"double_entry_ledger_wallet_api_test_{Guid.NewGuid():N}"[..50],
            MaxPoolSize = 20,
        }.ConnectionString;
    }

    public string ConnectionString { get; }

    public LedgerDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<LedgerDbContext>();
        options.UseLedgerDatabase(ConnectionString);
        return new LedgerDbContext(options.Options);
    }

    /// <summary>Runs a posting the way the API does: on its own context and connection.</summary>
    public async Task<PostingOutcome> PostAsync(PostingCommand command, string? idempotencyKey = null, string clientId = "test-client")
    {
        await using var context = CreateContext();
        var service = new PostingService(context, TimeProvider.System);
        return await service.ExecuteAsync(command, new IdempotentCaller(clientId, idempotencyKey ?? Guid.NewGuid().ToString()));
    }

    public async Task<Guid> OpenWalletAsync(long balanceMinor = 0, string currency = Currencies.Zar)
    {
        await using var context = CreateContext();
        var wallet = await new WalletService(context, TimeProvider.System).OpenAsync("Test owner", currency, "test-client");
        if (balanceMinor > 0)
        {
            await PostAsync(new DepositCommand(wallet.Id, balanceMinor, "opening deposit"));
        }

        return wallet.Id;
    }

    public async Task<Wallet> GetWalletAsync(Guid walletId)
    {
        await using var context = CreateContext();
        return await context.Wallets.AsNoTracking().SingleAsync(wallet => wallet.Id == walletId);
    }

    public async Task<ReconciliationRun> CheckLedgerAsync()
    {
        await using var context = CreateContext();
        return await new ReconciliationService(context, TimeProvider.System).CheckLedgerAsync("test-client");
    }

    /// <summary>
    /// Holds the wallet's row lock while the requests start, and lets go once enough of them are waiting for it.
    /// This guarantees that they overlap instead of hoping that the timing works out.
    /// </summary>
    public async Task<T> RaceForWalletAsync<T>(Guid walletId, int minimumWaiting, Func<Task<T>> startRequests)
    {
        await using var blocker = CreateContext();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlAsync($"SELECT 1 FROM wallets WHERE id = {walletId} FOR UPDATE");

        // Connect before the requests use up the connection pool.
        await using var observer = CreateContext();
        await observer.Database.OpenConnectionAsync();

        var requests = startRequests();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (await CountSessionsWaitingForLocksAsync(observer) < minimumWaiting)
        {
            await Task.Delay(20, timeout.Token);
        }

        await transaction.RollbackAsync();
        return await requests;
    }

    private static Task<int> CountSessionsWaitingForLocksAsync(LedgerDbContext context) =>
        context.Database.SqlQuery<int>(
            $"""
            SELECT count(*)::int AS "Value"
            FROM pg_stat_activity
            WHERE datname = current_database() AND wait_event_type = 'Lock'
            """).SingleAsync();

    public async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask InitializeAsync()
    {
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await using var context = CreateContext();
        await context.Database.EnsureDeletedAsync();
    }
}
