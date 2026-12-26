using Microsoft.EntityFrameworkCore;
using WalletLedger.Core.Data;
using WalletLedger.Core.Domain;

namespace WalletLedger.Core.Reconciliation;

/// <summary>A row returned by one of the check queries below.</summary>
internal sealed record CheckRow(string Subject, long ExpectedMinor, long ActualMinor);

/// <summary>
/// Set-based SQL checks that recompute the truth from the postings. Each query returns only the rows that are wrong.
/// </summary>
internal static class LedgerChecks
{
    public static async Task<IReadOnlyList<ReconciliationBreak>> FindBreaksAsync(LedgerDbContext db, CancellationToken cancellationToken)
    {
        (BreakType Type, FormattableString Sql)[] checks =
        [
            (BreakType.EntryNotBalanced, EntriesThatDoNotBalance),
            (BreakType.EntryCurrencyMismatch, PostingsInTheWrongCurrency),
            (BreakType.WalletBalanceMismatch, WalletsThatDisagreeWithTheirPostings),
            (BreakType.WalletHistoryBroken, WalletsWithBrokenHistory),
        ];

        var breaks = new List<ReconciliationBreak>();
        foreach (var (type, sql) in checks)
        {
            var rows = await db.Database.SqlQuery<CheckRow>(sql).ToListAsync(cancellationToken);
            breaks.AddRange(rows.Select(row => new ReconciliationBreak(type, row.Subject, row.ExpectedMinor, row.ActualMinor)));
        }

        return breaks;
    }

    private static FormattableString EntriesThatDoNotBalance =>
        $"""
        SELECT entry.id::text AS subject,
               coalesce(sum(posting.amount_minor) FILTER (WHERE posting.direction = 'Debit'), 0)::bigint AS expected_minor,
               coalesce(sum(posting.amount_minor) FILTER (WHERE posting.direction = 'Credit'), 0)::bigint AS actual_minor
        FROM journal_entries AS entry
        LEFT JOIN postings AS posting ON posting.entry_id = entry.id
        GROUP BY entry.id
        HAVING count(posting.entry_id) < 2
            OR sum(CASE posting.direction WHEN 'Debit' THEN posting.amount_minor ELSE -posting.amount_minor END) <> 0
        """;

    private static FormattableString PostingsInTheWrongCurrency =>
        $"""
        SELECT entry.id::text AS subject, 0::bigint AS expected_minor, posting.amount_minor AS actual_minor
        FROM postings AS posting
        JOIN journal_entries AS entry ON entry.id = posting.entry_id
        JOIN accounts AS account ON account.id = posting.account_id
        WHERE account.currency <> entry.currency
        """;

    private static FormattableString WalletsThatDisagreeWithTheirPostings =>
        $"""
        SELECT wallet.id::text AS subject,
               coalesce(history.balance_minor, 0)::bigint AS expected_minor,
               wallet.balance_minor AS actual_minor
        FROM wallets AS wallet
        LEFT JOIN (
            SELECT account_id,
                   sum(CASE direction WHEN 'Credit' THEN amount_minor ELSE -amount_minor END) AS balance_minor,
                   count(*) AS posting_count
            FROM postings
            GROUP BY account_id
        ) AS history ON history.account_id = wallet.id
        WHERE wallet.balance_minor <> coalesce(history.balance_minor, 0)
           OR wallet.last_sequence <> coalesce(history.posting_count, 0)
        """;

    /// <summary>Replays each wallet from its first posting and reports the first place where a sequence or balance is wrong.</summary>
    private static FormattableString WalletsWithBrokenHistory =>
        $"""
        SELECT DISTINCT ON (account_id)
               account_id::text AS subject,
               replayed_balance::bigint AS expected_minor,
               balance_after_minor AS actual_minor
        FROM (
            SELECT account_id, wallet_sequence, balance_after_minor,
                   row_number() OVER history AS replayed_sequence,
                   sum(CASE direction WHEN 'Credit' THEN amount_minor ELSE -amount_minor END) OVER history AS replayed_balance
            FROM postings
            WHERE wallet_sequence IS NOT NULL
            WINDOW history AS (PARTITION BY account_id ORDER BY wallet_sequence)
        ) AS replay
        WHERE wallet_sequence <> replayed_sequence OR balance_after_minor <> replayed_balance
        ORDER BY account_id, wallet_sequence
        """;
}
