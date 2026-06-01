using Darkraise.Jobs.Storage;

namespace Darkraise.Jobs.Client;

/// <summary>
/// Default implementation of <see cref="IJobMonitor"/>.
/// </summary>
public sealed class JobMonitor : IJobMonitor
{
    private readonly IJobStorage _storage;

    /// <summary>
    /// Creates a new job monitor.
    /// </summary>
    /// <param name="storage">The job storage.</param>
    public JobMonitor(IJobStorage storage)
    {
        _storage = storage;
    }

    /// <inheritdoc />
    public Task<JobRecord?> GetJobAsync(string jobId) => _storage.GetJobAsync(jobId);

    /// <inheritdoc />
    public Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(JobState state, int skip = 0, int take = 50) =>
        _storage.GetJobsByStateAsync(state, skip, take);

    /// <inheritdoc />
    public Task<IReadOnlyList<RecurringJobRecord>> GetRecurringJobsAsync() => _storage.GetAllRecurringJobsAsync();

    /// <inheritdoc />
    public Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId) => _storage.GetJobHistoryAsync(jobId);

    /// <inheritdoc />
    public Task<JobStatistics> GetStatisticsAsync() => _storage.GetStatisticsAsync();
}
