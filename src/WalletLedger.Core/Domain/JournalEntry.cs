namespace WalletLedger.Core.Domain;

public enum EntryType
{
    Deposit,
    Withdrawal,
    Transfer,
    Reversal,
}

/// <summary>Descriptive fields of a journal entry, separate from the amounts being moved.</summary>
public sealed record EntryDetails(
    EntryType Type,
    string Currency,
    string Reference,
    DateOnly ValueDate,
    DateTimeOffset PostedAt,
    string PostedBy,
    Guid? ReversesEntryId = null);

/// <summary>A balanced, immutable money movement. Mistakes are corrected with a reversal, never an edit.</summary>
public sealed class JournalEntry
{
    private readonly List<Posting> _postings = [];

    private JournalEntry()
    {
    }

    public Guid Id { get; private set; }

    public EntryType Type { get; private set; }

    public string Currency { get; private set; } = "";

    /// <summary>The caller's own reference, such as the bank's transaction id. Used to match settlement statements.</summary>
    public string Reference { get; private set; } = "";

    /// <summary>The business date the money moved, which can differ from when it was posted.</summary>
    public DateOnly ValueDate { get; private set; }

    public DateTimeOffset PostedAt { get; private set; }

    public string PostedBy { get; private set; } = "";

    public Guid? ReversesEntryId { get; private set; }

    public IReadOnlyList<Posting> Postings => _postings;

    /// <summary>Checks that the lines balance, then applies them to the wallets and records the postings.</summary>
    /// <exception cref="ArgumentException">The lines are not a valid double entry.</exception>
    public static JournalEntry Post(EntryDetails details, params IReadOnlyList<PostingLine> lines)
    {
        EnsureBalanced(lines);

        var entry = new JournalEntry
        {
            Id = Guid.CreateVersion7(details.PostedAt),
            Type = details.Type,
            Currency = details.Currency,
            Reference = details.Reference,
            ValueDate = details.ValueDate,
            PostedAt = details.PostedAt,
            PostedBy = details.PostedBy,
            ReversesEntryId = details.ReversesEntryId,
        };

        foreach (var line in lines)
        {
            line.Wallet?.Apply(line.Direction, line.AmountMinor);
            entry._postings.Add(new Posting(entry, (short)(entry._postings.Count + 1), line));
        }

        return entry;
    }

    private static void EnsureBalanced(IReadOnlyList<PostingLine> lines)
    {
        if (lines.Count < 2)
        {
            throw new ArgumentException("A journal entry needs at least two lines.", nameof(lines));
        }

        if (lines.Any(line => line.AmountMinor <= 0))
        {
            throw new ArgumentException("Posting amounts must be positive.", nameof(lines));
        }

        var debits = lines.Where(line => line.Direction == PostingDirection.Debit).Sum(line => line.AmountMinor);
        var credits = lines.Where(line => line.Direction == PostingDirection.Credit).Sum(line => line.AmountMinor);
        if (debits != credits)
        {
            throw new ArgumentException($"Debits ({debits}) must equal credits ({credits}).", nameof(lines));
        }
    }
}
