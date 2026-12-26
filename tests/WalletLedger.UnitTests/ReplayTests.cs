using WalletLedger.Replay;

namespace WalletLedger.UnitTests;

public sealed class ReplayTests
{
    private static readonly DateOnly Day = new(1995, 6, 1);

    [Theory]
    [InlineData("""695247;2378;930101;"PRIJEM";"VKLAD";700.50;700.50;"";;""", 70_050)]
    [InlineData("""695248;2378;930101;"VYDAJ";"VYBER";200.00;500.50;"";;""", -20_000)]
    [InlineData("""695249;2378;930101;"VYBER";"VYBER";200.00;300.50;"";;""", -20_000)]
    public void Only_prijem_is_money_in(string line, long expectedAmount)
    {
        var transaction = BankTransaction.Parse(line);

        Assert.Equal(expectedAmount, transaction.AmountMinor);
        Assert.Equal(new DateOnly(1993, 1, 1), transaction.Date);
        Assert.Equal(2378, transaction.AccountId);
    }

    [Fact]
    public void Day_matches_any_balance_the_bank_printed_that_day()
    {
        BankTransaction[] bank = [new(1, 1, Day, 100, 5_000), new(2, 1, Day, -50, 9_000)];

        var result = BalanceComparer.Compare(bank, new Dictionary<DateOnly, long> { [Day] = 5_100 });

        Assert.Equal(new BalanceComparison(1, 1, 100), result);
    }

    [Fact]
    public void Difference_above_the_tolerance_is_not_a_match()
    {
        BankTransaction[] bank = [new(1, 1, Day, 100, 5_000)];

        var result = BalanceComparer.Compare(bank, new Dictionary<DateOnly, long> { [Day] = 5_201 });

        Assert.Equal(new BalanceComparison(1, 0, 201), result);
    }
}
