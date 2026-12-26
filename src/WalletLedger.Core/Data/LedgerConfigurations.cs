using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WalletLedger.Core.Domain;

namespace WalletLedger.Core.Data;

// Table mappings for the ledger itself. Triggers that EF cannot express live in the migrations.

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.Property(account => account.Id).ValueGeneratedNever();
        builder.Property(account => account.Code).HasMaxLength(50);
        builder.Property(account => account.Name).HasMaxLength(200);
        builder.Property(account => account.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(account => account.Currency).HasMaxLength(3).IsFixedLength();
        builder.HasIndex(account => account.Code).IsUnique();

        builder.HasData(Currencies.All.Select(currency => new Account(
            Currencies.SettlementAccountId(currency),
            $"SETTLEMENT-{currency}",
            $"Bank settlement account ({currency})",
            AccountType.Asset,
            currency)));
    }
}

internal sealed class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> builder)
    {
        builder.Property(wallet => wallet.Id).ValueGeneratedNever();
        builder.Property(wallet => wallet.OwnerName).HasMaxLength(150);
        builder.Property(wallet => wallet.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(wallet => wallet.Status).HasConversion<string>().HasMaxLength(20);
        builder.HasOne(wallet => wallet.Account)
            .WithOne()
            .HasForeignKey<Wallet>(wallet => wallet.Id)
            .OnDelete(DeleteBehavior.Restrict);

        // The last line of defence against a double spend, even if the application code is wrong.
        builder.ToTable(table => table.HasCheckConstraint("ck_wallets_balance_not_negative", "balance_minor >= 0"));
    }
}

internal sealed class JournalEntryConfiguration : IEntityTypeConfiguration<JournalEntry>
{
    public void Configure(EntityTypeBuilder<JournalEntry> builder)
    {
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(entry => entry.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(entry => entry.Reference).HasMaxLength(100);
        builder.Property(entry => entry.PostedBy).HasMaxLength(50);

        // An entry can be reversed once. The unique index makes that true even under a race.
        builder.HasIndex(entry => entry.ReversesEntryId).IsUnique();
        builder.HasOne<JournalEntry>()
            .WithOne()
            .HasForeignKey<JournalEntry>(entry => entry.ReversesEntryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(entry => new { entry.Currency, entry.ValueDate });
        builder.HasMany(entry => entry.Postings)
            .WithOne()
            .HasForeignKey(posting => posting.EntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PostingConfiguration : IEntityTypeConfiguration<Posting>
{
    public void Configure(EntityTypeBuilder<Posting> builder)
    {
        builder.HasKey(posting => new { posting.EntryId, posting.LineNumber });
        builder.Property(posting => posting.LineNumber).ValueGeneratedNever();
        builder.Property(posting => posting.Direction).HasConversion<string>().HasMaxLength(6);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(posting => posting.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        // Two postings can never claim the same place in a wallet's history.
        builder.HasIndex(posting => new { posting.AccountId, posting.WalletSequence }).IsUnique();
        builder.ToTable(table => table.HasCheckConstraint("ck_postings_amount_positive", "amount_minor > 0"));
    }
}
