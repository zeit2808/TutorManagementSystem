using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TutorManagement.Modules.Organizations.Domain.CenterApplications;

namespace TutorManagement.Modules.Organizations.Infrastructure.Persistence.Configurations;

public sealed class CenterApplicationConfiguration : IEntityTypeConfiguration<CenterApplication>
{
    public void Configure(EntityTypeBuilder<CenterApplication> builder)
    {
        builder.ToTable("center_applications", table =>
            table.HasCheckConstraint("ck_center_applications_status",
                "status IN ('EmailPending', 'Submitted', 'Approved', 'Rejected', 'Expired')"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.CenterName).HasColumnName("center_name").HasMaxLength(150).IsRequired();
        builder.Property(x => x.Province).HasColumnName("province").HasMaxLength(100).IsRequired();
        builder.Property(x => x.ContactName).HasColumnName("contact_name").HasMaxLength(100).IsRequired();
        builder.Property(x => x.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
        builder.Property(x => x.NormalizedEmail).HasColumnName("normalized_email").HasMaxLength(254).IsRequired();
        builder.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(20).IsRequired();
        builder.Property(x => x.Scale).HasColumnName("scale").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.Note).HasColumnName("note").HasMaxLength(1000);
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.ConfirmTokenHash).HasColumnName("confirm_token_hash").HasMaxLength(64).IsRequired();
        builder.Property(x => x.StatusTokenHash).HasColumnName("status_token_hash").HasMaxLength(64);
        builder.Property(x => x.EmailsSent).HasColumnName("emails_sent");
        builder.Property(x => x.LastEmailSentAtUtc).HasColumnName("last_email_sent_at_utc");
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsConcurrencyToken();
        builder.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
        builder.Property(x => x.EmailConfirmedAtUtc).HasColumnName("email_confirmed_at_utc");
        builder.Property(x => x.ReviewedAtUtc).HasColumnName("reviewed_at_utc");
        builder.Property(x => x.ReviewedByUserId).HasColumnName("reviewed_by_user_id");
        builder.Property(x => x.ReviewNote).HasColumnName("review_note").HasMaxLength(1000);
        builder.Property(x => x.CenterId).HasColumnName("center_id");
        builder.Property(x => x.ClientIp).HasColumnName("client_ip").HasMaxLength(45);
        builder.Ignore(x => x.IsOpen);

        // One open application per email: a second submission updates or re-sends, it never piles up.
        builder.HasIndex(x => x.NormalizedEmail).IsUnique()
            .HasFilter("status IN ('EmailPending', 'Submitted')")
            .HasDatabaseName("ux_center_applications_open_email");
        builder.HasIndex(x => x.ConfirmTokenHash).IsUnique().HasDatabaseName("ux_center_applications_confirm_token");
        builder.HasIndex(x => x.StatusTokenHash).IsUnique().HasDatabaseName("ux_center_applications_status_token");
        builder.HasIndex(x => new { x.Status, x.CreatedAtUtc }).HasDatabaseName("ix_center_applications_status");
        builder.HasOne<TutorManagement.Modules.Organizations.Domain.Centers.Center>().WithMany()
            .HasForeignKey(x => x.CenterId).OnDelete(DeleteBehavior.Restrict);
    }
}
