namespace Darkraise.Jobs;

/// <summary>
/// Represents a state transition in a job's history.
/// </summary>
public sealed class JobHistoryEntry
{
    /// <summary>
    /// Gets or sets the state the job transitioned to.
    /// </summary>
    public JobState State { get; set; }

    /// <summary>
    /// Gets or sets when the transition occurred.
    /// </summary>
    public DateTime Timestamp { get; set; }

    /// <summary>
    /// Gets or sets the server that processed the transition.
    /// </summary>
    public string? ServerName { get; set; }

    /// <summary>
    /// Gets or sets an optional reason for the transition.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>
    /// Gets or sets the duration spent in the previous state.
    /// </summary>
    public TimeSpan? Duration { get; set; }
}
