namespace Darkraise.Jobs.Storage.Database;

/// <summary>One row of the jobs table: the public properties of <see cref="JobRecord"/> and the claim.</summary>
internal sealed class JobRow
{
    public string Id { get; set; } = "";

    public string JobTypeName { get; set; } = "";

    public string? ArgsTypeName { get; set; }

    public string? SerializedArgs { get; set; }

    public JobState State { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ScheduledAt { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public int RetryCount { get; set; }

    public int MaxRetries { get; set; }

    public DateTime? NextRetryAt { get; set; }

    public string? LastError { get; set; }

    public string? LastErrorStackTrace { get; set; }

    public string? ParentJobId { get; set; }

    public string? RecurringJobId { get; set; }

    public string? ServerName { get; set; }

    public int? TimeoutSeconds { get; set; }

    public int? RetryBaseDelaySeconds { get; set; }

    public DateTime? CancellationRequestedAt { get; set; }

    public string? ClaimId { get; set; }

    public DateTime? HeartbeatAt { get; set; }
}
