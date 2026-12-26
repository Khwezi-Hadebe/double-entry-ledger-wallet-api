namespace WalletLedger.Core.Domain;

/// <summary>Business reasons for refusing to move money. These are normal outcomes, not errors.</summary>
public enum DeclineReason
{
    InsufficientFunds,
    WalletFrozen,
    CurrencyMismatch,
    AlreadyReversed,
    ReversalNotAllowed,
}
