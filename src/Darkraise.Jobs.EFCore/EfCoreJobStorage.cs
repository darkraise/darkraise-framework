using Darkraise.Jobs.Storage;
using Microsoft.EntityFrameworkCore;

namespace Darkraise.Jobs.EFCore;

/// <summary>
/// EF Core implementation of <see cref="IJobStorage"/>.
/// Creates a new <see cref="DbContext"/> per operation for thread safety.
/// Uses optimistic concurrency on <see cref="JobRecord.State"/> for atomic job claiming.
/// </summary>
public sealed class EfCoreJobStorage : IJobStorage
{
    private readonly DbContextOptions<JobsDbContext> _contextOptions;
    private readonly EfCoreJobStorageOptions _storageOptions;

    internal EfCoreJobStorage(DbContextOptions<JobsDbContext> contextOptions, EfCoreJobStorageOptions storageOptions)
    {
        _contextOptions = contextOptions;
        _storageOptions = storageOptions;
    }

    private JobsDbContext CreateContext() => new(_contextOptions, _storageOptions);

    /// <summary>
    /// Ensures the job storage tables exist in the database.
    /// </summary>
    public void EnsureStorageCreated()
    {
        using var ctx = CreateContext();
        ctx.Database.EnsureCreated();
    }

    /// <summary>
    /// Ensures the job storage tables exist in the database.
    /// </summary>
    public async Task EnsureStorageCreatedAsync(CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();
        await ctx.Database.EnsureCreatedAsync(cancellationToken);
    }

    // --- Job CRUD ---

    /// <inheritdoc />
    public async Task CreateJobAsync(JobRecord job)
    {
        await using var ctx = CreateContext();
        ctx.Set<JobRecord>().Add(job);
        await ctx.SaveChangesAsync();
    }

    /// <inheritdoc />
    public async Task<JobRecord?> GetJobAsync(string jobId)
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>().AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId);
    }

    /// <inheritdoc />
    public async Task UpdateJobAsync(JobRecord job)
    {
        await using var ctx = CreateContext();
        var existing = await ctx.Set<JobRecord>().FindAsync(job.Id);
        if (existing is null)
            return;

        ctx.Entry(existing).CurrentValues.SetValues(job);
        await ctx.SaveChangesAsync();
    }

    /// <inheritdoc />
    public async Task DeleteJobAsync(string jobId)
    {
        await using var ctx = CreateContext();
        await ctx.Set<JobRecord>().Where(j => j.Id == jobId).ExecuteDeleteAsync();
    }

    // --- Querying ---

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(JobState state, int skip = 0, int take = 50)
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j => j.State == state)
            .OrderByDescending(j => j.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<JobRecord?> FetchNextJobAsync(string serverName)
    {
        // Retry loop: optimistic concurrency on State column prevents double-claiming.
        // If another server claims the same job, DbUpdateConcurrencyException is thrown
        // and we retry with the next available job.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await using var ctx = CreateContext();

            var job = await ctx.Set<JobRecord>()
                .Where(j => j.State == JobState.Enqueued)
                .OrderBy(j => j.CreatedAt)
                .FirstOrDefaultAsync();

            if (job is null)
                return null;

            job.State = JobState.Processing;
            job.StartedAt = DateTime.UtcNow;
            job.ServerName = serverName;

            try
            {
                await ctx.SaveChangesAsync();
                return job;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another server claimed this job, try the next one
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(DateTime now)
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j => j.State == JobState.Scheduled && j.ScheduledAt != null && j.ScheduledAt <= now)
            .OrderBy(j => j.ScheduledAt)
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(DateTime now)
    {
        await using var ctx = CreateContext();

        var due = await ctx.Set<JobRecord>()
            .Where(j => j.State == JobState.Scheduled && j.ScheduledAt != null && j.ScheduledAt <= now)
            .OrderBy(j => j.ScheduledAt)
            .ToListAsync();

        if (due.Count == 0)
            return [];

        foreach (var job in due)
        {
            job.State = JobState.Enqueued;
        }

        await ctx.SaveChangesAsync();
        return due;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(DateTime now)
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j =>
                j.State == JobState.Failed && j.NextRetryAt != null && j.NextRetryAt <= now && j.RetryCount < j.MaxRetries
            )
            .OrderBy(j => j.NextRetryAt)
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(string parentJobId)
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j => j.ParentJobId == parentJobId && j.State == JobState.AwaitingParent)
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<JobStatistics> GetStatisticsAsync()
    {
        await using var ctx = CreateContext();

        var jobCounts = await ctx.Set<JobRecord>()
            .GroupBy(j => j.State)
            .Select(g => new { State = g.Key, Count = g.LongCount() })
            .ToListAsync();

        var recurringCount = await ctx.Set<RecurringJobRecord>().LongCountAsync();

        var stats = new JobStatistics { Recurring = recurringCount };

        foreach (var group in jobCounts)
        {
            switch (group.State)
            {
                case JobState.Enqueued:
                    stats.Enqueued = group.Count;
                    break;
                case JobState.Processing:
                    stats.Processing = group.Count;
                    break;
                case JobState.Scheduled:
                    stats.Scheduled = group.Count;
                    break;
                case JobState.Succeeded:
                    stats.Succeeded = group.Count;
                    break;
                case JobState.Failed:
                    stats.Failed = group.Count;
                    break;
                case JobState.Deleted:
                    stats.Deleted = group.Count;
                    break;
                case JobState.AwaitingParent:
                    stats.AwaitingParent = group.Count;
                    break;
            }
        }

        return stats;
    }

    // --- Recurring Jobs ---

    /// <inheritdoc />
    public async Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob)
    {
        await using var ctx = CreateContext();
        var existing = await ctx.Set<RecurringJobRecord>().FindAsync(recurringJob.Id);

        if (existing is null)
        {
            ctx.Set<RecurringJobRecord>().Add(recurringJob);
        }
        else
        {
            ctx.Entry(existing).CurrentValues.SetValues(recurringJob);
        }

        await ctx.SaveChangesAsync();
    }

    /// <inheritdoc />
    public async Task<RecurringJobRecord?> GetRecurringJobAsync(string recurringJobId)
    {
        await using var ctx = CreateContext();
        return await ctx.Set<RecurringJobRecord>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == recurringJobId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync()
    {
        await using var ctx = CreateContext();
        return await ctx.Set<RecurringJobRecord>().AsNoTracking().ToListAsync();
    }

    /// <inheritdoc />
    public async Task DeleteRecurringJobAsync(string recurringJobId)
    {
        await using var ctx = CreateContext();
        await ctx.Set<RecurringJobRecord>().Where(r => r.Id == recurringJobId).ExecuteDeleteAsync();
    }

    // --- History ---

    /// <inheritdoc />
    public async Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry)
    {
        await using var ctx = CreateContext();

        var entity = new JobHistoryEntity
        {
            JobId = jobId,
            State = (int)entry.State,
            Timestamp = entry.Timestamp,
            ServerName = entry.ServerName,
            Reason = entry.Reason,
            DurationTicks = entry.Duration?.Ticks,
        };

        ctx.Set<JobHistoryEntity>().Add(entity);
        await ctx.SaveChangesAsync();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId)
    {
        await using var ctx = CreateContext();

        var entities = await ctx.Set<JobHistoryEntity>()
            .AsNoTracking()
            .Where(h => h.JobId == jobId)
            .OrderBy(h => h.Timestamp)
            .ToListAsync();

        return entities
            .Select(e => new JobHistoryEntry
            {
                State = (JobState)e.State,
                Timestamp = e.Timestamp,
                ServerName = e.ServerName,
                Reason = e.Reason,
                Duration = e.DurationTicks.HasValue ? TimeSpan.FromTicks(e.DurationTicks.Value) : null,
            })
            .ToList();
    }

    // --- Maintenance ---

    /// <inheritdoc />
    public async Task<int> PurgeJobsAsync(DateTime completedBefore, DateTime failedBefore)
    {
        await using var ctx = CreateContext();

        // Get IDs of jobs to purge
        var jobIds = await ctx.Set<JobRecord>()
            .Where(j =>
                (j.State == JobState.Succeeded && j.CompletedAt != null && j.CompletedAt < completedBefore)
                || (j.State == JobState.Failed && j.CompletedAt != null && j.CompletedAt < failedBefore)
                || (j.State == JobState.Deleted)
            )
            .Select(j => j.Id)
            .ToListAsync();

        if (jobIds.Count == 0)
            return 0;

        // Delete history entries for purged jobs
        await ctx.Set<JobHistoryEntity>().Where(h => jobIds.Contains(h.JobId)).ExecuteDeleteAsync();

        // Delete the jobs
        var purged = await ctx.Set<JobRecord>().Where(j => jobIds.Contains(j.Id)).ExecuteDeleteAsync();

        return purged;
    }
}
