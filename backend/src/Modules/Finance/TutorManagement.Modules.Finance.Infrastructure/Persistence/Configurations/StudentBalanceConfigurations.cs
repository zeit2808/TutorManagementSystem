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
        builder.Property(x => x.RefundId).HasColumnName("refund_id");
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
        builder.HasOne<RefundRequest>().WithMany().HasForeignKey(x => x.RefundId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_balance_entries_refund");
        builder.HasIndex(x => new { x.CenterId, x.StudentId, x.Seq }).IsUnique().HasDatabaseName("ux_balance_entries_seq");
        builder.HasIndex(x => new { x.CenterId, x.IdempotencyKey }).IsUnique().HasDatabaseName("ux_balance_entries_key");
        builder.HasIndex(x => x.ReceiptId).HasDatabaseName("ix_balance_entries_receipt");
        builder.HasIndex(x => x.ChargeId).HasDatabaseName("ix_balance_entries_charge");
        builder.HasIndex(x => x.RefundId).HasDatabaseName("ix_balance_entries_refund");
    }
}

public sealed class RefundRequestConfiguration : IEntityTypeConfiguration<RefundRequest>
{
    public void Configure(EntityTypeBuilder<RefundRequest> builder)
    {
        builder.ToTable("refund_requests", t =>
        {
            t.HasCheckConstraint("ck_refund_requests_amount", "amount > 0");
            t.HasCheckConstraint("ck_refund_requests_account",
                "method <> 'BankTransfer' OR (bank_bin IS NOT NULL AND account_last4 IS NOT NULL AND account_encrypted IS NOT NULL AND account_key_id IS NOT NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.CenterId).HasColumnName("center_id");
        builder.Property(x => x.Number).HasColumnName("number");
        builder.Property(x => x.StudentId).HasColumnName("student_id");
        builder.Property(x => x.Amount).HasColumnName("amount");
        builder.Property(x => x.Method).HasColumnName("method").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(Receipt.MaxNoteLength).IsRequired();
        builder.Property(x => x.BankBin).HasColumnName("bank_bin").HasMaxLength(6);
        builder.Property(x => x.AccountLast4).HasColumnName("account_last4").HasMaxLength(4);
        builder.Property(x => x.AccountEncrypted).HasColumnName("account_encrypted");
        builder.Property(x => x.AccountKeyId).HasColumnName("account_key_id").HasMaxLength(64);
        builder.Property(x => x.RequestId).HasColumnName("request_id");
        builder.Property(x => x.RequestedByUserId).HasColumnName("requested_by_user_id");
        builder.Property(x => x.RequestedByStudent).HasColumnName("requested_by_student");
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        builder.Property(x => x.RemindedAtUtc).HasColumnName("reminded_at_utc");
        builder.Property(x => x.ApprovedByUserId).HasColumnName("approved_by_user_id");
        builder.Property(x => x.ApprovedAtUtc).HasColumnName("approved_at_utc");
        builder.Property(x => x.PaidByUserId).HasColumnName("paid_by_user_id");
        builder.Property(x => x.PaidAtUtc).HasColumnName("paid_at_utc");
        builder.Property(x => x.PaidOn).HasColumnName("paid_on");
        builder.Property(x => x.PaymentNote).HasColumnName("payment_note").HasMaxLength(Receipt.MaxNoteLength);
        builder.Property(x => x.ClosedByUserId).HasColumnName("closed_by_user_id");
        builder.Property(x => x.ClosedAtUtc).HasColumnName("closed_at_utc");
        builder.Property(x => x.CloseReason).HasColumnName("close_reason").HasMaxLength(Receipt.MaxNoteLength);
        builder.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Ignore(x => x.IsOpen);
        builder.HasMany(x => x.Sources).WithOne().HasForeignKey(x => x.RefundId).OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_refund_sources_refund");
        builder.Navigation(x => x.Sources).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_sources");
        builder.HasIndex(x => new { x.CenterId, x.Number }).IsUnique().HasDatabaseName("ux_refund_requests_number");
        builder.HasIndex(x => new { x.CenterId, x.RequestId }).IsUnique().HasDatabaseName("ux_refund_requests_request");
        builder.HasIndex(x => new { x.CenterId, x.StudentId }).HasDatabaseName("ix_refund_requests_student");
        builder.HasIndex(x => new { x.CenterId, x.Status }).HasDatabaseName("ix_refund_requests_status");
    }
}

public sealed class RefundSourceConfiguration : IEntityTypeConfiguration<RefundSource>
{
    public void Configure(EntityTypeBuilder<RefundSource> builder)
    {
        builder.ToTable("refund_sources", t => t.HasCheckConstraint("ck_refund_sources_amount", "amount > 0"));
        builder.HasKey(x => new { x.RefundId, x.ReceiptId });
        builder.Property(x => x.RefundId).HasColumnName("refund_id");
        builder.Property(x => x.ReceiptId).HasColumnName("receipt_id");
        builder.Property(x => x.Amount).HasColumnName("amount");
        builder.HasOne<Receipt>().WithMany().HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_refund_sources_receipt");
        builder.HasIndex(x => x.ReceiptId).HasDatabaseName("ix_refund_sources_receipt");
    }
}
