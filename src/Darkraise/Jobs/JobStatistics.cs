namespace Darkraise.Jobs;

/// <summary>
/// Aggregate statistics about jobs in the system.
/// </summary>
public sealed class JobStatistics
{
    /// <summary>
    /// Gets or sets the number of enqueued jobs.
    /// </summary>
    public long Enqueued { get; set; }

    /// <summary>
    /// Gets or sets the number of currently processing jobs.
    /// </summary>
    public long Processing { get; set; }

    /// <summary>
    /// Gets or sets the number of scheduled jobs.
    /// </summary>
    public long Scheduled { get; set; }

    /// <summary>
    /// Gets or sets the total number of succeeded jobs.
    /// </summary>
    public long Succeeded { get; set; }

    /// <summary>
    /// Gets or sets the total number of failed jobs.
    /// </summary>
    public long Failed { get; set; }

    /// <summary>
    /// Gets or sets the number of deleted jobs.
    /// </summary>
    public long Deleted { get; set; }

    /// <summary>
    /// Gets or sets the number of recurring job definitions.
    /// </summary>
    public long Recurring { get; set; }

    /// <summary>
    /// Gets or sets the number of jobs awaiting parent completion.
    /// </summary>
    public long AwaitingParent { get; set; }

    /// <summary>
    /// Gets or sets the number of cancelled jobs.
    /// </summary>
    public long Cancelled { get; set; }
}
