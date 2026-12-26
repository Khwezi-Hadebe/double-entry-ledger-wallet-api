using System.Text.Json;

namespace WalletLedger.Core.Domain;

/// <summary>
/// Who did what, and when, including attempts that were declined. Append-only, like the journal.
/// Written in the same transaction as the change it describes, so neither can exist without the other.
/// </summary>
public sealed class AuditEvent
{
    private AuditEvent()
    {
    }

    public AuditEvent(DateTimeOffset occurredAt, string actor, string action, string entityType, Guid entityId, object details)
    {
        OccurredAt = occurredAt;
        Actor = actor;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        Details = JsonSerializer.Serialize(details, JsonSerializerOptions.Web);
    }

    public long Id { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string Actor { get; private set; } = "";

    /// <summary>For example <c>withdrawal.posted</c>, <c>withdrawal.declined</c> or <c>wallet.frozen</c>.</summary>
    public string Action { get; private set; } = "";

    public string EntityType { get; private set; } = "";

    public Guid EntityId { get; private set; }

    /// <summary>JSON with the facts specific to this action.</summary>
    public string Details { get; private set; } = "{}";
}
