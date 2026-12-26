using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using WalletLedger.Api.Security;
using WalletLedger.Core.Data;
using WalletLedger.Core.Reconciliation;

namespace WalletLedger.Api.Endpoints;

public sealed record AuditEventResponse(
    long Id, DateTimeOffset OccurredAt, string Actor, string Action, string EntityType, Guid EntityId, JsonElement Details);

/// <summary>Back-office endpoints: trial balance, reconciliation and the audit trail.</summary>
internal static class OperationsEndpoints
{
    public static void MapOperationsEndpoints(this IEndpointRouteBuilder api)
    {
        var operations = api.MapGroup("/").WithTags("Operations").RequireAuthorization(Policies.OperatorOnly);
        operations.MapGet("/trial-balance", GetTrialBalanceAsync).WithSummary("Total debits and credits per account type");
        operations.MapPost("/reconciliations/ledger", CheckLedgerAsync).WithSummary("Check the ledger against itself");
        operations.MapPost("/reconciliations/settlement", CheckSettlementAsync).WithSummary("Match settlement postings to a bank statement");
        operations.MapGet("/reconciliations", ListRunsAsync).WithSummary("List the latest reconciliation runs and their breaks");
        operations.MapGet("/audit-events", ListAuditEventsAsync).WithSummary("List audit events, newest first");
    }

    private static async Task<Ok<IReadOnlyList<TrialBalanceLine>>> GetTrialBalanceAsync(
        ReconciliationService reconciliation, CancellationToken cancellationToken) =>
        TypedResults.Ok(await reconciliation.GetTrialBalanceAsync(cancellationToken));

    private static async Task<Ok<ReconciliationRunResponse>> CheckLedgerAsync(
        ReconciliationService reconciliation, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        TypedResults.Ok(ReconciliationRunResponse.From(await reconciliation.CheckLedgerAsync(user.ClientName(), cancellationToken)));

    private static async Task<Ok<ReconciliationRunResponse>> CheckSettlementAsync(
        SettlementStatementRequest request, ReconciliationService reconciliation, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var lines = request.Lines.Select(line => new SettlementLine(line.Reference, line.AmountMinor)).ToList();
        var statement = new SettlementStatement(request.Currency, request.From, request.To, lines);
        return TypedResults.Ok(ReconciliationRunResponse.From(
            await reconciliation.CheckSettlementAsync(statement, user.ClientName(), cancellationToken)));
    }

    private static async Task<Ok<List<ReconciliationRunResponse>>> ListRunsAsync(
        LedgerDbContext db, CancellationToken cancellationToken, [Range(1, Limits.MaxPageSize)] int limit = 20)
    {
        var runs = await db.ReconciliationRuns.AsNoTracking().Include(run => run.Breaks)
            .OrderByDescending(run => run.Id).Take(limit).ToListAsync(cancellationToken);
        return TypedResults.Ok(runs.ConvertAll(ReconciliationRunResponse.From));
    }

    private static async Task<Ok<List<AuditEventResponse>>> ListAuditEventsAsync(
        LedgerDbContext db,
        CancellationToken cancellationToken,
        Guid? entityId = null,
        long? beforeId = null,
        [Range(1, Limits.MaxPageSize)] int limit = 50)
    {
        var events = await db.AuditEvents.AsNoTracking()
            .Where(audit => (entityId == null || audit.EntityId == entityId) && (beforeId == null || audit.Id < beforeId))
            .OrderByDescending(audit => audit.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(events.ConvertAll(audit => new AuditEventResponse(
            audit.Id, audit.OccurredAt, audit.Actor, audit.Action, audit.EntityType, audit.EntityId, JsonSerializer.Deserialize<JsonElement>(audit.Details))));
    }
}
