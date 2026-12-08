using System.Diagnostics.CodeAnalysis;
using Darkraise.Data;

namespace Darkraise.Jobs.Storage.Database;

/// <summary>
/// The context of the database job store. It is public only so that a host's options delegate can name it
/// (<c>DbContextOptionsBuilder&lt;JobStorageContext&gt;</c>); the store creates every instance, and a context built
/// outside the store is not supported.
/// </summary>
[Experimental("DRDATA001")]
public sealed class JobStorageContext : DbContext
{
    internal JobStorageContext(DbContextOptions<JobStorageContext> options, string tablePrefix, string? schema)
        : base(options)
    {
        TablePrefix = tablePrefix ?? "";
        Schema = string.IsNullOrEmpty(schema) ? null : schema;
    }

    internal string TablePrefix { get; }

    internal string? Schema { get; }

    internal override object? ModelVariant => (TablePrefix, Schema);

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<JobRow>(job =>
        {
            job.ToTable(TablePrefix + "Jobs", Schema);
            job.HasKey(nameof(JobRow.Id));
            job.Property(row => row.Id).HasMaxLength(32);
            job.Property(row => row.ParentJobId).HasMaxLength(32);
            job.Property(row => row.RecurringJobId).HasMaxLength(200);
            job.Property(row => row.ClaimId).HasMaxLength(32);
            job.HasIndex(nameof(JobRow.State), nameof(JobRow.CreatedAt), nameof(JobRow.Id));
            job.HasIndex(nameof(JobRow.State), nameof(JobRow.ScheduledAt));
            job.HasIndex(nameof(JobRow.State), nameof(JobRow.NextRetryAt));
            job.HasIndex(nameof(JobRow.State), nameof(JobRow.CompletedAt));
            job.HasIndex(nameof(JobRow.ParentJobId));
        });

        modelBuilder.Entity<RecurringJobRow>(recurring =>
        {
            recurring.ToTable(TablePrefix + "RecurringJobs", Schema);
            recurring.HasKey(nameof(RecurringJobRow.Id));
            recurring.Property(row => row.Id).HasMaxLength(200);
            recurring.Property(row => row.LastJobId).HasMaxLength(32);
            // The model maps a nullable enum only when Property names it.
            recurring.Property(row => row.LastJobState);
        });

        modelBuilder.Entity<JobHistoryRow>(history =>
        {
            history.ToTable(TablePrefix + "JobHistory", Schema);
            history.HasKey(nameof(JobHistoryRow.Id));
            history.Property(row => row.JobId).HasMaxLength(32);
            history.HasIndex(nameof(JobHistoryRow.JobId), nameof(JobHistoryRow.Id));
        });
    }
}
