using System.ComponentModel.DataAnnotations;
using WalletLedger.Core.Domain;

namespace WalletLedger.Api;

// Request and response shapes. Amounts are always whole cents ("minor units"), so clients never send decimals.

internal static class Limits
{
    /// <summary>R1 billion per movement: far above real use, and low enough that totals cannot overflow.</summary>
    public const long MaxAmountMinor = 100_000_000_000;
    public const int MaxPageSize = 200;
    public const string PrintableText = @"^[^\p{C}]*$";
}

public sealed record OpenWalletRequest(
    [property: Required, StringLength(150), RegularExpression(Limits.PrintableText)] string OwnerName,
    [property: Required, AllowedValues(Currencies.Zar, Currencies.Czk)] string Currency = Currencies.Zar);

/// <summary>A deposit or a withdrawal.</summary>
public sealed record MoveMoneyRequest(
    [property: Required] Guid? WalletId,
    [property: Range(1, Limits.MaxAmountMinor)] long AmountMinor,
    [property: Required, StringLength(100), RegularExpression(Limits.PrintableText)] string Reference,
    DateOnly? ValueDate = null);

public sealed record TransferRequest(
    [property: Required] Guid? FromWalletId,
    [property: Required] Guid? ToWalletId,
    [property: Range(1, Limits.MaxAmountMinor)] long AmountMinor,
    [property: Required, StringLength(100), RegularExpression(Limits.PrintableText)] string Reference,
    DateOnly? ValueDate = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FromWalletId == ToWalletId)
        {
            yield return new ValidationResult("A transfer needs two different wallets.", [nameof(ToWalletId)]);
        }
    }
}

public sealed record ReversalRequest(
    [property: Required, StringLength(100), RegularExpression(Limits.PrintableText)] string Reference,
    DateOnly? ValueDate = null);

public sealed record StatementLineRequest(
    [property: Required, StringLength(100)] string Reference,
    [property: Range(-Limits.MaxAmountMinor, Limits.MaxAmountMinor)] long AmountMinor);

/// <summary>A bank statement for the settlement account. Money received is positive, money paid out is negative.</summary>
public sealed record SettlementStatementRequest(
    [property: Required, AllowedValues(Currencies.Zar, Currencies.Czk)] string Currency,
    DateOnly From,
    DateOnly To,
    [property: Required, MaxLength(100_000)] IReadOnlyList<StatementLineRequest> Lines) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (To < From)
        {
            yield return new ValidationResult("The end date is before the start date.", [nameof(To)]);
        }
    }
}

public sealed record WalletResponse(
    Guid Id, string OwnerName, string Currency, WalletStatus Status, long BalanceMinor, DateTimeOffset CreatedAt)
{
    public static WalletResponse From(Wallet wallet) =>
        new(wallet.Id, wallet.OwnerName, wallet.Currency, wallet.Status, wallet.BalanceMinor, wallet.CreatedAt);
}

public sealed record PostingResponse(Guid AccountId, PostingDirection Direction, long AmountMinor, long? BalanceAfterMinor);

public sealed record EntryResponse(
    Guid Id,
    EntryType Type,
    string Currency,
    string Reference,
    DateOnly ValueDate,
    DateTimeOffset PostedAt,
    string PostedBy,
    Guid? ReversesEntryId,
    IReadOnlyList<PostingResponse> Postings)
{
    public static EntryResponse From(JournalEntry entry) => new(
        entry.Id,
        entry.Type,
        entry.Currency,
        entry.Reference,
        entry.ValueDate,
        entry.PostedAt,
        entry.PostedBy,
        entry.ReversesEntryId,
        [.. entry.Postings.OrderBy(posting => posting.LineNumber)
            .Select(posting => new PostingResponse(posting.AccountId, posting.Direction, posting.AmountMinor, posting.BalanceAfterMinor))]);
}

public sealed record StatementLineResponse(
    long Sequence,
    Guid EntryId,
    EntryType Type,
    string Reference,
    DateOnly ValueDate,
    DateTimeOffset PostedAt,
    PostingDirection Direction,
    long AmountMinor,
    long BalanceAfterMinor);

public sealed record BreakResponse(BreakType Type, string Subject, long ExpectedMinor, long ActualMinor);

public sealed record ReconciliationRunResponse(
    Guid Id, ReconciliationKind Kind, string RunBy, DateTimeOffset RanAt, long ItemsChecked, int BreakCount, IReadOnlyList<BreakResponse> Breaks)
{
    public static ReconciliationRunResponse From(ReconciliationRun run) => new(
        run.Id,
        run.Kind,
        run.RunBy,
        run.RanAt,
        run.ItemsChecked,
        run.Breaks.Count,
        [.. run.Breaks.Select(item => new BreakResponse(item.Type, item.Subject, item.ExpectedMinor, item.ActualMinor))]);
}
