using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace WalletLedger.Core.Data;

/// <summary>The single place that decides how EF Core talks to PostgreSQL.</summary>
public static class LedgerDatabase
{
    public const string DefaultConnectionString = "Host=localhost;Database=double_entry_ledger_wallet_api";

    public static DbContextOptionsBuilder UseLedgerDatabase(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
}

/// <summary>Lets <c>dotnet ef</c> create a context without starting the API.</summary>
internal sealed class LedgerDbContextFactory : IDesignTimeDbContextFactory<LedgerDbContext>
{
    public LedgerDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Ledger")
            ?? LedgerDatabase.DefaultConnectionString;
        var options = new DbContextOptionsBuilder<LedgerDbContext>();
        options.UseLedgerDatabase(connectionString);
        return new LedgerDbContext(options.Options);
    }
}
