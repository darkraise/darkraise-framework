using Darkraise.Logging;

namespace Darkraise.Jobs.Storage;

/// <summary>
/// File-based JSON implementation of <see cref="IJobStorage"/>.
/// Stores jobs in separate JSON files. Every operation runs under a lock that is exclusive
/// both in-process and across processes, so multiple job servers may share one directory.
/// Every write keeps the previous content of a file as <c>&lt;file&gt;.bak</c>. A store file that cannot be read is
/// restored from its backup, or the operation throws <see cref="JobStorageCorruptedException"/>; it is never read
/// as empty. A job's history file with no readable backup restarts empty.
/// </summary>
/// <remarks>
/// <see cref="FetchNextJobAsync"/> gives the job a claim that its worker renews; an update or a renewal under another
/// claim is refused, and the abandoned-job sweep re-enqueues only a job whose claim has gone unrenewed for
/// <see cref="JobsOptions.AbandonedJobTimeout"/>. Every process sharing a directory runs a version with claims:
/// an older one drops every claim when it writes, so the running jobs of the newer ones are cancelled and run again.
/// </remarks>
public sealed class FileJobStorage : IJobStorage, IDisposable
{
    private readonly FileStorageOptions _options;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ISimpleLogger? _logger;
    private readonly TimeProvider _timeProvider;

    private string JobsFilePath => Path.Combine(_options.Directory, "jobs.json");
    private string RecurringFilePath => Path.Combine(_options.Directory, "recurring.json");
    private string HistoryDirectory => Path.Combine(_options.Directory, "history");
    private string LockFilePath => Path.Combine(_options.Directory, ".lock");

    internal Action<string>? DeleteFileForTest { get; set; }

    internal Func<string, string, IEnumerable<string>>? EnumerateFilesForTest { get; set; }

    /// <summary>
    /// Creates a new file-based job storage.
    /// </summary>
    /// <param name="options">The storage options.</param>
    public FileJobStorage(FileStorageOptions? options = null)
        : this(options, null) { }

    /// <summary>
    /// Creates a new file-based job storage that reports restored and unreadable files through a logger.
    /// </summary>
    /// <param name="options">The storage options.</param>
    /// <param name="logger">The logger that receives a warning for each restored or unreadable file, or null for none.</param>
    public FileJobStorage(FileStorageOptions? options, ISimpleLogger? logger)
        : this(options, logger, TimeProvider.System) { }

    internal FileJobStorage(FileStorageOptions? options, ISimpleLogger? logger, TimeProvider timeProvider)
    {
        _options = options ?? new FileStorageOptions();
        _logger = logger;
        _timeProvider = timeProvider;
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
        if (!jobs.TryGetValue(job.Id, out var persisted) || persisted.State != expectedState || !HoldsClaim(persisted, job))
            return false;

        if (job.State == JobState.Processing)
        {
            job.HeartbeatAt = Later(persisted.HeartbeatAt, job.HeartbeatAt);
        }
        else
        {
            job.ClaimId = null;
            job.HeartbeatAt = null;
        }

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

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        next.State = JobState.Processing;
        next.StartedAt = now;
        next.ServerName = serverName;
        next.ClaimId = Guid.NewGuid().ToString("N");
        next.HeartbeatAt = now;
        await WriteJobsAsync(jobs, cancellationToken);

        return next;
    }

    /// <inheritdoc />
    public async Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default)
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        if (!jobs.TryGetValue(job.Id, out var persisted) || persisted.State != JobState.Processing || !HoldsClaim(persisted, job))
            return false;

        persisted.HeartbeatAt = now;
        await WriteJobsAsync(jobs, cancellationToken);
        job.HeartbeatAt = now;
        return true;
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

    /// <inheritdoc />
    public async Task<bool> TryAdvanceRecurringJobAsync(
        RecurringJobRecord recurringJob,
        DateTime? expectedNextExecutionAt,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var recurring = await ReadRecurringAsync(cancellationToken);
        if (!recurring.TryGetValue(recurringJob.Id, out var persisted) || persisted.NextExecutionAt != expectedNextExecutionAt)
            return false;

        recurring[recurringJob.Id] = recurringJob;
        await WriteRecurringAsync(recurring, cancellationToken);
        return true;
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

        var copies = toPurge.Count > 0 ? CorruptedHistoryCopies() : [];
        foreach (var id in toPurge)
        {
            if (DeleteHistoryFiles(id, copies) is { } kept)
            {
                _logger?.Warning($"Job {id} was not purged: '{kept}' could not be deleted; the next purge tries again.");
                continue;
            }

            jobs.Remove(id);
            purged++;
        }

        if (purged > 0)
        {
            await WriteJobsAsync(jobs, cancellationToken);
        }

        return purged;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(
        DateTime abandonedBefore,
        CancellationToken cancellationToken = default
    )
    {
        using var lk = await StorageLock.AcquireAsync(_lock, LockFilePath, cancellationToken);
        var jobs = await ReadJobsAsync(cancellationToken);
        var requeued = new List<JobRecord>();

        foreach (var job in jobs.Values)
        {
            if (
                job.State != JobState.Processing
                || (job.HeartbeatAt ?? job.StartedAt) is not { } lastSeen
                || lastSeen > abandonedBefore
            )
                continue;

            job.State = JobState.Enqueued;
            job.StartedAt = null;
            job.ServerName = null;
            job.CancellationRequestedAt = null;
            job.ClaimId = null;
            job.HeartbeatAt = null;
            requeued.Add(job);
        }

        if (requeued.Count > 0)
        {
            await WriteJobsAsync(jobs, cancellationToken);
        }

        return requeued;
    }

    private static bool HoldsClaim(JobRecord persisted, JobRecord job) =>
        string.Equals(persisted.ClaimId, job.ClaimId, StringComparison.Ordinal);

    private static DateTime? Later(DateTime? first, DateTime? second) =>
        first is null ? second
        : second is null ? first
        : first > second ? first
        : second;

    // --- Internal file I/O ---

    private DurableFileOptions StoreFileOptions => new(Flush: true, RestartEmptyWhenUnrecoverable: false, _logger);

    private DurableFileOptions HistoryFileOptions => new(Flush: false, RestartEmptyWhenUnrecoverable: true, _logger);

    private async Task<Dictionary<string, JobRecord>> ReadJobsAsync(CancellationToken cancellationToken)
    {
        var list = await DurableJsonFile.ReadAsync(
            JobsFilePath,
            JobStorageJsonContext.Default.ListJobRecord,
            jobs => HasUniqueIds(jobs, job => job.Id),
            StoreFileOptions,
            cancellationToken
        );
        return list?.ToDictionary(j => j.Id) ?? new Dictionary<string, JobRecord>();
    }

    private Task WriteJobsAsync(Dictionary<string, JobRecord> jobs, CancellationToken cancellationToken) =>
        DurableJsonFile.WriteAsync(
            JobsFilePath,
            jobs.Values.ToList(),
            JobStorageJsonContext.Default.ListJobRecord,
            StoreFileOptions,
            cancellationToken
        );

    private async Task<Dictionary<string, RecurringJobRecord>> ReadRecurringAsync(CancellationToken cancellationToken)
    {
        var list = await DurableJsonFile.ReadAsync(
            RecurringFilePath,
            JobStorageJsonContext.Default.ListRecurringJobRecord,
            recurring => HasUniqueIds(recurring, job => job.Id),
            StoreFileOptions,
            cancellationToken
        );
        return list?.ToDictionary(r => r.Id) ?? new Dictionary<string, RecurringJobRecord>();
    }

    private Task WriteRecurringAsync(Dictionary<string, RecurringJobRecord> recurring, CancellationToken cancellationToken) =>
        DurableJsonFile.WriteAsync(
            RecurringFilePath,
            recurring.Values.ToList(),
            JobStorageJsonContext.Default.ListRecurringJobRecord,
            StoreFileOptions,
            cancellationToken
        );

    private static bool HasUniqueIds<T>(IEnumerable<T?> records, Func<T, string?> idOf)
        where T : class
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            if (record is null || idOf(record) is not { } id || !ids.Add(id))
                return false;
        }

        return true;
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
        var history = await DurableJsonFile.ReadAsync(
            GetHistoryFilePath(jobId),
            JobStorageJsonContext.Default.ListJobHistoryEntry,
            entries => entries.TrueForAll(entry => entry is not null),
            HistoryFileOptions,
            cancellationToken
        );
        return history ?? [];
    }

    private Task WriteHistoryAsync(string jobId, List<JobHistoryEntry> history, CancellationToken cancellationToken) =>
        DurableJsonFile.WriteAsync(
            GetHistoryFilePath(jobId),
            history,
            JobStorageJsonContext.Default.ListJobHistoryEntry,
            HistoryFileOptions,
            cancellationToken
        );

    // The history file goes last, so a job whose purge stopped part way keeps its complete history, and a purged job's
    // history can never come back from a backup.
    private string? DeleteHistoryFiles(string jobId, Dictionary<string, List<string>> copies)
    {
        var path = GetHistoryFilePath(jobId);
        IEnumerable<string> files = copies.TryGetValue(jobId, out var jobCopies) ? jobCopies : [];
        foreach (var file in files.Concat([path + ".tmp", path + ".bak", path]))
        {
            try
            {
                (DeleteFileForTest ?? File.Delete)(file);
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return file;
            }
        }

        return null;
    }

    private Dictionary<string, List<string>> CorruptedHistoryCopies()
    {
        const string marker = ".corrupted-";
        var copies = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        IEnumerable<string> files;
        try
        {
            var pattern = "*" + marker + "*";
            files = (
                EnumerateFilesForTest is { } list
                    ? list(HistoryDirectory, pattern)
                    : System.IO.Directory.EnumerateFiles(HistoryDirectory, pattern)
            ).ToList();
        }
        catch (DirectoryNotFoundException)
        {
            return copies;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The purge goes on without the copies, so a broken directory costs them rather than every purge; a
            // missing directory, above, holds no copies to lose and is not warned about.
            _logger?.Warning(
                $"History directory '{HistoryDirectory}' could not be listed ({ex.Message}); jobs purged now keep their .corrupted-* copies."
            );
            return copies;
        }

        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var stem = name[..name.LastIndexOf(marker, StringComparison.Ordinal)];
            var jobId =
                stem.EndsWith(".json.bak", StringComparison.Ordinal) ? stem[..^".json.bak".Length]
                : stem.EndsWith(".json", StringComparison.Ordinal) ? stem[..^".json".Length]
                : null;
            if (jobId is null)
                continue;
            if (!copies.TryGetValue(jobId, out var list))
                copies[jobId] = list = [];
            list.Add(file);
        }

        return copies;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lock.Dispose();
    }
}
