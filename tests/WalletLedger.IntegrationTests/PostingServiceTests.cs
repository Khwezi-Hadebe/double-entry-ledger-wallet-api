using Microsoft.EntityFrameworkCore;
using WalletLedger.Core.Domain;
using WalletLedger.Core.Services;

namespace WalletLedger.IntegrationTests;

public sealed class PostingServiceTests(LedgerDatabaseFixture database) : IClassFixture<LedgerDatabaseFixture>
{
    [Fact]
    public async Task Deposit_debits_settlement_and_credits_the_wallet()
    {
        var walletId = await database.OpenWalletAsync();

        var outcome = await database.PostAsync(new DepositCommand(walletId, 2_500, "EFT 1"));

        Assert.Equal(2_500, (await database.GetWalletAsync(walletId)).BalanceMinor);
        Assert.Collection(
            outcome.Entry!.Postings,
            debit => Assert.Equal((Currencies.SettlementAccountId(Currencies.Zar), PostingDirection.Debit), (debit.AccountId, debit.Direction)),
            credit => Assert.Equal((walletId, PostingDirection.Credit), (credit.AccountId, credit.Direction)));
    }

    [Fact]
    public async Task Withdrawal_beyond_the_balance_is_declined_and_moves_nothing()
    {
        var walletId = await database.OpenWalletAsync(1_000);

        var outcome = await database.PostAsync(new WithdrawCommand(walletId, 1_001, "ATM"));

        Assert.Equal(DeclineReason.InsufficientFunds, outcome.Decline);
        Assert.Equal(1_000, (await database.GetWalletAsync(walletId)).BalanceMinor);
    }

    [Fact]
    public async Task Transfer_between_currencies_is_declined()
    {
        var rand = await database.OpenWalletAsync(1_000);
        var koruna = await database.OpenWalletAsync(currency: Currencies.Czk);

        Assert.Equal(DeclineReason.CurrencyMismatch, (await database.PostAsync(new TransferCommand(rand, koruna, 100, "x"))).Decline);
    }

    [Fact]
    public async Task Retry_with_the_same_key_returns_the_original_entry()
    {
        var walletId = await database.OpenWalletAsync();
        var command = new DepositCommand(walletId, 700, "EFT 2");

        var first = await database.PostAsync(command, "retry-me");
        var second = await database.PostAsync(command, "retry-me");

        Assert.False(first.Replayed);
        Assert.True(second.Replayed);
        Assert.Equal(first.Entry!.Id, second.Entry!.Id);
        Assert.Equal(700, (await database.GetWalletAsync(walletId)).BalanceMinor);
    }

    [Fact]
    public async Task Decline_is_remembered_even_if_the_wallet_could_pay_later()
    {
        var walletId = await database.OpenWalletAsync();
        var command = new WithdrawCommand(walletId, 100, "ATM");

        await database.PostAsync(command, "declined-key");
        await database.PostAsync(new DepositCommand(walletId, 500, "top up"));
        var retry = await database.PostAsync(command, "declined-key");

        Assert.Equal((DeclineReason.InsufficientFunds, true), (retry.Decline, retry.Replayed));
        Assert.Equal(500, (await database.GetWalletAsync(walletId)).BalanceMinor);
    }

    [Fact]
    public async Task Reusing_a_key_for_a_different_request_is_refused()
    {
        var walletId = await database.OpenWalletAsync();
        await database.PostAsync(new DepositCommand(walletId, 100, "first"), "reused-key");

        await Assert.ThrowsAsync<IdempotencyKeyReusedException>(() =>
            database.PostAsync(new DepositCommand(walletId, 200, "first"), "reused-key"));
    }

    [Fact]
    public async Task Two_clients_can_use_the_same_key()
    {
        var walletId = await database.OpenWalletAsync();
        var command = new DepositCommand(walletId, 100, "same");

        await database.PostAsync(command, "shared-key", "client-a");
        await database.PostAsync(command, "shared-key", "client-b");

        Assert.Equal(200, (await database.GetWalletAsync(walletId)).BalanceMinor);
    }

    [Fact]
    public async Task Failed_request_does_not_use_up_its_key()
    {
        var command = new DepositCommand(Guid.NewGuid(), 100, "unknown wallet");

        await Assert.ThrowsAsync<WalletNotFoundException>(() => database.PostAsync(command, "unknown"));

        await using var context = database.CreateContext();
        Assert.False(await context.IdempotencyKeys.AnyAsync(record => record.Key == "unknown", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Reversal_restores_the_balances_and_can_happen_only_once()
    {
        var from = await database.OpenWalletAsync(1_000);
        var to = await database.OpenWalletAsync();
        var transfer = await database.PostAsync(new TransferCommand(from, to, 400, "lunch"));

        var reversal = await database.PostAsync(new ReverseCommand(transfer.Entry!.Id, "wrong person"));
        var again = await database.PostAsync(new ReverseCommand(transfer.Entry.Id, "wrong person"));
        var reverseTheReversal = await database.PostAsync(new ReverseCommand(reversal.Entry!.Id, "undo"));

        Assert.Equal(transfer.Entry.Id, reversal.Entry.ReversesEntryId);
        Assert.Equal(1_000, (await database.GetWalletAsync(from)).BalanceMinor);
        Assert.Equal(0, (await database.GetWalletAsync(to)).BalanceMinor);
        Assert.Equal(DeclineReason.AlreadyReversed, again.Decline);
        Assert.Equal(DeclineReason.ReversalNotAllowed, reverseTheReversal.Decline);
    }

    [Fact]
    public async Task Reversal_is_declined_when_the_money_has_been_spent()
    {
        var walletId = await database.OpenWalletAsync();
        var deposit = await database.PostAsync(new DepositCommand(walletId, 300, "EFT"));
        await database.PostAsync(new WithdrawCommand(walletId, 200, "ATM"));

        var reversal = await database.PostAsync(new ReverseCommand(deposit.Entry!.Id, "bounced"));

        Assert.Equal(DeclineReason.InsufficientFunds, reversal.Decline);
    }

    [Fact]
    public async Task Audit_trail_records_posted_and_declined_attempts_and_cannot_be_edited()
    {
        var walletId = await database.OpenWalletAsync();
        await database.PostAsync(new DepositCommand(walletId, 100, "in"));
        await database.PostAsync(new WithdrawCommand(walletId, 900, "too much"));

        await using var context = database.CreateContext();
        var actions = await context.AuditEvents.Where(audit => audit.EntityId == walletId)
            .OrderBy(audit => audit.Id).Select(audit => audit.Action).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["wallet.opened", "deposit.posted", "withdrawal.declined"], actions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => database.ExecuteSqlAsync("DELETE FROM audit_events"));
    }
}
