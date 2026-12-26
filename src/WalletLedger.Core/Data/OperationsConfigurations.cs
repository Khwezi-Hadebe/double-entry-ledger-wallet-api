using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WalletLedger.Core.Domain;

namespace WalletLedger.Core.Data;

// Table mappings for everything around the ledger: retries, audit and reconciliation.

internal sealed class IdempotencyKeyConfiguration : IEntityTypeConfiguration<IdempotencyKey>
{
    public void Configure(EntityTypeBuilder<IdempotencyKey> builder)
    {
        builder.HasKey(record => new { record.ClientId, record.Key });
        builder.Property(record => record.ClientId).HasMaxLength(50);
        builder.Property(record => record.Key).HasMaxLength(100);
        builder.Property(record => record.RequestHash).HasMaxLength(64);
        builder.Property(record => record.DeclineReason).HasConversion<string>().HasMaxLength(30);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(record => record.EntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        builder.Property(audit => audit.Actor).HasMaxLength(50);
        builder.Property(audit => audit.Action).HasMaxLength(50);
        builder.Property(audit => audit.EntityType).HasMaxLength(30);
        builder.Property(audit => audit.Details).HasColumnType("jsonb");
        builder.HasIndex(audit => audit.EntityId);
    }
}

internal sealed class ReconciliationRunConfiguration : IEntityTypeConfiguration<ReconciliationRun>
{
    public void Configure(EntityTypeBuilder<ReconciliationRun> builder)
    {
        builder.Property(run => run.Id).ValueGeneratedNever();
        builder.Property(run => run.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(run => run.RunBy).HasMaxLength(50);
        builder.HasMany(run => run.Breaks).WithOne().HasForeignKey("RunId").IsRequired();
    }
}

internal sealed class ReconciliationBreakConfiguration : IEntityTypeConfiguration<ReconciliationBreak>
{
    public void Configure(EntityTypeBuilder<ReconciliationBreak> builder)
    {
        builder.Property(item => item.Type).HasConversion<string>().HasMaxLength(30);
        builder.Property(item => item.Subject).HasMaxLength(100);
    }
}
