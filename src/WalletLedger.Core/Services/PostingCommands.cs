using System.Security.Cryptography;
using System.Text.Json;
using WalletLedger.Core.Domain;

namespace WalletLedger.Core.Services;

/// <summary>A request to move money. ValueDate defaults to today in South Africa.</summary>
public abstract record PostingCommand(string Reference, DateOnly? ValueDate)
{
    /// <summary>Identifies the request's content, including which kind of command it is.</summary>
    internal string ComputeHash()
    {
        var content = $"{GetType().Name}:{JsonSerializer.Serialize(this, GetType())}";
        return Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content)));
    }
}

public sealed record DepositCommand(Guid WalletId, long AmountMinor, string Reference, DateOnly? ValueDate = null)
    : PostingCommand(Reference, ValueDate);

public sealed record WithdrawCommand(Guid WalletId, long AmountMinor, string Reference, DateOnly? ValueDate = null)
    : PostingCommand(Reference, ValueDate);

public sealed record TransferCommand(Guid FromWalletId, Guid ToWalletId, long AmountMinor, string Reference, DateOnly? ValueDate = null)
    : PostingCommand(Reference, ValueDate);

public sealed record ReverseCommand(Guid EntryId, string Reference, DateOnly? ValueDate = null)
    : PostingCommand(Reference, ValueDate);

/// <summary>The authenticated client and the key it sent. Keys are scoped to the client that sent them.</summary>
public sealed record IdempotentCaller(string ClientId, string Key);

/// <summary>
/// What happened to a command: posted (Entry is set) or declined (Decline is set).
/// Replayed is true when this is the remembered result of an earlier request with the same key.
/// </summary>
public sealed record PostingOutcome(JournalEntry? Entry, DeclineReason? Decline, bool Replayed = false);
