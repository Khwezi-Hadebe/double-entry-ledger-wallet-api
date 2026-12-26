using WalletLedger.Core.Domain;

namespace WalletLedger.Core.Reconciliation;

/// <summary>Money in (positive) or out (negative) of the settlement account, identified by a shared reference.</summary>
public sealed record SettlementLine(string Reference, long AmountMinor);

/// <summary>Compares the ledger's settlement postings with the lines on the bank's statement.</summary>
public static class SettlementMatcher
{
    public static IReadOnlyList<ReconciliationBreak> FindBreaks(
        IEnumerable<SettlementLine> ledgerLines, IEnumerable<SettlementLine> bankLines)
    {
        // Lines are totalled per reference, so a duplicate on one side shows up as an amount mismatch.
        var ledger = TotalByReference(ledgerLines);
        var bank = TotalByReference(bankLines);
        var breaks = new List<ReconciliationBreak>();

        foreach (var (reference, bankAmount) in bank)
        {
            if (!ledger.TryGetValue(reference, out var ledgerAmount))
            {
                breaks.Add(new ReconciliationBreak(BreakType.MissingInLedger, reference, bankAmount, 0));
            }
            else if (ledgerAmount != bankAmount)
            {
                breaks.Add(new ReconciliationBreak(BreakType.AmountMismatch, reference, bankAmount, ledgerAmount));
            }
        }

        foreach (var (reference, ledgerAmount) in ledger.Where(line => !bank.ContainsKey(line.Key)))
        {
            breaks.Add(new ReconciliationBreak(BreakType.MissingAtBank, reference, 0, ledgerAmount));
        }

        return breaks;
    }

    private static Dictionary<string, long> TotalByReference(IEnumerable<SettlementLine> lines) =>
        lines.GroupBy(line => line.Reference, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.AmountMinor), StringComparer.Ordinal);
}
