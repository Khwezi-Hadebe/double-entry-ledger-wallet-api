using System.Data;
using Microsoft.EntityFrameworkCore;
using WalletLedger.Core.Data;
using WalletLedger.Core.Domain;

namespace WalletLedger.Core.Reconciliation;

/// <summary>Total debits and credits per account type. In every currency the two columns must add up to the same amount.</summary>
public sealed record TrialBalanceLine(string Currency, AccountType AccountType, long DebitsMinor, long CreditsMinor);

public sealed record SettlementStatement(string Currency, DateOnly From, DateOnly To, IReadOnlyList<SettlementLine> Lines);

/// <summary>Runs the checks and stores each run, with its breaks, as evidence.</summary>
public sealed class ReconciliationService(LedgerDbContext db, TimeProvider clock)
{
    /// <summary>Checks the ledger against itself.</summary>
    public async Task<ReconciliationRun> CheckLedgerAsync(string actor, CancellationToken cancellationToken = default)
    {
        // Repeatable read gives every check the same snapshot, so payments arriving meanwhile cannot look like breaks.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var postingCount = await db.Postings.LongCountAsync(cancellationToken);
        var breaks = await LedgerChecks.FindBreaksAsync(db, cancellationToken);
        var run = await StoreAsync(ReconciliationKind.Ledger, actor, postingCount, breaks, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return run;
    }

    /// <summary>Checks the settlement account against a bank statement for a range of value dates.</summary>
    public async Task<ReconciliationRun> CheckSettlementAsync(
        SettlementStatement statement, string actor, CancellationToken cancellationToken = default)
    {
        var settlementAccountId = Currencies.SettlementAccountId(statement.Currency);
        var ledgerLines = await (
            from entry in db.JournalEntries
            join posting in db.Postings on entry.Id equals posting.EntryId
            where entry.Currency == statement.Currency
                && entry.ValueDate >= statement.From
                && entry.ValueDate <= statement.To
                && posting.AccountId == settlementAccountId
            select new SettlementLine(
                entry.Reference,
                posting.Direction == PostingDirection.Debit ? posting.AmountMinor : -posting.AmountMinor))
            .ToListAsync(cancellationToken);

        var breaks = SettlementMatcher.FindBreaks(ledgerLines, statement.Lines);
        var referenceCount = ledgerLines.Concat(statement.Lines).Select(line => line.Reference).Distinct().LongCount();
        return await StoreAsync(ReconciliationKind.Settlement, actor, referenceCount, breaks, cancellationToken);
    }

    public async Task<IReadOnlyList<TrialBalanceLine>> GetTrialBalanceAsync(CancellationToken cancellationToken = default)
    {
        var totals = await (
            from posting in db.Postings
            join account in db.Accounts on posting.AccountId equals account.Id
            group posting by new { account.Currency, account.Type } into accountGroup
            orderby accountGroup.Key.Currency, accountGroup.Key.Type
            select new
            {
                accountGroup.Key,
                Debits = accountGroup.Sum(p => p.Direction == PostingDirection.Debit ? p.AmountMinor : 0),
                Credits = accountGroup.Sum(p => p.Direction == PostingDirection.Credit ? p.AmountMinor : 0),
            }).ToListAsync(cancellationToken);
        return [.. totals.Select(row => new TrialBalanceLine(row.Key.Currency, row.Key.Type, row.Debits, row.Credits))];
    }

    private async Task<ReconciliationRun> StoreAsync(
        ReconciliationKind kind,
        string actor,
        long itemsChecked,
        IReadOnlyList<ReconciliationBreak> breaks,
        CancellationToken cancellationToken)
    {
        var run = new ReconciliationRun(kind, actor, clock.GetUtcNow(), itemsChecked, breaks);
        db.ReconciliationRuns.Add(run);
        db.AuditEvents.Add(new AuditEvent(
            run.RanAt, actor, "reconciliation.completed", "reconciliation_run", run.Id, new { Kind = kind.ToString(), itemsChecked, Breaks = breaks.Count }));
        await db.SaveChangesAsync(cancellationToken);
        return run;
    }
}
