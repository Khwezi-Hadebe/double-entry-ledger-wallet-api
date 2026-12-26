namespace WalletLedger.Core.Domain;

public enum WalletStatus
{
    Active,
    Frozen,
}

/// <summary>
/// A customer wallet: a liability account plus a stored balance that may never go below zero.
/// The stored balance is a cache of the postings. Reconciliation proves the two agree.
/// </summary>
public sealed class Wallet
{
    private Wallet()
    {
    }

    /// <summary>The wallet shares its id with its ledger account.</summary>
    public Guid Id { get; private set; }

    public Account Account { get; private set; } = null!;

    public string OwnerName { get; private set; } = "";

    public string Currency { get; private set; } = "";

    public WalletStatus Status { get; private set; }

    public long BalanceMinor { get; private set; }

    /// <summary>Number of postings so far. Each posting stores its own number, so gaps are detectable.</summary>
    public long LastSequence { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Wallet Open(string ownerName, string currency, DateTimeOffset now)
    {
        var id = Guid.CreateVersion7(now);
        return new Wallet
        {
            Id = id,
            Account = new Account(id, $"WALLET-{id:N}", $"Wallet: {ownerName}", AccountType.Liability, currency),
            OwnerName = ownerName,
            Currency = currency,
            Status = WalletStatus.Active,
            CreatedAt = now,
        };
    }

    public void Freeze() => Status = WalletStatus.Frozen;

    public void Unfreeze() => Status = WalletStatus.Active;

    /// <summary>Returns why money may not leave this wallet, or null when it may.</summary>
    public DeclineReason? CheckDebit(long amountMinor)
    {
        if (Status == WalletStatus.Frozen)
        {
            return DeclineReason.WalletFrozen;
        }

        return BalanceMinor < amountMinor ? DeclineReason.InsufficientFunds : null;
    }

    /// <summary>Returns why money may not enter this wallet, or null when it may.</summary>
    public DeclineReason? CheckCredit() =>
        Status == WalletStatus.Frozen ? DeclineReason.WalletFrozen : null;

    /// <summary>Moves the stored balance. Only <see cref="JournalEntry"/> calls this, so a balance never changes without a posting.</summary>
    internal void Apply(PostingDirection direction, long amountMinor)
    {
        // A wallet is a liability: crediting it means we owe the customer more.
        var newBalance = checked(BalanceMinor + (direction == PostingDirection.Credit ? amountMinor : -amountMinor));
        if (newBalance < 0)
        {
            throw new InvalidOperationException($"Wallet {Id} would go negative. Call {nameof(CheckDebit)} first.");
        }

        BalanceMinor = newBalance;
        LastSequence++;
    }
}
