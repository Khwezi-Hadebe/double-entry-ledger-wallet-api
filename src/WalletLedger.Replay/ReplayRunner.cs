using System.Collections.Concurrent;
using System.Diagnostics;

namespace WalletLedger.Replay;

/// <summary>Sends real bank transactions through the API, then checks the result against what the bank recorded.</summary>
internal sealed class ReplayRunner(LedgerClient ledger, TextWriter output)
{
    private const string Currency = "CZK";
    private const int ParallelAccounts = 16;

    private sealed record AccountResult(int Posted, int Declined, BalanceComparison Balances);

    public async Task RunAsync(int accountCount)
    {
        if (await ledger.HasPostingsInAsync(Currency))
        {
            throw new InvalidOperationException("The ledger already holds koruna postings. Run `make reset-db` before replaying again.");
        }

        var accounts = BankFile.ReadAccounts(accountCount);
        output.WriteLine($"Replaying {accounts.Values.Sum(rows => rows.Count):N0} transactions of {accounts.Count} accounts...");

        await ReplayAsync(accounts);
        await CheckLedgerAsync();
        await CheckSettlementAsync([.. accounts.Values.SelectMany(rows => rows).Select(row => (row.Reference, row.AmountMinor))]);
    }

    private async Task ReplayAsync(Dictionary<int, List<BankTransaction>> accounts)
    {
        var results = new ConcurrentBag<AccountResult>();
        var stopwatch = Stopwatch.StartNew();
        await Parallel.ForEachAsync(
            accounts,
            new ParallelOptions { MaxDegreeOfParallelism = ParallelAccounts },
            async (account, _) => results.Add(await ReplayAccountAsync(account.Key, account.Value)));

        var posted = results.Sum(result => result.Posted);
        var withoutDeclines = results.Where(result => result.Declined == 0).Select(result => result.Balances).ToList();
        output.WriteLine($"Posted {posted:N0}, declined {results.Sum(result => result.Declined):N0}, in {stopwatch.Elapsed.TotalSeconds:N0} s");
        output.WriteLine($"Accounts with a declined withdrawal (the bank let them overdraw): {results.Count(result => result.Declined > 0)}");
        output.WriteLine(
            $"Closing balances that match the bank, other accounts: {withoutDeclines.Sum(balances => balances.DaysMatched):N0} of "
            + $"{withoutDeclines.Sum(balances => balances.DaysCompared):N0} account-days");
        output.WriteLine($"Largest difference: {withoutDeclines.Max(balances => balances.LargestDifferenceMinor) / 100m:N2} CZK");
    }

    private async Task<AccountResult> ReplayAccountAsync(int accountId, List<BankTransaction> transactions)
    {
        var walletId = await ledger.OpenWalletAsync($"Berka account {accountId}", Currency);
        var posted = 0;
        foreach (var transaction in transactions)
        {
            posted += await ledger.PostAsync(walletId, transaction) ? 1 : 0;
        }

        var balances = BalanceComparer.Compare(transactions, await ledger.GetClosingBalancesAsync(walletId));
        return new AccountResult(posted, transactions.Count - posted, balances);
    }

    private async Task CheckLedgerAsync()
    {
        var result = await ledger.CheckLedgerAsync();
        output.WriteLine($"Ledger reconciliation: {result.ItemsChecked:N0} postings checked, {result.BreakCount} breaks");
    }

    private async Task CheckSettlementAsync(List<(string Reference, long AmountMinor)> bankLines)
    {
        output.WriteLine($"Settlement against the bank's file: {Describe(await ledger.CheckSettlementAsync(Currency, bankLines))}");

        // Damage a copy of the statement to prove that the check finds exactly what was changed.
        var damaged = bankLines.Skip(5).ToList();
        for (var i = 0; i < 3; i++)
        {
            damaged[i] = damaged[i] with { AmountMinor = damaged[i].AmountMinor + 100 };
        }

        damaged.AddRange([("not-ours-1", 5_000), ("not-ours-2", -7_500)]);
        output.WriteLine("Damaged copy (5 lines removed, 3 amounts changed, 2 lines added): "
            + Describe(await ledger.CheckSettlementAsync(Currency, damaged)));
    }

    private static string Describe(ReconciliationResult result)
    {
        var byType = result.Breaks.CountBy(item => item.Type).OrderBy(type => type.Key).Select(type => $"{type.Value} {type.Key}");
        return $"{result.BreakCount} breaks{(result.BreakCount == 0 ? "" : $" ({string.Join(", ", byType)})")}";
    }
}
