using Microsoft.EntityFrameworkCore;
using WalletLedger.Core.Domain;
using WalletLedger.Core.Services;

namespace WalletLedger.IntegrationTests;

/// <summary>Races real PostgreSQL transactions against each other. Every test ends by reconciling the whole ledger.</summary>
public sealed class ConcurrencyTests(LedgerDatabaseFixture database) : IClassFixture<LedgerDatabaseFixture>
{
    [Fact]
    public async Task Parallel_withdrawals_cannot_spend_the_same_money_twice()
    {
        var walletId = await database.OpenWalletAsync(10_000);

        var outcomes = await database.RaceForWalletAsync(
            walletId,
            minimumWaiting: 10,
            () => RunInParallelAsync(50, _ => database.PostAsync(new WithdrawCommand(walletId, 3_000, "race"))));

        Assert.Equal(3, outcomes.Count(outcome => outcome.Entry is not null));
        Assert.Equal(47, outcomes.Count(outcome => outcome.Decline == DeclineReason.InsufficientFunds));
        Assert.Equal(1_000, (await database.GetWalletAsync(walletId)).BalanceMinor);
        await AssertLedgerReconcilesAsync();
    }

    [Fact]
    public async Task Parallel_retries_with_one_key_pay_once()
    {
        var walletId = await database.OpenWalletAsync(10_000);
        var command = new WithdrawCommand(walletId, 1_000, "impatient customer");

        var outcomes = await RunInParallelAsync(20, _ => database.PostAsync(command, "one-key"));

        Assert.Single(outcomes, outcome => !outcome.Replayed);
        Assert.Single(outcomes.Select(outcome => outcome.Entry!.Id).Distinct());
        Assert.Equal(9_000, (await database.GetWalletAsync(walletId)).BalanceMinor);
        await AssertLedgerReconcilesAsync();
    }

    [Fact]
    public async Task Opposite_transfers_do_not_deadlock()
    {
        var first = await database.OpenWalletAsync(100_000);
        var second = await database.OpenWalletAsync(100_000);

        var outcomes = await RunInParallelAsync(60, i => database.PostAsync(
            i % 2 == 0 ? new TransferCommand(first, second, 100, "ping") : new TransferCommand(second, first, 100, "pong")));

        Assert.All(outcomes, outcome => Assert.NotNull(outcome.Entry));
        Assert.Equal(100_000, (await database.GetWalletAsync(first)).BalanceMinor);
        Assert.Equal(100_000, (await database.GetWalletAsync(second)).BalanceMinor);
        await AssertLedgerReconcilesAsync();
    }

    [Fact]
    public async Task Parallel_reversals_of_one_entry_succeed_once()
    {
        var walletId = await database.OpenWalletAsync();
        var deposit = await database.PostAsync(new DepositCommand(walletId, 1_000, "EFT"));
        await database.PostAsync(new DepositCommand(walletId, 5_000, "other money"));

        var outcomes = await RunInParallelAsync(10, _ => database.PostAsync(new ReverseCommand(deposit.Entry!.Id, "bounced")));

        Assert.Single(outcomes, outcome => outcome.Entry is not null);
        Assert.Equal(9, outcomes.Count(outcome => outcome.Decline == DeclineReason.AlreadyReversed));
        Assert.Equal(5_000, (await database.GetWalletAsync(walletId)).BalanceMinor);
        await AssertLedgerReconcilesAsync();
    }

    [Fact]
    public async Task Random_transfers_conserve_money_and_reconcile_while_running()
    {
        const int walletCount = 5;
        var wallets = new List<Guid>();
        for (var i = 0; i < walletCount; i++)
        {
            wallets.Add(await database.OpenWalletAsync(20_000));
        }

        var random = new Random(17);
        var transfers = Enumerable.Range(0, 200).Select(_ =>
        {
            var from = random.Next(walletCount);
            var to = (from + random.Next(1, walletCount)) % walletCount;
            return new TransferCommand(wallets[from], wallets[to], random.Next(1, 15_000), "random");
        }).ToList();

        var load = RunInParallelAsync(transfers.Count, i => database.PostAsync(transfers[i]));
        while (!load.IsCompleted)
        {
            await AssertLedgerReconcilesAsync();
        }

        await load;
        await using var context = database.CreateContext();
        var total = await context.Wallets.Where(wallet => wallets.Contains(wallet.Id))
            .SumAsync(wallet => wallet.BalanceMinor, TestContext.Current.CancellationToken);
        Assert.Equal(walletCount * 20_000, total);
        await AssertLedgerReconcilesAsync();
    }

    private static Task<T[]> RunInParallelAsync<T>(int count, Func<int, Task<T>> action) =>
        Task.WhenAll(Enumerable.Range(0, count).Select(i => Task.Run(() => action(i))));

    private async Task AssertLedgerReconcilesAsync() => Assert.Empty((await database.CheckLedgerAsync()).Breaks);
}
