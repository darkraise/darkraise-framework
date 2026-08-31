namespace Darkraise.Jobs;

/// <summary>
/// Reads the retry and timeout attributes off a job type. Shared so the enqueue path and the
/// recurring-schedule path cannot drift: they previously carried separate copies whose timeout
/// defaults disagreed, so the same job type got different settings depending on how it started.
/// </summary>
internal static class JobAttributeReader
{
    public static (int MaxRetries, int? TimeoutSeconds, int? RetryBaseDelaySeconds) Read(Type jobType, JobsOptions options)
    {
        var maxRetries = options.MaxRetries;
        int? timeoutSeconds = null;
        int? retryBaseDelaySeconds = null;

        var retryAttribute = jobType
            .GetCustomAttributes(typeof(JobRetryAttribute), inherit: true)
            .OfType<JobRetryAttribute>()
            .FirstOrDefault();

        if (retryAttribute is not null)
        {
            maxRetries = retryAttribute.MaxRetries;

            // Zero means "no preference"; leaving it null keeps JobsOptions authoritative.
            if (retryAttribute.RetryBaseDelaySeconds > 0)
                retryBaseDelaySeconds = retryAttribute.RetryBaseDelaySeconds;
        }

        var timeoutAttribute = jobType
            .GetCustomAttributes(typeof(JobTimeoutAttribute), inherit: true)
            .OfType<JobTimeoutAttribute>()
            .FirstOrDefault();

        if (timeoutAttribute is not null)
            timeoutSeconds = timeoutAttribute.TimeoutSeconds;

        // A null timeout or delay means "use JobsOptions at execution time", which keeps the
        // options authoritative instead of freezing their values into the record at enqueue time.
        return (maxRetries, timeoutSeconds, retryBaseDelaySeconds);
    }
}
