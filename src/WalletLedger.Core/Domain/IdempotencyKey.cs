namespace WalletLedger.Core.Domain;

/// <summary>
/// Remembers what happened the first time a client sent a key, so a retry returns that result instead of paying again.
/// The row commits in the same transaction as the money movement.
/// </summary>
public sealed class IdempotencyKey
{
    private IdempotencyKey()
    {
    }

    public string ClientId { get; private set; } = "";

    public string Key { get; private set; } = "";

    /// <summary>Hash of the original request. The same key with a different request is a client bug and is refused.</summary>
    public string RequestHash { get; private set; } = "";

    /// <summary>The entry that was posted, or null when the request was declined.</summary>
    public Guid? EntryId { get; private set; }

    /// <summary>Why the request was declined, or null when it was posted.</summary>
    public DeclineReason? DeclineReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
