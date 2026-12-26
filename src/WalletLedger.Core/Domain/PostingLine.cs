namespace WalletLedger.Core.Domain;

/// <summary>A requested debit or credit, before it has been posted. Wallet is null for settlement accounts.</summary>
public sealed record PostingLine(Guid AccountId, Wallet? Wallet, PostingDirection Direction, long AmountMinor)
{
    public static PostingLine Debit(Wallet wallet, long amountMinor) =>
        new(wallet.Id, wallet, PostingDirection.Debit, amountMinor);

    public static PostingLine Credit(Wallet wallet, long amountMinor) =>
        new(wallet.Id, wallet, PostingDirection.Credit, amountMinor);

    public static PostingLine DebitSettlement(string currency, long amountMinor) =>
        new(Currencies.SettlementAccountId(currency), null, PostingDirection.Debit, amountMinor);

    public static PostingLine CreditSettlement(string currency, long amountMinor) =>
        new(Currencies.SettlementAccountId(currency), null, PostingDirection.Credit, amountMinor);
}
