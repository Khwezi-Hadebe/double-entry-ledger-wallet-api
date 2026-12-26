namespace WalletLedger.Core.Domain;

public enum PostingDirection
{
    Debit,
    Credit,
}

/// <summary>One side of a journal entry. Postings are append-only: the database rejects updates and deletes.</summary>
public sealed class Posting
{
    private Posting()
    {
    }

    internal Posting(JournalEntry entry, short lineNumber, PostingLine line)
    {
        EntryId = entry.Id;
        LineNumber = lineNumber;
        AccountId = line.AccountId;
        Direction = line.Direction;
        AmountMinor = line.AmountMinor;
        WalletSequence = line.Wallet?.LastSequence;
        BalanceAfterMinor = line.Wallet?.BalanceMinor;
    }

    public Guid EntryId { get; private set; }

    public short LineNumber { get; private set; }

    public Guid AccountId { get; private set; }

    public PostingDirection Direction { get; private set; }

    public long AmountMinor { get; private set; }

    /// <summary>Position in the wallet's history. Null for settlement accounts, which are not locked or sequenced.</summary>
    public long? WalletSequence { get; private set; }

    /// <summary>Wallet balance straight after this posting. Null for settlement accounts.</summary>
    public long? BalanceAfterMinor { get; private set; }
}
