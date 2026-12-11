using System.Text.Json.Serialization;

namespace Darkraise.Jobs;

/// <summary>
/// Represents a persisted background job.
/// </summary>
public sealed class JobRecord
{
    /// <summary>
    /// Gets or sets the unique job identifier.
    /// </summary>
    public required string Id { get; set; }

    /// <summary>
    /// Gets or sets the assembly-qualified type name of the job.
    /// </summary>
    public required string JobTypeName { get; set; }

    /// <summary>
    /// Gets or sets the assembly-qualified type name of the arguments, if any.
    /// </summary>
    public string? ArgsTypeName { get; set; }

    /// <summary>
    /// Gets or sets the JSON-serialized arguments, if any.
    /// </summary>
    public string? SerializedArgs { get; set; }

    /// <summary>
    /// Gets or sets the current job state.
    /// </summary>
    public JobState State { get; set; }

    /// <summary>
    /// Gets or sets when the job was created.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets when the job is scheduled to run.
    /// </summary>
    public DateTime? ScheduledAt { get; set; }

    /// <summary>
    /// Gets or sets when the job started processing.
    /// </summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>
    /// Gets or sets when the job completed (succeeded or failed).
    /// </summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>
    /// Gets or sets the current retry count.
    /// </summary>
    public int RetryCount { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of retries.
    /// </summary>
    public int MaxRetries { get; set; }

    /// <summary>
    /// Gets or sets when the next retry should occur.
    /// </summary>
    public DateTime? NextRetryAt { get; set; }

    /// <summary>
    /// Gets or sets the last error message.
    /// </summary>
    public string? LastError { get; set; }

    /// <summary>
    /// Gets or sets the last error stack trace.
    /// </summary>
    public string? LastErrorStackTrace { get; set; }

    /// <summary>
    /// Gets or sets the parent job identifier for continuations.
    /// </summary>
    public string? ParentJobId { get; set; }

    /// <summary>
    /// Gets or sets the recurring job identifier.
    /// </summary>
    public string? RecurringJobId { get; set; }

    /// <summary>
    /// Gets or sets the server name that processed/is processing this job.
    /// </summary>
    public string? ServerName { get; set; }

    /// <summary>
    /// Gets or sets the job execution timeout in seconds.
    /// </summary>
    public int? TimeoutSeconds { get; set; }

    /// <summary>
    /// Gets or sets the base delay in seconds for this job's retry backoff, or null to use
    /// <see cref="JobsOptions.RetryBaseDelay"/>.
    /// </summary>
    public int? RetryBaseDelaySeconds { get; set; }

    /// <summary>
    /// Gets or sets when cancellation was requested for this job, or null if it was never
    /// requested. Set while the job is still running so callers can render a "cancelling"
    /// state; the terminal <see cref="JobState.Cancelled"/> follows when the job stops.
    /// </summary>
    public DateTime? CancellationRequestedAt { get; set; }

    /// <summary>
    /// Gets or sets the claim a store that keeps claims (the file store, the database store) gave the
    /// execution that holds this job, or null when no execution holds it. The store owns it; it is internal so
    /// EF Core does not map it.
    /// </summary>
    [JsonInclude]
    internal string? ClaimId { get; set; }

    /// <summary>
    /// Gets or sets when the execution holding this job last renewed its claim (UTC), or null. The store
    /// that keeps the claim owns it; it is internal so EF Core does not map it.
    /// </summary>
    [JsonInclude]
    internal DateTime? HeartbeatAt { get; set; }
}
