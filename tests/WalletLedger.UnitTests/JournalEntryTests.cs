using WalletLedger.Core.Domain;

namespace WalletLedger.UnitTests;

public sealed class JournalEntryTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.FromHours(2));
    private static readonly EntryDetails Details =
        new(EntryType.Transfer, Currencies.Zar, "test", new DateOnly(2026, 3, 2), Now, "unit-test");

    [Fact]
    public void Transfer_moves_both_balances_and_records_them_on_the_postings()
    {
        var sender = FundedWallet(10_000);
        var receiver = Wallet.Open("Receiver", Currencies.Zar, Now);

        var entry = JournalEntry.Post(Details, PostingLine.Debit(sender, 3_000), PostingLine.Credit(receiver, 3_000));

        Assert.Equal(7_000, sender.BalanceMinor);
        Assert.Equal(3_000, receiver.BalanceMinor);
        Assert.Collection(
            entry.Postings,
            debit => Assert.Equal((PostingDirection.Debit, 7_000L, 2L), (debit.Direction, debit.BalanceAfterMinor, debit.WalletSequence)),
            credit => Assert.Equal((PostingDirection.Credit, 3_000L, 1L), (credit.Direction, credit.BalanceAfterMinor, credit.WalletSequence)));
    }

    [Fact]
    public void Entry_with_unequal_sides_is_rejected_before_any_balance_moves()
    {
        var sender = FundedWallet(10_000);
        var receiver = Wallet.Open("Receiver", Currencies.Zar, Now);

        Assert.Throws<ArgumentException>(() =>
            JournalEntry.Post(Details, PostingLine.Debit(sender, 3_000), PostingLine.Credit(receiver, 2_999)));

        Assert.Equal(10_000, sender.BalanceMinor);
        Assert.Equal(0, receiver.BalanceMinor);
    }

    [Fact]
    public void Single_sided_entry_is_rejected() =>
        Assert.Throws<ArgumentException>(() => JournalEntry.Post(Details, PostingLine.DebitSettlement(Currencies.Zar, 100)));

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void Amounts_must_be_positive(long amount) =>
        Assert.Throws<ArgumentException>(() => JournalEntry.Post(
            Details,
            PostingLine.DebitSettlement(Currencies.Zar, amount),
            PostingLine.Credit(Wallet.Open("Owner", Currencies.Zar, Now), amount)));

    [Fact]
    public void Overdrawing_a_wallet_throws_even_if_the_caller_skipped_the_check()
    {
        var wallet = FundedWallet(100);

        Assert.Throws<InvalidOperationException>(() =>
            JournalEntry.Post(Details, PostingLine.Debit(wallet, 101), PostingLine.CreditSettlement(Currencies.Zar, 101)));
    }

    private static Wallet FundedWallet(long amountMinor)
    {
        var wallet = Wallet.Open("Sender", Currencies.Zar, Now);
        JournalEntry.Post(Details, PostingLine.DebitSettlement(Currencies.Zar, amountMinor), PostingLine.Credit(wallet, amountMinor));
        return wallet;
    }
}
