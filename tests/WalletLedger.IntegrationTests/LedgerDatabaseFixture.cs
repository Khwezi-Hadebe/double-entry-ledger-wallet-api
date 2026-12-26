using Microsoft.EntityFrameworkCore;
using Npgsql;
using WalletLedger.Core.Data;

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
