namespace Darkraise.Jobs.Storage.Database;

/// <summary>One row of the job history table: a <see cref="JobHistoryEntry"/> of one job, in insertion order.</summary>
internal sealed class JobHistoryRow
{
    public long Id { get; set; }

    public string JobId { get; set; } = "";

    public JobState State { get; set; }

    public DateTime Timestamp { get; set; }

    public string? ServerName { get; set; }

    public string? Reason { get; set; }

    public TimeSpan? Duration { get; set; }
}
