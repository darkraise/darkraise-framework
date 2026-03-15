using Darkraise.DependencyInjection;

namespace Darkraise.Jobs;

/// <summary>
/// Provides context information during job execution.
/// </summary>
public sealed class JobContext
{
    /// <summary>
    /// Gets the unique job identifier.
    /// </summary>
    public required string JobId { get; init; }

    /// <summary>
    /// Gets the assembly-qualified type name of the job.
    /// </summary>
    public required string JobTypeName { get; init; }

    /// <summary>
    /// Gets the current retry count.
    /// </summary>
    public int RetryCount { get; init; }

    /// <summary>
    /// Gets the time the job was created.
    /// </summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>
    /// Gets the serialized arguments, if any.
    /// </summary>
    public string? SerializedArgs { get; init; }

    /// <summary>
    /// Gets the recurring job identifier, if this was triggered by a recurring schedule.
    /// </summary>
    public string? RecurringJobId { get; init; }

    /// <summary>
    /// Gets the parent job identifier, if this is a continuation.
    /// </summary>
    public string? ParentJobId { get; init; }

    /// <summary>
    /// Gets the service resolver for the current scope.
    /// </summary>
    public required IServiceResolver Resolver { get; init; }
}
