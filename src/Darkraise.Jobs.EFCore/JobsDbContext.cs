using Microsoft.EntityFrameworkCore;

namespace Darkraise.Jobs.EFCore;

/// <summary>
/// EF Core DbContext for background job storage tables.
/// </summary>
internal sealed class JobsDbContext : DbContext
{
    private readonly EfCoreJobStorageOptions _storageOptions;

    public JobsDbContext(DbContextOptions<JobsDbContext> options, EfCoreJobStorageOptions storageOptions)
        : base(options)
    {
        _storageOptions = storageOptions;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var prefix = _storageOptions.TablePrefix;
        var schema = _storageOptions.Schema;

        ConfigureJobRecord(modelBuilder, prefix, schema);
        ConfigureRecurringJobRecord(modelBuilder, prefix, schema);
        ConfigureJobHistoryEntity(modelBuilder, prefix, schema);
    }

    private static void ConfigureJobRecord(ModelBuilder modelBuilder, string prefix, string? schema)
    {
        modelBuilder.Entity<JobRecord>(b =>
        {
            b.ToTable(prefix + "Jobs", schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasMaxLength(32);
            b.Property(e => e.JobTypeName).HasMaxLength(1024).IsRequired();
            b.Property(e => e.ArgsTypeName).HasMaxLength(1024);
            b.Property(e => e.State).IsConcurrencyToken();
            b.Property(e => e.LastError).HasMaxLength(4000);
            b.Property(e => e.ParentJobId).HasMaxLength(32);
            b.Property(e => e.RecurringJobId).HasMaxLength(200);
            b.Property(e => e.ServerName).HasMaxLength(200);

            b.HasIndex(e => e.State);
            b.HasIndex(e => e.ParentJobId);
            b.HasIndex(e => e.ScheduledAt);
            b.HasIndex(e => e.NextRetryAt);
            b.HasIndex(e => new { e.State, e.CreatedAt });
        });
    }

    private static void ConfigureRecurringJobRecord(ModelBuilder modelBuilder, string prefix, string? schema)
    {
        modelBuilder.Entity<RecurringJobRecord>(b =>
        {
            b.ToTable(prefix + "RecurringJobs", schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasMaxLength(200);
            b.Property(e => e.JobTypeName).HasMaxLength(1024).IsRequired();
            b.Property(e => e.ArgsTypeName).HasMaxLength(1024);
            b.Property(e => e.CronExpression).HasMaxLength(100).IsRequired();
            b.Property(e => e.LastJobId).HasMaxLength(32);
        });
    }

    private static void ConfigureJobHistoryEntity(ModelBuilder modelBuilder, string prefix, string? schema)
    {
        modelBuilder.Entity<JobHistoryEntity>(b =>
        {
            b.ToTable(prefix + "JobHistory", schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedOnAdd();
            b.Property(e => e.JobId).HasMaxLength(32).IsRequired();
            b.Property(e => e.ServerName).HasMaxLength(200);
            b.Property(e => e.Reason).HasMaxLength(2000);

            b.HasIndex(e => e.JobId);
        });
    }
}
