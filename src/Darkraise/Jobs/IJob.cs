namespace Darkraise.Jobs;

/// <summary>
/// Defines a background job with no arguments.
/// </summary>
public interface IJob
{
    /// <summary>
    /// Executes the job.
    /// </summary>
    /// <param name="context">The job execution context.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a background job with typed arguments.
/// </summary>
/// <typeparam name="TArgs">The type of arguments for the job.</typeparam>
public interface IJob<TArgs> : IJob
{
    /// <summary>
    /// Executes the job with the specified arguments.
    /// </summary>
    /// <param name="args">The job arguments.</param>
    /// <param name="context">The job execution context.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task ExecuteAsync(TArgs args, JobContext context, CancellationToken cancellationToken = default);
}
