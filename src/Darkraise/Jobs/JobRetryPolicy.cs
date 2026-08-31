namespace Darkraise.Jobs;

/// <summary>
/// Specifies the retry policy for a job type.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class JobRetryAttribute : Attribute
{
    /// <summary>
    /// Gets or sets the maximum number of retries.
    /// </summary>
    public int MaxRetries { get; set; }

    /// <summary>
    /// Gets or sets the base delay in seconds for exponential backoff. Zero, the default, means
    /// this job expresses no preference and <see cref="JobsOptions.RetryBaseDelay"/> applies.
    /// </summary>
    public int RetryBaseDelaySeconds { get; set; }

    /// <summary>
    /// Creates a new retry attribute with the specified max retries.
    /// </summary>
    /// <param name="maxRetries">The maximum number of retries.</param>
    public JobRetryAttribute(int maxRetries)
    {
        MaxRetries = maxRetries;
    }
}

/// <summary>
/// Specifies the execution timeout for a job type.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class JobTimeoutAttribute : Attribute
{
    /// <summary>
    /// Gets the timeout in seconds.
    /// </summary>
    public int TimeoutSeconds { get; }

    /// <summary>
    /// Creates a new timeout attribute.
    /// </summary>
    /// <param name="timeoutSeconds">The timeout in seconds.</param>
    public JobTimeoutAttribute(int timeoutSeconds)
    {
        TimeoutSeconds = timeoutSeconds;
    }
}
