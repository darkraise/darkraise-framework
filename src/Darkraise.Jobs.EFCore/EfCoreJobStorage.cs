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
    public async Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();
        ctx.Set<JobRecord>().Add(job);
        await ctx.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>().AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();

        var entry = ctx.Entry(job);
        entry.State = EntityState.Modified;

        // Attaching a detached entity seeds EF's original values from its CURRENT values,
        // but callers mutate State before updating, so the concurrency predicate would
        // compare against the new state and never match. Restate the caller's observed
        // state as the original so the UPDATE is guarded by what it actually read.
        entry.Property(j => j.State).OriginalValue = expectedState;

        try
        {
            await ctx.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Lost the race: another writer advanced this job (or it was deleted) since
            // the caller last read it. The stale update must not overwrite that.
            return false;
        }
    }

    /// <inheritdoc />
    public async Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();
        await ctx.Set<JobRecord>().Where(j => j.Id == jobId).ExecuteDeleteAsync(cancellationToken);
    }

    // --- Querying ---

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(
        JobState state,
        int skip = 0,
        int take = 50,
        CancellationToken cancellationToken = default
    )
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j => j.State == state)
            .OrderByDescending(j => j.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default)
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
                .FirstOrDefaultAsync(cancellationToken);

            if (job is null)
                return null;

            job.State = JobState.Processing;
            job.StartedAt = DateTime.UtcNow;
            job.ServerName = serverName;

            try
            {
                await ctx.SaveChangesAsync(cancellationToken);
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
    public async Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j => j.State == JobState.Scheduled && j.ScheduledAt != null && j.ScheduledAt <= now)
            .OrderBy(j => j.ScheduledAt)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        await using var ctx = CreateContext();

        var due = await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j => j.State == JobState.Scheduled && j.ScheduledAt != null && j.ScheduledAt <= now)
            .OrderBy(j => j.ScheduledAt)
            .ToListAsync(cancellationToken);

        if (due.Count == 0)
            return [];

        // Transition each job in its own save. A single batch save would let one row lost
        // to a competing poller roll back every other job in the batch, so nothing gets
        // enqueued for that cycle.
        var enqueued = new List<JobRecord>(due.Count);
        foreach (var job in due)
        {
            job.State = JobState.Enqueued;
            if (await UpdateJobAsync(job, JobState.Scheduled, cancellationToken))
                enqueued.Add(job);
        }

        return enqueued;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j =>
                j.State == JobState.Failed && j.NextRetryAt != null && j.NextRetryAt <= now && j.RetryCount < j.MaxRetries
            )
            .OrderBy(j => j.NextRetryAt)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(
        string parentJobId,
        CancellationToken cancellationToken = default
    )
    {
        await using var ctx = CreateContext();
        return await ctx.Set<JobRecord>()
            .AsNoTracking()
            .Where(j => j.ParentJobId == parentJobId && j.State == JobState.AwaitingParent)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<JobStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();

        var jobCounts = await ctx.Set<JobRecord>()
            .GroupBy(j => j.State)
            .Select(g => new { State = g.Key, Count = g.LongCount() })
            .ToListAsync(cancellationToken);

        var recurringCount = await ctx.Set<RecurringJobRecord>().LongCountAsync(cancellationToken);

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
                case JobState.Cancelled:
                    stats.Cancelled = group.Count;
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
    public async Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob, CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();
        var existing = await ctx.Set<RecurringJobRecord>().FindAsync([recurringJob.Id], cancellationToken);

        if (existing is null)
        {
            ctx.Set<RecurringJobRecord>().Add(recurringJob);
        }
        else
        {
            ctx.Entry(existing).CurrentValues.SetValues(recurringJob);
        }

        await ctx.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<RecurringJobRecord?> GetRecurringJobAsync(
        string recurringJobId,
        CancellationToken cancellationToken = default
    )
    {
        await using var ctx = CreateContext();
        return await ctx.Set<RecurringJobRecord>()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == recurringJobId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();
        return await ctx.Set<RecurringJobRecord>().AsNoTracking().ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default)
    {
        await using var ctx = CreateContext();
        await ctx.Set<RecurringJobRecord>().Where(r => r.Id == recurringJobId).ExecuteDeleteAsync(cancellationToken);
    }

    // --- History ---

    /// <inheritdoc />
    public async Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default)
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
        await ctx.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(
        string jobId,
        CancellationToken cancellationToken = default
    )
    {
        await using var ctx = CreateContext();

        var entities = await ctx.Set<JobHistoryEntity>()
            .AsNoTracking()
            .Where(h => h.JobId == jobId)
            .OrderBy(h => h.Timestamp)
            .ToListAsync(cancellationToken);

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
    public async Task<int> PurgeJobsAsync(
        DateTime completedBefore,
        DateTime failedBefore,
        CancellationToken cancellationToken = default
    )
    {
        await using var ctx = CreateContext();

        // Get IDs of jobs to purge
        var jobIds = await ctx.Set<JobRecord>()
            .Where(j =>
                (j.State == JobState.Succeeded && j.CompletedAt != null && j.CompletedAt < completedBefore)
                || (j.State == JobState.Failed && j.CompletedAt != null && j.CompletedAt < failedBefore)
                || (j.State == JobState.Cancelled && j.CompletedAt != null && j.CompletedAt < completedBefore)
                || (j.State == JobState.Deleted)
            )
            .Select(j => j.Id)
            .ToListAsync(cancellationToken);

        if (jobIds.Count == 0)
            return 0;

        // Delete history entries for purged jobs
        await ctx.Set<JobHistoryEntity>().Where(h => jobIds.Contains(h.JobId)).ExecuteDeleteAsync(cancellationToken);

        // Delete the jobs
        var purged = await ctx.Set<JobRecord>().Where(j => jobIds.Contains(j.Id)).ExecuteDeleteAsync(cancellationToken);

        return purged;
    }
}
