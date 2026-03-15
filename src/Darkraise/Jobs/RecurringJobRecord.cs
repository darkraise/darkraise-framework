namespace Darkraise.Jobs;

/// <summary>
/// Represents a recurring job definition.
/// </summary>
public sealed class RecurringJobRecord
{
    /// <summary>
    /// Gets or sets the unique recurring job identifier.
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
    /// Gets or sets the cron expression string.
    /// </summary>
    public required string CronExpression { get; set; }

    /// <summary>
    /// Gets or sets when the recurring job was created.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets when the recurring job was last executed.
    /// </summary>
    public DateTime? LastExecutedAt { get; set; }

    /// <summary>
    /// Gets or sets when the next execution is scheduled.
    /// </summary>
    public DateTime? NextExecutionAt { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the last enqueued job instance.
    /// </summary>
    public string? LastJobId { get; set; }

    /// <summary>
    /// Gets or sets the state of the last enqueued job instance.
    /// </summary>
    public JobState? LastJobState { get; set; }
}
