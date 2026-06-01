using System.Text;
using System.Text.Json;

namespace Darkraise.Jobs.Storage;

/// <summary>
/// File-based JSON implementation of <see cref="IJobStorage"/>.
/// Stores jobs in separate JSON files with async locking for thread safety.
/// </summary>
public sealed class FileJobStorage : IJobStorage, IDisposable
{
    private readonly FileStorageOptions _options;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private string JobsFilePath => Path.Combine(_options.Directory, "jobs.json");
    private string RecurringFilePath => Path.Combine(_options.Directory, "recurring.json");
    private string HistoryDirectory => Path.Combine(_options.Directory, "history");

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
    public async Task CreateJobAsync(JobRecord job)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        jobs[job.Id] = job;
        await WriteJobsAsync(jobs);
    }

    /// <inheritdoc />
    public async Task<JobRecord?> GetJobAsync(string jobId)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        return jobs.GetValueOrDefault(jobId);
    }

    /// <inheritdoc />
    public async Task UpdateJobAsync(JobRecord job)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        if (jobs.ContainsKey(job.Id))
        {
            jobs[job.Id] = job;
            await WriteJobsAsync(jobs);
        }
    }

    /// <inheritdoc />
    public async Task DeleteJobAsync(string jobId)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        if (jobs.Remove(jobId))
        {
            await WriteJobsAsync(jobs);
        }
    }

    // --- Querying ---

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(JobState state, int skip = 0, int take = 50)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        return jobs.Values.Where(j => j.State == state).OrderByDescending(j => j.CreatedAt).Skip(skip).Take(take).ToList();
    }

    /// <inheritdoc />
    public async Task<JobRecord?> FetchNextJobAsync(string serverName)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();

        var next = jobs.Values.Where(j => j.State == JobState.Enqueued).OrderBy(j => j.CreatedAt).FirstOrDefault();

        if (next is null)
            return null;

        next.State = JobState.Processing;
        next.StartedAt = DateTime.UtcNow;
        next.ServerName = serverName;
        await WriteJobsAsync(jobs);

        return next;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(DateTime now)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        return jobs
            .Values.Where(j => j.State == JobState.Scheduled && j.ScheduledAt.HasValue && j.ScheduledAt.Value <= now)
            .OrderBy(j => j.ScheduledAt)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(DateTime now)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();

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

        await WriteJobsAsync(jobs);
        return due;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(DateTime now)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        return jobs
            .Values.Where(j =>
                j.State == JobState.Failed && j.NextRetryAt.HasValue && j.NextRetryAt.Value <= now && j.RetryCount < j.MaxRetries
            )
            .OrderBy(j => j.NextRetryAt)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(string parentJobId)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        return jobs.Values.Where(j => j.ParentJobId == parentJobId && j.State == JobState.AwaitingParent).ToList();
    }

    /// <inheritdoc />
    public async Task<JobStatistics> GetStatisticsAsync()
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        var recurring = await ReadRecurringAsync();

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
                case JobState.AwaitingParent:
                    stats.AwaitingParent++;
                    break;
            }
        }

        return stats;
    }

    // --- Recurring Jobs ---

    /// <inheritdoc />
    public async Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var recurring = await ReadRecurringAsync();
        recurring[recurringJob.Id] = recurringJob;
        await WriteRecurringAsync(recurring);
    }

    /// <inheritdoc />
    public async Task<RecurringJobRecord?> GetRecurringJobAsync(string recurringJobId)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var recurring = await ReadRecurringAsync();
        return recurring.GetValueOrDefault(recurringJobId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync()
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var recurring = await ReadRecurringAsync();
        return recurring.Values.ToList();
    }

    /// <inheritdoc />
    public async Task DeleteRecurringJobAsync(string recurringJobId)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var recurring = await ReadRecurringAsync();
        if (recurring.Remove(recurringJobId))
        {
            await WriteRecurringAsync(recurring);
        }
    }

    // --- History ---

    /// <inheritdoc />
    public async Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var history = await ReadHistoryAsync(jobId);
        history.Add(entry);

        // Trim to max entries
        if (history.Count > _options.MaxHistoryEntriesPerJob)
        {
            history.RemoveRange(0, history.Count - _options.MaxHistoryEntriesPerJob);
        }

        await WriteHistoryAsync(jobId, history);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        return await ReadHistoryAsync(jobId);
    }

    // --- Maintenance ---

    /// <inheritdoc />
    public async Task<int> PurgeJobsAsync(DateTime completedBefore, DateTime failedBefore)
    {
        using var lk = await StorageLock.AcquireAsync(_lock);
        var jobs = await ReadJobsAsync();
        var purged = 0;

        var toPurge = jobs
            .Values.Where(j =>
                (j.State == JobState.Succeeded && j.CompletedAt.HasValue && j.CompletedAt.Value < completedBefore)
                || (j.State == JobState.Failed && j.CompletedAt.HasValue && j.CompletedAt.Value < failedBefore)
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
            await WriteJobsAsync(jobs);
        }

        return purged;
    }

    // --- Internal file I/O ---

    private async Task<Dictionary<string, JobRecord>> ReadJobsAsync()
    {
        if (!File.Exists(JobsFilePath))
            return new Dictionary<string, JobRecord>();

        try
        {
            var content = await File.ReadAllTextAsync(JobsFilePath, Encoding.UTF8);
            var list = JsonSerializer.Deserialize<List<JobRecord>>(content, JsonOptions);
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

    private async Task WriteJobsAsync(Dictionary<string, JobRecord> jobs)
    {
        var content = JsonSerializer.Serialize(jobs.Values.ToList(), JsonOptions);
        var tempPath = JobsFilePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, Encoding.UTF8);
        File.Move(tempPath, JobsFilePath, overwrite: true);
    }

    private async Task<Dictionary<string, RecurringJobRecord>> ReadRecurringAsync()
    {
        if (!File.Exists(RecurringFilePath))
            return new Dictionary<string, RecurringJobRecord>();

        try
        {
            var content = await File.ReadAllTextAsync(RecurringFilePath, Encoding.UTF8);
            var list = JsonSerializer.Deserialize<List<RecurringJobRecord>>(content, JsonOptions);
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

    private async Task WriteRecurringAsync(Dictionary<string, RecurringJobRecord> recurring)
    {
        var content = JsonSerializer.Serialize(recurring.Values.ToList(), JsonOptions);
        var tempPath = RecurringFilePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, Encoding.UTF8);
        File.Move(tempPath, RecurringFilePath, overwrite: true);
    }

    private string GetHistoryFilePath(string jobId)
    {
        var safeId = Path.GetFileName(jobId);
        if (string.IsNullOrEmpty(safeId) || safeId != jobId)
            throw new ArgumentException("Invalid job ID.", nameof(jobId));

        return Path.Combine(HistoryDirectory, $"{safeId}.json");
    }

    private async Task<List<JobHistoryEntry>> ReadHistoryAsync(string jobId)
    {
        var path = GetHistoryFilePath(jobId);
        if (!File.Exists(path))
            return [];

        try
        {
            var content = await File.ReadAllTextAsync(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<JobHistoryEntry>>(content, JsonOptions) ?? [];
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

    private async Task WriteHistoryAsync(string jobId, List<JobHistoryEntry> history)
    {
        var path = GetHistoryFilePath(jobId);
        var content = JsonSerializer.Serialize(history, JsonOptions);
        var tempPath = path + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, Encoding.UTF8);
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
