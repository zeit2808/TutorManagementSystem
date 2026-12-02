using Microsoft.EntityFrameworkCore;

namespace TutorManagement.Infrastructure.Scheduling;

/// <summary>
/// Tables that belong to no module but to running the system (schema <c>ops</c>). Today only the job schedule.
/// </summary>
public sealed class OpsDbContext(DbContextOptions<OpsDbContext> options) : DbContext(options)
{
    public const string Schema = "ops";

    public DbSet<ScheduledJobState> ScheduledJobs => Set<ScheduledJobState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<ScheduledJobState>(job =>
        {
            job.ToTable("scheduled_jobs");
            job.HasKey(x => x.Name);
            job.Property(x => x.Name).HasColumnName("name").HasMaxLength(100);
            job.Property(x => x.NextRunAtUtc).HasColumnName("next_run_at_utc");
            job.Property(x => x.LeaseId).HasColumnName("lease_id");
            job.Property(x => x.LeaseUntilUtc).HasColumnName("lease_until_utc");
            job.Property(x => x.LeasedBy).HasColumnName("leased_by").HasMaxLength(200);
            job.Property(x => x.LastStartedAtUtc).HasColumnName("last_started_at_utc");
            job.Property(x => x.LastSucceededAtUtc).HasColumnName("last_succeeded_at_utc");
            job.Property(x => x.LastFailedAtUtc).HasColumnName("last_failed_at_utc");
            job.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(ScheduledJobState.MaxErrorLength);
            job.Property(x => x.LastDurationMs).HasColumnName("last_duration_ms");
            job.Property(x => x.RunCount).HasColumnName("run_count");
            job.Property(x => x.ConsecutiveFailures).HasColumnName("consecutive_failures");
            job.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
        });
    }
}

/// <summary>
/// One row per job. A Worker that claims the job writes its lease (<see cref="LeaseId"/> until
/// <see cref="LeaseUntilUtc"/>); a Worker that dies simply lets the lease run out and another one takes the job.
/// </summary>
public sealed class ScheduledJobState
{
    public const int MaxErrorLength = 2000;

    public string Name { get; set; } = string.Empty;
    public DateTimeOffset NextRunAtUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntilUtc { get; set; }
    public string? LeasedBy { get; set; }
    public DateTimeOffset? LastStartedAtUtc { get; set; }
    public DateTimeOffset? LastSucceededAtUtc { get; set; }
    public DateTimeOffset? LastFailedAtUtc { get; set; }
    public string? LastError { get; set; }
    public long? LastDurationMs { get; set; }
    public long RunCount { get; set; }
    public int ConsecutiveFailures { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
