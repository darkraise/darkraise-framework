using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Jobs;

/// <summary>
/// Configuration options for the background job system.
/// </summary>
public sealed class JobsOptions
{
    private static readonly TimeSpan MaxTimerWait = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
    private int _workerCount = 4;
    private TimeSpan _shutdownTimeout = TimeSpan.FromSeconds(30);
    private TimeSpan _maintenanceInterval = TimeSpan.FromHours(1);
    private TimeSpan _abandonedJobTimeout = TimeSpan.FromHours(1);
    private TimeSpan _abandonedJobSweepInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets the number of concurrent workers. Must be at least 1. Default is 4.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when value is less than 1.</exception>
    public int WorkerCount
    {
        get => _workerCount;
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException(nameof(WorkerCount), value, "WorkerCount must be at least 1.");
            _workerCount = value;
        }
    }

    /// <summary>
    /// Gets or sets the interval at which workers poll for new jobs. Default is 5 seconds.
    /// </summary>
    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets or sets the interval at which the scheduler checks for due scheduled and recurring jobs. Default is 15 seconds.
    /// </summary>
    public TimeSpan SchedulePollingInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gets or sets the default maximum number of retries. Default is 3.
    /// </summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>
    /// Gets or sets the base delay for exponential retry backoff. Default is 30 seconds.
    /// </summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets the default job execution timeout. Default is 30 minutes.
    /// </summary>
    public TimeSpan JobTimeout { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Gets or sets how long completed jobs are retained. Default is 1 day.
    /// </summary>
    public TimeSpan CompletedJobRetention { get; set; } = TimeSpan.FromDays(1);

    /// <summary>
    /// Gets or sets how long failed jobs are retained. Default is 7 days.
    /// </summary>
    public TimeSpan FailedJobRetention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>
    /// Gets or sets the server name for identification. Default is machine name.
    /// </summary>
    public string ServerName { get; set; } = Environment.MachineName;

    /// <summary>
    /// Gets or sets the interval for maintenance tasks (purging old jobs). Default is 1 hour.
    /// </summary>
    /// <remarks><see cref="Timeout.InfiniteTimeSpan"/> never purges.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when the value is not <see cref="Timeout.InfiniteTimeSpan"/> and lies outside 1 to 4,294,967,294
    /// milliseconds.
    /// </exception>
    public TimeSpan MaintenanceInterval
    {
        get => _maintenanceInterval;
        set => _maintenanceInterval = ValidInterval(value, nameof(MaintenanceInterval));
    }

    /// <summary>
    /// Gets or sets how long a <see cref="JobState.Processing"/> job may go without a claim renewal before
    /// maintenance treats it as abandoned and re-enqueues it. A server that crashes mid-job,
    /// or one whose failure bookkeeping itself throws, would otherwise leave the job stuck
    /// forever. Default is 1 hour.
    /// </summary>
    /// <remarks>
    /// A running job's worker renews its claim every quarter of this value (at least 1 millisecond apart and at most
    /// every 49 days), so a job that runs longer on a live server is not re-enqueued. A store without claims measures
    /// from the job's start instead.
    /// <para>
    /// <see cref="Timeout.InfiniteTimeSpan"/> never re-enqueues a job and renews no claim, which gives up three things:
    /// every server sharing a store must set it, since a server with a finite value re-enqueues and runs again the
    /// bodies of a server without renewals; a delete or cancel made on another server no longer stops a running body;
    /// and a lost claim is not detected, so a body whose job was taken over runs on.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when the value is zero or negative other than <see cref="Timeout.InfiniteTimeSpan"/>.
    /// </exception>
    public TimeSpan AbandonedJobTimeout
    {
        get => _abandonedJobTimeout;
        set
        {
            if (value != Timeout.InfiniteTimeSpan && value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(AbandonedJobTimeout),
                    value,
                    "AbandonedJobTimeout must be Timeout.InfiniteTimeSpan or positive."
                );
            }
            _abandonedJobTimeout = value;
        }
    }

    /// <summary>
    /// Gets or sets how often abandoned jobs are swept back into the queue.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="MaintenanceInterval"/> on purpose. Purging old history is
    /// housekeeping and can be hourly; reclaiming a job whose server died is recovery, and
    /// riding on the purge cadence meant a crash could leave a job claimed for the sum of both
    /// intervals. <see cref="Timeout.InfiniteTimeSpan"/> never sweeps.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when the value is not <see cref="Timeout.InfiniteTimeSpan"/> and lies outside 1 to 4,294,967,294
    /// milliseconds.
    /// </exception>
    public TimeSpan AbandonedJobSweepInterval
    {
        get => _abandonedJobSweepInterval;
        set => _abandonedJobSweepInterval = ValidInterval(value, nameof(AbandonedJobSweepInterval));
    }

    /// <summary>
    /// Gets or sets the ceiling for the exponential retry backoff. Default is 1 hour.
    /// </summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Gets or sets how long <see cref="Server.JobServer.StopAsync"/> waits for running jobs and the server's background
    /// loops to end after it has cancelled them. Default is 30 seconds.
    /// </summary>
    /// <remarks>
    /// A job still running when the time is up is left to finish on its own: the stop logs a warning naming it, stops
    /// renewing its claim and returns, and the job stays <see cref="JobState.Processing"/> until the abandoned-job sweep
    /// re-enqueues it after <see cref="AbandonedJobTimeout"/>; whatever outcome it writes after that is refused.
    /// <see cref="TimeSpan.Zero"/> checks once whether everything has ended without waiting, and
    /// <see cref="Timeout.InfiniteTimeSpan"/> waits without a bound, as the server did before this option existed.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when the value is negative other than <see cref="Timeout.InfiniteTimeSpan"/>, or longer than
    /// 4,294,967,294 milliseconds.
    /// </exception>
    public TimeSpan ShutdownTimeout
    {
        get => _shutdownTimeout;
        set
        {
            if (value != Timeout.InfiniteTimeSpan && (value < TimeSpan.Zero || value > MaxTimerWait))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ShutdownTimeout),
                    value,
                    "ShutdownTimeout must be Timeout.InfiniteTimeSpan or between zero and 4294967294 milliseconds."
                );
            }
            _shutdownTimeout = value;
        }
    }

    /// <summary>
    /// Gets or sets the JSON type metadata for job arguments, consulted before reflection. Under NativeAOT, where
    /// reflection-based JSON is off, every arguments type must be in it, or enqueueing a typed job throws
    /// <see cref="NotSupportedException"/>.
    /// </summary>
    public IJsonTypeInfoResolver? TypeInfoResolver { get; set; }

    private static TimeSpan ValidInterval(TimeSpan value, string property)
    {
        if (value != Timeout.InfiniteTimeSpan && (value < TimeSpan.FromMilliseconds(1) || value > MaxTimerWait))
        {
            throw new ArgumentOutOfRangeException(
                property,
                value,
                $"{property} must be Timeout.InfiniteTimeSpan or between 1 and 4294967294 milliseconds."
            );
        }
        return value;
    }
}
