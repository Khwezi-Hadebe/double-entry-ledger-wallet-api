using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WalletLedger.Api.Security;
using WalletLedger.Core.Data;
using WalletLedger.Core.Domain;
using WalletLedger.Core.Services;

namespace WalletLedger.Api.Endpoints;

/// <summary>Everything an endpoint needs to move money safely. <see cref="IdempotencyKeyFilter"/> has already checked the key.</summary>
internal sealed record PostingContext(
    [property: FromHeader(Name = IdempotencyKeyFilter.HeaderName)] string? IdempotencyKey,
    PostingService Postings,
    ClaimsPrincipal User,
    HttpResponse Response,
    CancellationToken CancellationToken);

internal static class PostingEndpoints
{
    private const string ReplayedHeader = "Idempotency-Replayed";

    public static void MapPostingEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/entries/{entryId:guid}", GetEntryAsync).WithTags("Money movements").WithSummary("Get a journal entry and its postings");

        var movements = api.MapGroup("/").WithTags("Money movements").AddEndpointFilter<IdempotencyKeyFilter>();
        movements.MapPost("/deposits", DepositAsync).WithSummary("Pay money into a wallet");
        movements.MapPost("/withdrawals", WithdrawAsync).WithSummary("Pay money out of a wallet");
        movements.MapPost("/transfers", TransferAsync).WithSummary("Move money between two wallets");
        movements.MapPost("/entries/{entryId:guid}/reversal", ReverseAsync).WithSummary("Reverse an entry with a new, opposite entry")
            .RequireAuthorization(Policies.OperatorOnly);
    }

    private static Task<Results<Created<EntryResponse>, ProblemHttpResult>> DepositAsync(
        MoveMoneyRequest request, [AsParameters] PostingContext context) =>
        ExecuteAsync(new DepositCommand(request.WalletId!.Value, request.AmountMinor, request.Reference, request.ValueDate), context);

    private static Task<Results<Created<EntryResponse>, ProblemHttpResult>> WithdrawAsync(
        MoveMoneyRequest request, [AsParameters] PostingContext context) =>
        ExecuteAsync(new WithdrawCommand(request.WalletId!.Value, request.AmountMinor, request.Reference, request.ValueDate), context);

    private static Task<Results<Created<EntryResponse>, ProblemHttpResult>> TransferAsync(
        TransferRequest request, [AsParameters] PostingContext context) =>
        ExecuteAsync(
            new TransferCommand(request.FromWalletId!.Value, request.ToWalletId!.Value, request.AmountMinor, request.Reference, request.ValueDate),
            context);

    private static Task<Results<Created<EntryResponse>, ProblemHttpResult>> ReverseAsync(
        Guid entryId, ReversalRequest request, [AsParameters] PostingContext context) =>
        ExecuteAsync(new ReverseCommand(entryId, request.Reference, request.ValueDate), context);

    private static async Task<Ok<EntryResponse>> GetEntryAsync(Guid entryId, LedgerDbContext db, CancellationToken cancellationToken)
    {
        var entry = await db.JournalEntries.AsNoTracking().Include(e => e.Postings)
            .SingleOrDefaultAsync(e => e.Id == entryId, cancellationToken)
            ?? throw new EntryNotFoundException(entryId);
        return TypedResults.Ok(EntryResponse.From(entry));
    }

    private static async Task<Results<Created<EntryResponse>, ProblemHttpResult>> ExecuteAsync(PostingCommand command, PostingContext context)
    {
        var caller = new IdempotentCaller(context.User.ClientName(), context.IdempotencyKey!);
        var outcome = await context.Postings.ExecuteAsync(command, caller, context.CancellationToken);
        if (outcome.Replayed)
        {
            context.Response.Headers[ReplayedHeader] = "true";
        }

        return outcome.Entry is { } entry
            ? TypedResults.Created($"/api/v1/entries/{entry.Id}", EntryResponse.From(entry))
            : Declined(outcome.Decline!.Value);
    }

    private static ProblemHttpResult Declined(DeclineReason reason)
    {
        var detail = reason switch
        {
            DeclineReason.InsufficientFunds => "The wallet does not have enough money.",
            DeclineReason.WalletFrozen => "The wallet is frozen.",
            DeclineReason.CurrencyMismatch => "Both wallets must use the same currency.",
            DeclineReason.AlreadyReversed => "This entry has already been reversed.",
            DeclineReason.ReversalNotAllowed => "A reversal cannot itself be reversed.",
            _ => "The request was declined.",
        };
        return TypedResults.Problem(
            detail,
            title: "Declined",
            statusCode: StatusCodes.Status422UnprocessableEntity,
            extensions: new Dictionary<string, object?> { ["code"] = JsonNamingPolicy.SnakeCaseLower.ConvertName(reason.ToString()) });
    }
}
