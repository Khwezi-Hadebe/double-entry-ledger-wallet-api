namespace WalletLedger.Core.Services;

public sealed class WalletNotFoundException(Guid walletId) : Exception($"Wallet {walletId} does not exist.");

public sealed class EntryNotFoundException(Guid entryId) : Exception($"Journal entry {entryId} does not exist.");

public sealed class IdempotencyKeyReusedException(string key)
    : Exception($"Idempotency key '{key}' was already used for a different request.");
