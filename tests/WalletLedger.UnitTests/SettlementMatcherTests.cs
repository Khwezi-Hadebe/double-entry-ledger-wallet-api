using WalletLedger.Core.Domain;
using WalletLedger.Core.Reconciliation;

namespace WalletLedger.UnitTests;

public sealed class SettlementMatcherTests
{
    [Fact]
    public void Identical_lines_have_no_breaks_whatever_their_order() =>
        Assert.Empty(SettlementMatcher.FindBreaks([new("a", 100), new("b", -50)], [new("b", -50), new("a", 100)]));

    [Fact]
    public void Each_kind_of_difference_is_reported_once()
    {
        SettlementLine[] ledger = [new("matched", 100), new("wrong-amount", 200), new("only-in-ledger", 300)];
        SettlementLine[] bank = [new("matched", 100), new("wrong-amount", 250), new("only-at-bank", -400)];

        var breaks = SettlementMatcher.FindBreaks(ledger, bank).ToDictionary(item => item.Type);

        Assert.Equal(3, breaks.Count);
        Assert.Equal(("wrong-amount", 250L, 200L), Describe(breaks[BreakType.AmountMismatch]));
        Assert.Equal(("only-in-ledger", 0L, 300L), Describe(breaks[BreakType.MissingAtBank]));
        Assert.Equal(("only-at-bank", -400L, 0L), Describe(breaks[BreakType.MissingInLedger]));
    }

    [Fact]
    public void Payment_booked_twice_shows_up_as_an_amount_mismatch()
    {
        var item = Assert.Single(SettlementMatcher.FindBreaks([new("a", 100), new("a", 100)], [new("a", 100)]));

        Assert.Equal((BreakType.AmountMismatch, 200L), (item.Type, item.ActualMinor));
    }

    private static (string Subject, long Expected, long Actual) Describe(ReconciliationBreak item) =>
        (item.Subject, item.ExpectedMinor, item.ActualMinor);
}
