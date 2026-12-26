using Microsoft.EntityFrameworkCore;
using WalletLedger.Core.Data;
using WalletLedger.Core.Domain;

namespace WalletLedger.Core.Services;

/// <summary>Opens wallets and changes their status. Moving money is <see cref="PostingService"/>'s job.</summary>
public sealed class WalletService(LedgerDbContext db, TimeProvider clock)
{
    public async Task<Wallet> OpenAsync(string ownerName, string currency, string actor, CancellationToken cancellationToken = default)
    {
        var wallet = Wallet.Open(ownerName, currency, clock.GetUtcNow());
        db.Wallets.Add(wallet);
        AddAuditEvent(wallet, actor, "wallet.opened");
        await db.SaveChangesAsync(cancellationToken);
        return wallet;
    }

    public Task<Wallet> FreezeAsync(Guid walletId, string actor, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(walletId, wallet => wallet.Freeze(), actor, "wallet.frozen", cancellationToken);

    public Task<Wallet> UnfreezeAsync(Guid walletId, string actor, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(walletId, wallet => wallet.Unfreeze(), actor, "wallet.unfrozen", cancellationToken);

    private async Task<Wallet> ChangeStatusAsync(
        Guid walletId, Action<Wallet> change, string actor, string action, CancellationToken cancellationToken)
    {
        // Takes the same row lock as a posting, so a freeze never interleaves with a payment.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var wallet = await db.Wallets
            .FromSql($"SELECT * FROM wallets WHERE id = {walletId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new WalletNotFoundException(walletId);

        change(wallet);
        AddAuditEvent(wallet, actor, action);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return wallet;
    }

    private void AddAuditEvent(Wallet wallet, string actor, string action) =>
        db.AuditEvents.Add(new AuditEvent(
            clock.GetUtcNow(), actor, action, "wallet", wallet.Id, new { wallet.OwnerName, wallet.Currency, wallet.BalanceMinor }));
}
