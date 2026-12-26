namespace WalletLedger.Replay;

/// <summary>How many account-days agree with the bank, and the largest difference seen.</summary>
public sealed record BalanceComparison(int DaysCompared, int DaysMatched, long LargestDifferenceMinor);

/// <summary>Compares the ledger's end-of-day balances with the balances the bank printed for the same days.</summary>
public static class BalanceComparer
{
    /// <summary>The bank rounded interest when it printed it, so balances drift by less than two koruna over six years.</summary>
    public const long ToleranceMinor = 200;

    /// <param name="bankTransactions">The bank's rows for one account.</param>
    /// <param name="ledgerBalances">The ledger's balance at the end of each day that has postings.</param>
    /// <remarks>
    /// The bank's file does not say which row of a day came last, so a day matches when the ledger's closing balance
    /// is within the tolerance of any balance the bank printed that day.
    /// </remarks>
    public static BalanceComparison Compare(
        IEnumerable<BankTransaction> bankTransactions, IReadOnlyDictionary<DateOnly, long> ledgerBalances)
    {
        var differences = bankTransactions
            .GroupBy(transaction => transaction.Date)
            .Where(day => ledgerBalances.ContainsKey(day.Key))
            .Select(day => day.Min(transaction => Math.Abs(transaction.BalanceMinor - ledgerBalances[day.Key])))
            .ToList();
        return new BalanceComparison(
            differences.Count,
            differences.Count(difference => difference <= ToleranceMinor),
            differences.DefaultIfEmpty().Max());
    }
}
