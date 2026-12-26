using WalletLedger.Core.Domain;
using WalletLedger.Core.Reconciliation;
using WalletLedger.Core.Services;

namespace WalletLedger.IntegrationTests;

/// <summary>Damages the ledger on purpose and checks that reconciliation notices.</summary>
public sealed class ReconciliationTests(LedgerDatabaseFixture database) : IClassFixture<LedgerDatabaseFixture>
{
    [Fact]
    public async Task Edited_wallet_balance_is_found()
    {
        var walletId = await database.OpenWalletAsync(1_000);

        await database.ExecuteSqlAsync($"UPDATE wallets SET balance_minor = 9999 WHERE id = '{walletId}'");

        var item = Assert.Single(await BreaksForAsync(walletId));
        Assert.Equal((BreakType.WalletBalanceMismatch, 1_000L, 9_999L), (item.Type, item.ExpectedMinor, item.ActualMinor));
    }

    [Fact]
    public async Task Posting_edited_behind_the_triggers_is_found()
    {
        var walletId = await database.OpenWalletAsync(1_000);
        var deposit = await database.PostAsync(new DepositCommand(walletId, 500, "EFT"));

        // Replica mode switches triggers off, which only a database superuser can do.
        await database.ExecuteSqlAsync(
            $"""
            SET session_replication_role = replica;
            UPDATE postings SET amount_minor = 5000 WHERE entry_id = '{deposit.Entry!.Id}' AND account_id = '{walletId}';
            """);

        Assert.Equal(
            [BreakType.WalletBalanceMismatch, BreakType.WalletHistoryBroken],
            (await BreaksForAsync(walletId)).Select(item => item.Type));
        Assert.Contains(await BreaksForAsync(deposit.Entry.Id), item => item.Type == BreakType.EntryNotBalanced);
    }

    [Fact]
    public async Task Settlement_statement_is_matched_by_reference_within_its_dates()
    {
        var walletId = await database.OpenWalletAsync(currency: Currencies.Czk);
        var day = new DateOnly(1995, 6, 1);
        await database.PostAsync(new DepositCommand(walletId, 1_000, "bank-1", day));
        await database.PostAsync(new WithdrawCommand(walletId, 400, "bank-2", day));
        await database.PostAsync(new DepositCommand(walletId, 50, "bank-3", day));
        await database.PostAsync(new DepositCommand(walletId, 70, "next-day", day.AddDays(1)));

        await using var context = database.CreateContext();
        var run = await new ReconciliationService(context, TimeProvider.System).CheckSettlementAsync(
            new SettlementStatement(Currencies.Czk, day, day, [new("bank-1", 1_000), new("bank-2", -450), new("bank-4", 20)]),
            "test-client",
            TestContext.Current.CancellationToken);

        Assert.Equal(4, run.ItemsChecked);
        Assert.Equal(
            [("bank-2", BreakType.AmountMismatch), ("bank-3", BreakType.MissingAtBank), ("bank-4", BreakType.MissingInLedger)],
            run.Breaks.Select(item => (item.Subject, item.Type)).Order());
    }

    [Fact]
    public async Task Trial_balance_has_equal_debits_and_credits()
    {
        // Koruna, because the tests above deliberately damage the rand side.
        var walletId = await database.OpenWalletAsync(1_000, Currencies.Czk);
        await database.PostAsync(new WithdrawCommand(walletId, 300, "ATM"));

        await using var context = database.CreateContext();
        var lines = await new ReconciliationService(context, TimeProvider.System).GetTrialBalanceAsync(TestContext.Current.CancellationToken);

        var koruna = lines.Where(line => line.Currency == Currencies.Czk).ToList();
        Assert.Equal([AccountType.Asset, AccountType.Liability], koruna.Select(line => line.AccountType));
        Assert.True(koruna.Sum(line => line.DebitsMinor) >= 1_300);
        Assert.Equal(koruna.Sum(line => line.DebitsMinor), koruna.Sum(line => line.CreditsMinor));
    }

    private async Task<List<ReconciliationBreak>> BreaksForAsync(Guid subject) =>
        [.. (await database.CheckLedgerAsync()).Breaks.Where(item => item.Subject == subject.ToString())];
}
