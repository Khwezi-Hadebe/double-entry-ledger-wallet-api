using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using WalletLedger.Api.Security;
using WalletLedger.Core.Data;
using WalletLedger.Core.Services;

namespace WalletLedger.Api.Endpoints;

internal static class WalletEndpoints
{
    public static void MapWalletEndpoints(this IEndpointRouteBuilder api)
    {
        var wallets = api.MapGroup("/wallets").WithTags("Wallets");
        wallets.MapPost("/", OpenAsync).WithSummary("Open a wallet");
        wallets.MapGet("/", ListAsync).WithSummary("List the newest wallets").RequireAuthorization(Policies.OperatorOnly);
        wallets.MapGet("/{walletId:guid}", GetAsync).WithSummary("Get a wallet and its balance");
        wallets.MapGet("/{walletId:guid}/statement", GetStatementAsync).WithSummary("Page through a wallet's postings, newest first");
        wallets.MapPost("/{walletId:guid}/freeze", FreezeAsync).WithSummary("Stop money moving in or out")
            .RequireAuthorization(Policies.OperatorOnly);
        wallets.MapPost("/{walletId:guid}/unfreeze", UnfreezeAsync).WithSummary("Allow money to move again")
            .RequireAuthorization(Policies.OperatorOnly);
    }

    private static async Task<Created<WalletResponse>> OpenAsync(
        OpenWalletRequest request, WalletService wallets, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var wallet = await wallets.OpenAsync(request.OwnerName, request.Currency, user.ClientName(), cancellationToken);
        return TypedResults.Created($"/api/v1/wallets/{wallet.Id}", WalletResponse.From(wallet));
    }

    private static async Task<Ok<List<WalletResponse>>> ListAsync(
        LedgerDbContext db, CancellationToken cancellationToken, [Range(1, Limits.MaxPageSize)] int limit = 50)
    {
        // Version 7 ids start with a timestamp, so ordering by id is ordering by age.
        var wallets = await db.Wallets.AsNoTracking().OrderByDescending(wallet => wallet.Id).Take(limit).ToListAsync(cancellationToken);
        return TypedResults.Ok(wallets.ConvertAll(WalletResponse.From));
    }

    private static async Task<Ok<WalletResponse>> GetAsync(Guid walletId, LedgerDbContext db, CancellationToken cancellationToken)
    {
        var wallet = await db.Wallets.AsNoTracking().SingleOrDefaultAsync(w => w.Id == walletId, cancellationToken)
            ?? throw new WalletNotFoundException(walletId);
        return TypedResults.Ok(WalletResponse.From(wallet));
    }

    private static async Task<Ok<List<StatementLineResponse>>> GetStatementAsync(
        Guid walletId,
        LedgerDbContext db,
        CancellationToken cancellationToken,
        long? beforeSequence = null,
        [Range(1, Limits.MaxPageSize)] int limit = 50)
    {
        if (!await db.Wallets.AnyAsync(wallet => wallet.Id == walletId, cancellationToken))
        {
            throw new WalletNotFoundException(walletId);
        }

        var lines = await (
            from posting in db.Postings
            join entry in db.JournalEntries on posting.EntryId equals entry.Id
            where posting.AccountId == walletId && (beforeSequence == null || posting.WalletSequence < beforeSequence)
            orderby posting.WalletSequence descending
            select new StatementLineResponse(
                posting.WalletSequence!.Value,
                entry.Id,
                entry.Type,
                entry.Reference,
                entry.ValueDate,
                entry.PostedAt,
                posting.Direction,
                posting.AmountMinor,
                posting.BalanceAfterMinor!.Value))
            .Take(limit)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(lines);
    }

    private static async Task<Ok<WalletResponse>> FreezeAsync(
        Guid walletId, WalletService wallets, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        TypedResults.Ok(WalletResponse.From(await wallets.FreezeAsync(walletId, user.ClientName(), cancellationToken)));

    private static async Task<Ok<WalletResponse>> UnfreezeAsync(
        Guid walletId, WalletService wallets, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        TypedResults.Ok(WalletResponse.From(await wallets.UnfreezeAsync(walletId, user.ClientName(), cancellationToken)));
}
