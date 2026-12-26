using WalletLedger.Core.Domain;

namespace WalletLedger.UnitTests;

public sealed class WalletTests
{
    [Fact]
    public void New_wallet_is_active_and_empty()
    {
        var wallet = Open();

        Assert.Equal(WalletStatus.Active, wallet.Status);
        Assert.Equal(0, wallet.BalanceMinor);
        Assert.Equal(AccountType.Liability, wallet.Account.Type);
    }

    [Fact]
    public void Debit_beyond_the_balance_is_declined() =>
        Assert.Equal(DeclineReason.InsufficientFunds, Open().CheckDebit(1));

    [Fact]
    public void Frozen_wallet_declines_money_in_and_out_until_unfrozen()
    {
        var wallet = Open();

        wallet.Freeze();
        Assert.Equal(DeclineReason.WalletFrozen, wallet.CheckDebit(1));
        Assert.Equal(DeclineReason.WalletFrozen, wallet.CheckCredit());

        wallet.Unfreeze();
        Assert.Null(wallet.CheckCredit());
    }

    private static Wallet Open() => Wallet.Open("Owner", Currencies.Zar, DateTimeOffset.UnixEpoch);
}
