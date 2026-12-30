using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TutorManagement.Modules.Finance.Domain.Tuition;

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence.Configurations;

public sealed class StudentBalanceConfiguration : IEntityTypeConfiguration<StudentBalance>
{
    public void Configure(EntityTypeBuilder<StudentBalance> builder)
    {
        builder.ToTable("student_balances", t => t.HasCheckConstraint("ck_student_balances_not_negative", "available >= 0 AND held >= 0"));
        builder.HasKey(x => new { x.CenterId, x.StudentId });
        builder.Property(x => x.CenterId).HasColumnName("center_id");
        builder.Property(x => x.StudentId).HasColumnName("student_id");
        builder.Property(x => x.Available).HasColumnName("available");
        builder.Property(x => x.Held).HasColumnName("held");
        builder.Property(x => x.LastSeq).HasColumnName("last_seq").IsConcurrencyToken();
    }
}

public sealed class BalanceEntryConfiguration : IEntityTypeConfiguration<BalanceEntry>
{
    public void Configure(EntityTypeBuilder<BalanceEntry> builder)
    {
        builder.ToTable("balance_entries", t =>
            t.HasCheckConstraint("ck_balance_entries_not_negative", "available_after >= 0 AND held_after >= 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.CenterId).HasColumnName("center_id");
        builder.Property(x => x.StudentId).HasColumnName("student_id");
        builder.Property(x => x.Seq).HasColumnName("seq");
        builder.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.AvailableDelta).HasColumnName("available_delta");
        builder.Property(x => x.HeldDelta).HasColumnName("held_delta");
        builder.Property(x => x.AvailableAfter).HasColumnName("available_after");
        builder.Property(x => x.HeldAfter).HasColumnName("held_after");
        builder.Property(x => x.ReceiptId).HasColumnName("receipt_id");
        builder.Property(x => x.ChargeId).HasColumnName("charge_id");
        builder.Property(x => x.Cause).HasColumnName("cause").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(Receipt.MaxNoteLength);
        builder.Property(x => x.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(BalanceEntry.MaxKeyLength);
        builder.HasOne<StudentBalance>().WithMany().HasForeignKey(x => new { x.CenterId, x.StudentId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_balance_entries_balance");
        builder.HasOne<Receipt>().WithMany().HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_balance_entries_receipt");
        builder.HasOne<TuitionCharge>().WithMany().HasForeignKey(x => x.ChargeId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_balance_entries_charge");
        builder.HasIndex(x => new { x.CenterId, x.StudentId, x.Seq }).IsUnique().HasDatabaseName("ux_balance_entries_seq");
        builder.HasIndex(x => new { x.CenterId, x.IdempotencyKey }).IsUnique().HasDatabaseName("ux_balance_entries_key");
        builder.HasIndex(x => x.ReceiptId).HasDatabaseName("ix_balance_entries_receipt");
        builder.HasIndex(x => x.ChargeId).HasDatabaseName("ix_balance_entries_charge");
    }
}
