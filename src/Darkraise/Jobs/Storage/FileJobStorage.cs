using System.Text;
using System.Text.Json;

namespace Darkraise.Jobs.Storage;

/// <summary>
/// File-based JSON implementation of <see cref="IJobStorage"/>.
/// Stores jobs in separate JSON files. Every operation runs under a lock that is exclusive
/// both in-process and across processes, so multiple job servers may share one directory.
/// </summary>
public sealed class FileJobStorage : IJobStorage, IDisposable
{
    private readonly FileStorageOptions _options;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private string JobsFilePath => Path.Combine(_options.Directory, "jobs.json");
    private string RecurringFilePath => Path.Combine(_options.Directory, "recurring.json");
    private string HistoryDirectory => Path.Combine(_options.Directory, "history");
    private string LockFilePath => Path.Combine(_options.Directory, ".lock");

    /// <summary>
    /// Creates a new file-based job storage.
    /// </summary>
    /// <param name="options">The storage options.</param>
    public FileJobStorage(FileStorageOptions? options = null)
    {
        _options = options ?? new FileStorageOptions();
        EnsureDirectories();
    }

    private void EnsureDirectories()
    {
        System.IO.Directory.CreateDirectory(_options.Directory);
        System.IO.Directory.CreateDirectory(HistoryDirectory);
    }

    // --- Job CRUD ---

    /// <inheritdoc />
    public async Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        jobs[job.Id] = job;
        await WriteJobsAsync(jobs, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        return jobs.GetValueOrDefault(jobId);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        if (!jobs.TryGetValue(job.Id, out var persisted) || persisted.State != expectedState)
            return false;

        jobs[job.Id] = job;
        await WriteJobsAsync(jobs, cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        if (jobs.Remove(jobId))
        {
            await WriteJobsAsync(jobs, cancellationToken);
        }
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
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        return jobs.Values.Where(j => j.State == state).OrderByDescending(j => j.CreatedAt).Skip(skip).Take(take).ToList();
    }

    /// <inheritdoc />
    public async Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);

        var next = jobs.Values.Where(j => j.State == JobState.Enqueued).OrderBy(j => j.CreatedAt).FirstOrDefault();

        if (next is null)
            return null;

        next.State = JobState.Processing;
        next.StartedAt = DateTime.UtcNow;
        next.ServerName = serverName;
        await WriteJobsAsync(jobs, cancellationToken);

        return next;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        return jobs
            .Values.Where(j => j.State == JobState.Scheduled && j.ScheduledAt.HasValue && j.ScheduledAt.Value <= now)
            .OrderBy(j => j.ScheduledAt)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);

        var due = jobs
            .Values.Where(j => j.State == JobState.Scheduled && j.ScheduledAt.HasValue && j.ScheduledAt.Value <= now)
            .OrderBy(j => j.ScheduledAt)
            .ToList();

        if (due.Count == 0)
            return [];

        foreach (var job in due)
        {
            job.State = JobState.Enqueued;
        }

        await WriteJobsAsync(jobs, cancellationToken);
        return due;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        return jobs
            .Values.Where(j =>
                j.State == JobState.Failed && j.NextRetryAt.HasValue && j.NextRetryAt.Value <= now && j.RetryCount < j.MaxRetries
            )
            .OrderBy(j => j.NextRetryAt)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(
        string parentJobId,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        return jobs.Values.Where(j => j.ParentJobId == parentJobId && j.State == JobState.AwaitingParent).ToList();
    }

    /// <inheritdoc />
    public async Task<JobStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        var recurring = await ReadRecurringAsync(cancellationToken);

        var stats = new JobStatistics { Recurring = recurring.Count };

        foreach (var job in jobs.Values)
        {
            switch (job.State)
            {
                case JobState.Enqueued:
                    stats.Enqueued++;
                    break;
                case JobState.Processing:
                    stats.Processing++;
                    break;
                case JobState.Scheduled:
                    stats.Scheduled++;
                    break;
                case JobState.Succeeded:
                    stats.Succeeded++;
                    break;
                case JobState.Failed:
                    stats.Failed++;
                    break;
                case JobState.Deleted:
                    stats.Deleted++;
                    break;
                case JobState.Cancelled:
                    stats.Cancelled++;
                    break;
                case JobState.AwaitingParent:
                    stats.AwaitingParent++;
                    break;
            }
        }

        return stats;
    }

    // --- Recurring Jobs ---

    /// <inheritdoc />
    public async Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var recurring = await ReadRecurringAsync(cancellationToken);
        recurring[recurringJob.Id] = recurringJob;
        await WriteRecurringAsync(recurring, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<RecurringJobRecord?> GetRecurringJobAsync(
        string recurringJobId,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var recurring = await ReadRecurringAsync(cancellationToken);
        return recurring.GetValueOrDefault(recurringJobId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var recurring = await ReadRecurringAsync(cancellationToken);
        return recurring.Values.ToList();
    }

    /// <inheritdoc />
    public async Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var recurring = await ReadRecurringAsync(cancellationToken);
        if (recurring.Remove(recurringJobId))
        {
            await WriteRecurringAsync(recurring, cancellationToken);
        }
    }

    // --- History ---

    /// <inheritdoc />
    public async Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var history = await ReadHistoryAsync(jobId, cancellationToken);
        history.Add(entry);

        // Trim to max entries
        if (history.Count > _options.MaxHistoryEntriesPerJob)
        {
            history.RemoveRange(0, history.Count - _options.MaxHistoryEntriesPerJob);
        }

        await WriteHistoryAsync(jobId, history, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(
        string jobId,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        return await ReadHistoryAsync(jobId, cancellationToken);
    }

    // --- Maintenance ---

    /// <inheritdoc />
    public async Task<int> PurgeJobsAsync(
        DateTime completedBefore,
        DateTime failedBefore,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        var purged = 0;

        var toPurge = jobs
            .Values.Where(j =>
                (j.State == JobState.Succeeded && j.CompletedAt.HasValue && j.CompletedAt.Value < completedBefore)
                || (j.State == JobState.Failed && j.CompletedAt.HasValue && j.CompletedAt.Value < failedBefore)
                || (j.State == JobState.Cancelled && j.CompletedAt.HasValue && j.CompletedAt.Value < completedBefore)
                || (j.State == JobState.Deleted)
            )
            .Select(j => j.Id)
            .ToList();

        foreach (var id in toPurge)
        {
            jobs.Remove(id);
            DeleteHistoryFile(id);
            purged++;
        }

        if (purged > 0)
        {
            await WriteJobsAsync(jobs, cancellationToken);
        }

        return purged;
    }

    // --- Internal file I/O ---

    private async Task<Dictionary<string, JobRecord>> ReadJobsAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(JobsFilePath))
            return new Dictionary<string, JobRecord>();

        try
        {
            var content = await File.ReadAllTextAsync(JobsFilePath, Encoding.UTF8, cancellationToken);
            var list = JsonSerializer.Deserialize(content, JobStorageJsonContext.Default.ListJobRecord);
            return list?.ToDictionary(j => j.Id) ?? new Dictionary<string, JobRecord>();
        }
        catch (JsonException ex)
        {
            System.Diagnostics.Debug.WriteLine($"Job storage file corrupted: {ex.Message}");
            try
            {
                File.Copy(JobsFilePath, JobsFilePath + ".corrupted", overwrite: true);
            }
            catch
            { /* best effort */
            }
            return new Dictionary<string, JobRecord>();
        }
    }

    private async Task WriteJobsAsync(Dictionary<string, JobRecord> jobs, CancellationToken cancellationToken)
    {
        var content = JsonSerializer.Serialize(jobs.Values.ToList(), JobStorageJsonContext.Default.ListJobRecord);
        var tempPath = JobsFilePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, Encoding.UTF8, cancellationToken);
        File.Move(tempPath, JobsFilePath, overwrite: true);
    }

    private async Task<Dictionary<string, RecurringJobRecord>> ReadRecurringAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(RecurringFilePath))
            return new Dictionary<string, RecurringJobRecord>();

        try
        {
            var content = await File.ReadAllTextAsync(RecurringFilePath, Encoding.UTF8, cancellationToken);
            var list = JsonSerializer.Deserialize(content, JobStorageJsonContext.Default.ListRecurringJobRecord);
            return list?.ToDictionary(r => r.Id) ?? new Dictionary<string, RecurringJobRecord>();
        }
        catch (JsonException ex)
        {
            System.Diagnostics.Debug.WriteLine($"Job storage file corrupted: {ex.Message}");
            try
            {
                File.Copy(RecurringFilePath, RecurringFilePath + ".corrupted", overwrite: true);
            }
            catch
            { /* best effort */
            }
            return new Dictionary<string, RecurringJobRecord>();
        }
    }

    private async Task WriteRecurringAsync(Dictionary<string, RecurringJobRecord> recurring, CancellationToken cancellationToken)
    {
        var content = JsonSerializer.Serialize(recurring.Values.ToList(), JobStorageJsonContext.Default.ListRecurringJobRecord);
        var tempPath = RecurringFilePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, Encoding.UTF8, cancellationToken);
        File.Move(tempPath, RecurringFilePath, overwrite: true);
    }

    private string GetHistoryFilePath(string jobId)
    {
        var safeId = Path.GetFileName(jobId);
        if (string.IsNullOrEmpty(safeId) || safeId != jobId)
            throw new ArgumentException("Invalid job ID.", nameof(jobId));

        return Path.Combine(HistoryDirectory, $"{safeId}.json");
    }

    private async Task<List<JobHistoryEntry>> ReadHistoryAsync(string jobId, CancellationToken cancellationToken)
    {
        var path = GetHistoryFilePath(jobId);
        if (!File.Exists(path))
            return [];

        try
        {
            var content = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken);
            return JsonSerializer.Deserialize(content, JobStorageJsonContext.Default.ListJobHistoryEntry) ?? [];
        }
        catch (JsonException ex)
        {
            System.Diagnostics.Debug.WriteLine($"Job storage file corrupted: {ex.Message}");
            try
            {
                File.Copy(path, path + ".corrupted", overwrite: true);
            }
            catch
            { /* best effort */
            }
            return [];
        }
    }

    private async Task WriteHistoryAsync(string jobId, List<JobHistoryEntry> history, CancellationToken cancellationToken)
    {
        var path = GetHistoryFilePath(jobId);
        var content = JsonSerializer.Serialize(history, JobStorageJsonContext.Default.ListJobHistoryEntry);
        var tempPath = path + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, Encoding.UTF8, cancellationToken);
        File.Move(tempPath, path, overwrite: true);
    }

    private void DeleteHistoryFile(string jobId)
    {
        var path = GetHistoryFilePath(jobId);
        if (File.Exists(path))
        {
            try
            {
                File.Delete(path);
            }
            catch
            { /* Best effort */
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lock.Dispose();
    }
}
