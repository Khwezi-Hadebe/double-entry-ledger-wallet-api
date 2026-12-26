namespace WalletLedger.Core.Domain;

public enum ReconciliationKind
{
    /// <summary>The ledger checked against itself.</summary>
    Ledger,

    /// <summary>The settlement account checked against the bank's statement.</summary>
    Settlement,
}

/// <summary>The stored result of one reconciliation, kept as evidence that the check was done.</summary>
public sealed class ReconciliationRun
{
    private readonly List<ReconciliationBreak> _breaks = [];

    private ReconciliationRun()
    {
    }

    public ReconciliationRun(
        ReconciliationKind kind, string runBy, DateTimeOffset ranAt, long itemsChecked, IEnumerable<ReconciliationBreak> breaks)
    {
        Id = Guid.CreateVersion7(ranAt);
        Kind = kind;
        RunBy = runBy;
        RanAt = ranAt;
        ItemsChecked = itemsChecked;
        _breaks.AddRange(breaks);
    }

    public Guid Id { get; private set; }

    public ReconciliationKind Kind { get; private set; }

    public string RunBy { get; private set; } = "";

    public DateTimeOffset RanAt { get; private set; }

    /// <summary>Postings checked (ledger) or distinct references compared (settlement).</summary>
    public long ItemsChecked { get; private set; }

    public IReadOnlyList<ReconciliationBreak> Breaks => _breaks;
}

public enum BreakType
{
    EntryNotBalanced,
    EntryCurrencyMismatch,
    WalletBalanceMismatch,
    WalletHistoryBroken,
    MissingInLedger,
    MissingAtBank,
    AmountMismatch,
}

/// <summary>One difference for a person to investigate. Subject is an entry id, wallet id or bank reference.</summary>
public sealed class ReconciliationBreak
{
    private ReconciliationBreak()
    {
    }

    public ReconciliationBreak(BreakType type, string subject, long expectedMinor, long actualMinor)
    {
        Type = type;
        Subject = subject;
        ExpectedMinor = expectedMinor;
        ActualMinor = actualMinor;
    }

    public long Id { get; private set; }

    public BreakType Type { get; private set; }

    public string Subject { get; private set; } = "";

    public long ExpectedMinor { get; private set; }

    public long ActualMinor { get; private set; }
}
