using Microsoft.EntityFrameworkCore;
using Npgsql;
using WalletLedger.Core.Data;
using WalletLedger.Core.Domain;

namespace WalletLedger.IntegrationTests;

/// <summary>Proves the database protects the books by itself, without help from the application code.</summary>
public sealed class SchemaTests(LedgerDatabaseFixture database) : IClassFixture<LedgerDatabaseFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Balanced_entry_round_trips_with_its_postings()
    {
        var (walletId, entryId) = await SeedDepositAsync(5_000);

        await using var context = database.CreateContext();
        var wallet = await context.Wallets.SingleAsync(w => w.Id == walletId, TestContext.Current.CancellationToken);
        var entry = await context.JournalEntries.Include(e => e.Postings)
            .SingleAsync(e => e.Id == entryId, TestContext.Current.CancellationToken);

        Assert.Equal(5_000, wallet.BalanceMinor);
        Assert.Equal(2, entry.Postings.Count);
    }

    [Theory]
    [InlineData("UPDATE postings SET amount_minor = amount_minor + 1")]
    [InlineData("DELETE FROM postings")]
    [InlineData("UPDATE journal_entries SET reference = 'edited'")]
    [InlineData("TRUNCATE journal_entries CASCADE")]
    public async Task Journal_cannot_be_edited(string sql)
    {
        await SeedDepositAsync(1_000);

        var error = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteSqlAsync(sql));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, error.SqlState);
    }

    [Fact]
    public async Task Unbalanced_entry_fails_at_commit()
    {
        var entryId = Guid.CreateVersion7();
        var sql = $"""
            BEGIN;
            INSERT INTO journal_entries (id, type, currency, reference, value_date, posted_at, posted_by)
            VALUES ('{entryId}', 'Deposit', 'ZAR', 'one-sided', '2026-03-02', now(), 'test');
            INSERT INTO postings (entry_id, line_number, account_id, direction, amount_minor)
            VALUES ('{entryId}', 1, '{Currencies.SettlementAccountId(Currencies.Zar)}', 'Debit', 100);
            COMMIT;
            """;

        var error = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteSqlAsync(sql));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Contains("is not balanced", error.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wallet_balance_cannot_go_negative()
    {
        var (walletId, _) = await SeedDepositAsync(1_000);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            database.ExecuteSqlAsync($"UPDATE wallets SET balance_minor = -1 WHERE id = '{walletId}'"));

        Assert.Equal("ck_wallets_balance_not_negative", error.ConstraintName);
    }

    [Fact]
    public async Task Model_has_no_changes_missing_from_the_migrations()
    {
        await using var context = database.CreateContext();

        Assert.False(context.Database.HasPendingModelChanges());
    }

    private async Task<(Guid WalletId, Guid EntryId)> SeedDepositAsync(long amountMinor)
    {
        await using var context = database.CreateContext();
        var wallet = Wallet.Open("Schema test", Currencies.Zar, Now);
        var entry = JournalEntry.Post(
            new EntryDetails(EntryType.Deposit, Currencies.Zar, "seed", new DateOnly(2026, 3, 2), Now, "test"),
            PostingLine.DebitSettlement(Currencies.Zar, amountMinor),
            PostingLine.Credit(wallet, amountMinor));
        context.AddRange(wallet, entry);
        await context.SaveChangesAsync();
        return (wallet.Id, entry.Id);
    }
}
