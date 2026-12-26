using Microsoft.EntityFrameworkCore;
using WalletLedger.Core.Data;
using WalletLedger.Core.Domain;

namespace WalletLedger.Core.Services;

/// <summary>
/// The only code that moves money. Each command runs in one database transaction:
/// claim the idempotency key, lock the wallets, decide, then write the entry, balances, audit event and result.
/// </summary>
public sealed class PostingService(LedgerDbContext db, TimeProvider clock)
{
    public async Task<PostingOutcome> ExecuteAsync(
        PostingCommand command, IdempotentCaller caller, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Fail fast instead of queueing forever behind a stuck transaction. The API turns this into a 503.
        await db.Database.ExecuteSqlAsync($"SET LOCAL lock_timeout = '5s'", cancellationToken);

        if (!await TryClaimKeyAsync(command, caller, cancellationToken))
        {
            return await LoadEarlierOutcomeAsync(command, caller, cancellationToken);
        }

        var outcome = command switch
        {
            DepositCommand deposit => await DepositAsync(deposit, caller, cancellationToken),
            WithdrawCommand withdrawal => await WithdrawAsync(withdrawal, caller, cancellationToken),
            TransferCommand transfer => await TransferAsync(transfer, caller, cancellationToken),
            ReverseCommand reversal => await ReverseAsync(reversal, caller, cancellationToken),
            _ => throw new ArgumentException($"Unknown command {command.GetType().Name}.", nameof(command)),
        };

        await SaveOutcomeAsync(command, caller, outcome, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return outcome;
    }

    /// <summary>
    /// Inserts the key. If another transaction is busy with the same key, PostgreSQL makes this insert wait
    /// until that one commits (then this returns false) or rolls back (then this claims the key).
    /// </summary>
    private async Task<bool> TryClaimKeyAsync(PostingCommand command, IdempotentCaller caller, CancellationToken cancellationToken)
    {
        var insertedRows = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO idempotency_keys (client_id, key, request_hash, created_at)
            VALUES ({caller.ClientId}, {caller.Key}, {command.ComputeHash()}, {clock.GetUtcNow()})
            ON CONFLICT DO NOTHING
            """,
            cancellationToken);
        return insertedRows == 1;
    }

    private async Task<PostingOutcome> LoadEarlierOutcomeAsync(
        PostingCommand command, IdempotentCaller caller, CancellationToken cancellationToken)
    {
        var earlier = await db.IdempotencyKeys.AsNoTracking()
            .SingleAsync(record => record.ClientId == caller.ClientId && record.Key == caller.Key, cancellationToken);
        if (earlier.RequestHash != command.ComputeHash())
        {
            throw new IdempotencyKeyReusedException(caller.Key);
        }

        var entry = earlier.EntryId is null
            ? null
            : await db.JournalEntries.AsNoTracking().Include(e => e.Postings)
                .SingleAsync(e => e.Id == earlier.EntryId, cancellationToken);
        return new PostingOutcome(entry, earlier.DeclineReason, Replayed: true);
    }

    private async Task<PostingOutcome> DepositAsync(DepositCommand command, IdempotentCaller caller, CancellationToken cancellationToken)
    {
        var wallet = (await LockWalletsAsync([command.WalletId], cancellationToken))[command.WalletId];
        if (wallet.CheckCredit() is { } decline)
        {
            return Declined(decline);
        }

        return Posted(
            DetailsFor(EntryType.Deposit, wallet.Currency, command, caller),
            PostingLine.DebitSettlement(wallet.Currency, command.AmountMinor),
            PostingLine.Credit(wallet, command.AmountMinor));
    }

    private async Task<PostingOutcome> WithdrawAsync(WithdrawCommand command, IdempotentCaller caller, CancellationToken cancellationToken)
    {
        var wallet = (await LockWalletsAsync([command.WalletId], cancellationToken))[command.WalletId];
        if (wallet.CheckDebit(command.AmountMinor) is { } decline)
        {
            return Declined(decline);
        }

        return Posted(
            DetailsFor(EntryType.Withdrawal, wallet.Currency, command, caller),
            PostingLine.Debit(wallet, command.AmountMinor),
            PostingLine.CreditSettlement(wallet.Currency, command.AmountMinor));
    }

    private async Task<PostingOutcome> TransferAsync(TransferCommand command, IdempotentCaller caller, CancellationToken cancellationToken)
    {
        if (command.FromWalletId == command.ToWalletId)
        {
            throw new ArgumentException("A transfer needs two different wallets.", nameof(command));
        }

        var wallets = await LockWalletsAsync([command.FromWalletId, command.ToWalletId], cancellationToken);
        var from = wallets[command.FromWalletId];
        var to = wallets[command.ToWalletId];
        if (from.Currency != to.Currency)
        {
            return Declined(DeclineReason.CurrencyMismatch);
        }

        if ((from.CheckDebit(command.AmountMinor) ?? to.CheckCredit()) is { } decline)
        {
            return Declined(decline);
        }

        return Posted(
            DetailsFor(EntryType.Transfer, from.Currency, command, caller),
            PostingLine.Debit(from, command.AmountMinor),
            PostingLine.Credit(to, command.AmountMinor));
    }

    /// <summary>Posts the mirror image of an earlier entry. The original stays untouched.</summary>
    private async Task<PostingOutcome> ReverseAsync(ReverseCommand command, IdempotentCaller caller, CancellationToken cancellationToken)
    {
        var original = await db.JournalEntries.AsNoTracking().Include(entry => entry.Postings)
            .SingleOrDefaultAsync(entry => entry.Id == command.EntryId, cancellationToken)
            ?? throw new EntryNotFoundException(command.EntryId);
        if (original.Type == EntryType.Reversal)
        {
            return Declined(DeclineReason.ReversalNotAllowed);
        }

        var walletIds = original.Postings.Where(posting => posting.WalletSequence is not null).Select(posting => posting.AccountId);
        var wallets = await LockWalletsAsync([.. walletIds], cancellationToken);

        // Checked after taking the locks, so two reversals of the same entry cannot both see "not reversed yet".
        if (await db.JournalEntries.AnyAsync(entry => entry.ReversesEntryId == original.Id, cancellationToken))
        {
            return Declined(DeclineReason.AlreadyReversed);
        }

        var lines = original.Postings.Select(posting => Mirror(posting, wallets.GetValueOrDefault(posting.AccountId))).ToList();
        if (lines.Select(CheckLine).FirstOrDefault(reason => reason is not null) is { } decline)
        {
            return Declined(decline);
        }

        var details = DetailsFor(EntryType.Reversal, original.Currency, command, caller) with { ReversesEntryId = original.Id };
        return Posted(details, [.. lines]);
    }

    /// <summary>
    /// Locks the wallet rows until the transaction ends, so nobody else can spend from a balance we are deciding on.
    /// Locks are always taken in id order, which rules out deadlocks between opposite transfers.
    /// </summary>
    private async Task<Dictionary<Guid, Wallet>> LockWalletsAsync(Guid[] walletIds, CancellationToken cancellationToken)
    {
        var wallets = await db.Wallets
            .FromSql($"SELECT * FROM wallets WHERE id = ANY({walletIds}) ORDER BY id FOR UPDATE")
            .ToDictionaryAsync(wallet => wallet.Id, cancellationToken);

        foreach (var walletId in walletIds.Where(id => !wallets.ContainsKey(id)))
        {
            throw new WalletNotFoundException(walletId);
        }

        return wallets;
    }

    private async Task SaveOutcomeAsync(
        PostingCommand command, IdempotentCaller caller, PostingOutcome outcome, CancellationToken cancellationToken)
    {
        if (outcome.Entry is not null)
        {
            db.JournalEntries.Add(outcome.Entry);
        }

        db.AuditEvents.Add(DescribeForAudit(command, caller, outcome));
        await db.SaveChangesAsync(cancellationToken);

        await db.IdempotencyKeys
            .Where(record => record.ClientId == caller.ClientId && record.Key == caller.Key)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(record => record.EntryId, outcome.Entry == null ? null : outcome.Entry.Id)
                    .SetProperty(record => record.DeclineReason, outcome.Decline),
                cancellationToken);
    }

    private AuditEvent DescribeForAudit(PostingCommand command, IdempotentCaller caller, PostingOutcome outcome)
    {
        var (name, entityType, entityId) = command switch
        {
            DepositCommand deposit => ("deposit", "wallet", deposit.WalletId),
            WithdrawCommand withdrawal => ("withdrawal", "wallet", withdrawal.WalletId),
            TransferCommand transfer => ("transfer", "wallet", transfer.FromWalletId),
            ReverseCommand reversal => ("reversal", "journal_entry", reversal.EntryId),
            _ => throw new ArgumentException($"Unknown command {command.GetType().Name}.", nameof(command)),
        };
        var action = $"{name}.{(outcome.Entry is null ? "declined" : "posted")}";
        var details = new
        {
            Request = (object)command,
            IdempotencyKey = caller.Key,
            EntryId = outcome.Entry?.Id,
            DeclineReason = outcome.Decline?.ToString(),
        };
        return new AuditEvent(clock.GetUtcNow(), caller.ClientId, action, entityType, entityId, details);
    }

    private EntryDetails DetailsFor(EntryType type, string currency, PostingCommand command, IdempotentCaller caller) =>
        new(type, currency, command.Reference, command.ValueDate ?? BusinessCalendar.Today(clock), clock.GetUtcNow(), caller.ClientId);

    private static PostingLine Mirror(Posting posting, Wallet? wallet)
    {
        var opposite = posting.Direction == PostingDirection.Debit ? PostingDirection.Credit : PostingDirection.Debit;
        return new PostingLine(posting.AccountId, wallet, opposite, posting.AmountMinor);
    }

    private static DeclineReason? CheckLine(PostingLine line) =>
        line.Direction == PostingDirection.Debit ? line.Wallet?.CheckDebit(line.AmountMinor) : line.Wallet?.CheckCredit();

    private static PostingOutcome Posted(EntryDetails details, params IReadOnlyList<PostingLine> lines) =>
        new(JournalEntry.Post(details, lines), Decline: null);

    private static PostingOutcome Declined(DeclineReason reason) => new(Entry: null, reason);
}
