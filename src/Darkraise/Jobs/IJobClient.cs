using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Jobs;

/// <summary>
/// Client API for creating and managing background jobs.
/// </summary>
public interface IJobClient
{
    /// <summary>
    /// Enqueues a fire-and-forget job for immediate execution.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <returns>The job identifier.</returns>
    Task<string> EnqueueAsync<TJob>()
        where TJob : IJob;

    /// <summary>
    /// Enqueues a fire-and-forget job with arguments for immediate execution.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <typeparam name="TArgs">The arguments type.</typeparam>
    /// <param name="args">The job arguments.</param>
    /// <returns>The job identifier.</returns>
    Task<string> EnqueueAsync<TJob, TArgs>(TArgs args)
        where TJob : IJob<TArgs>;

    /// <summary>
    /// Schedules a job to execute after the specified delay.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <param name="delay">The delay before execution.</param>
    /// <returns>The job identifier.</returns>
    Task<string> ScheduleAsync<TJob>(TimeSpan delay)
        where TJob : IJob;

    /// <summary>
    /// Schedules a job to execute at the specified time.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <param name="scheduledAt">The time to execute.</param>
    /// <returns>The job identifier.</returns>
    Task<string> ScheduleAsync<TJob>(DateTime scheduledAt)
        where TJob : IJob;

    /// <summary>
    /// Schedules a job with arguments to execute after the specified delay.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <typeparam name="TArgs">The arguments type.</typeparam>
    /// <param name="args">The job arguments.</param>
    /// <param name="delay">The delay before execution.</param>
    /// <returns>The job identifier.</returns>
    Task<string> ScheduleAsync<TJob, TArgs>(TArgs args, TimeSpan delay)
        where TJob : IJob<TArgs>;

    /// <summary>
    /// Schedules a job with arguments to execute at the specified time.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <typeparam name="TArgs">The arguments type.</typeparam>
    /// <param name="args">The job arguments.</param>
    /// <param name="scheduledAt">The time to execute.</param>
    /// <returns>The job identifier.</returns>
    Task<string> ScheduleAsync<TJob, TArgs>(TArgs args, DateTime scheduledAt)
        where TJob : IJob<TArgs>;

    /// <summary>
    /// Adds or updates a recurring job.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <param name="recurringJobId">A unique identifier for the recurring job.</param>
    /// <param name="cronExpression">The cron expression for scheduling.</param>
    Task AddRecurringAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TJob>(
        string recurringJobId,
        string cronExpression
    )
        where TJob : IJob;

    /// <summary>
    /// Adds or updates a recurring job with arguments.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <typeparam name="TArgs">The arguments type.</typeparam>
    /// <param name="recurringJobId">A unique identifier for the recurring job.</param>
    /// <param name="cronExpression">The cron expression for scheduling.</param>
    /// <param name="args">The job arguments.</param>
    Task AddRecurringAsync<TJob, TArgs>(string recurringJobId, string cronExpression, TArgs args)
        where TJob : IJob<TArgs>;

    /// <summary>
    /// Creates a continuation job that executes after the parent job succeeds.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <param name="parentJobId">The parent job identifier.</param>
    /// <returns>The continuation job identifier.</returns>
    Task<string> ContinueWithAsync<TJob>(string parentJobId)
        where TJob : IJob;

    /// <summary>
    /// Creates a continuation job with arguments that executes after the parent job succeeds.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <typeparam name="TArgs">The arguments type.</typeparam>
    /// <param name="parentJobId">The parent job identifier.</param>
    /// <param name="args">The job arguments.</param>
    /// <returns>The continuation job identifier.</returns>
    Task<string> ContinueWithAsync<TJob, TArgs>(string parentJobId, TArgs args)
        where TJob : IJob<TArgs>;

    /// <summary>
    /// Deletes a job, in whatever state it is. Every continuation still awaiting it, and every continuation below
    /// those, ends <see cref="JobState.Failed"/>. A running job is stopped on whichever server runs it, where the
    /// store keeps claims (<see cref="Storage.FileJobStorage"/>): its worker's next claim renewal finds the claim gone
    /// and cancels the body, and the outcome it writes is refused.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>True if the job was deleted.</returns>
    Task<bool> DeleteAsync(string jobId);

    /// <summary>
    /// Requests cancellation of a job. A job that has not started yet becomes
    /// <see cref="JobState.Cancelled"/> immediately. A job already running is signalled, and
    /// reaches <see cref="JobState.Cancelled"/> when it stops. Once the job is cancelled, every continuation still
    /// awaiting it, and every continuation below those, ends <see cref="JobState.Failed"/>.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// True if cancellation was applied or requested; false if the job does not exist or has
    /// already reached a terminal state.
    /// </returns>
    Task<bool> CancelAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-enqueues a failed, deleted, or cancelled job. Continuations that failed with the job stay
    /// <see cref="JobState.Failed"/>: a requeue does not bring them back.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>True if the job was re-enqueued.</returns>
    Task<bool> RequeueAsync(string jobId);

    /// <summary>
    /// Removes a recurring job definition.
    /// </summary>
    /// <param name="recurringJobId">The recurring job identifier.</param>
    Task RemoveRecurringAsync(string recurringJobId);

    /// <summary>
    /// Triggers a recurring job to execute immediately (outside its schedule).
    /// </summary>
    /// <remarks>
    /// The trigger records the new job as the recurring job's last execution and leaves its schedule as it is. When a
    /// scheduler pass advanced the recurring job after the trigger read it, the trigger writes over that version only
    /// if the pass ran earlier than the trigger; a later pass keeps its last execution.
    /// </remarks>
    /// <param name="recurringJobId">The recurring job identifier.</param>
    /// <returns>The job identifier of the triggered instance.</returns>
    /// <exception cref="InvalidOperationException">
    /// The recurring job does not exist, or its job type is not registered with <c>AddJob</c> (always the case for a
    /// client built with the public constructor, which has no registry).
    /// </exception>
    Task<string> TriggerRecurringAsync(string recurringJobId);
}
