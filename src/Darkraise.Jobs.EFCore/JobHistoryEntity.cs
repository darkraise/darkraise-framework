namespace Darkraise.Jobs.EFCore;

/// <summary>
/// Database entity for job history entries.
/// Adds Id and JobId columns that are not present on the domain <see cref="JobHistoryEntry"/>.
/// </summary>
internal sealed class JobHistoryEntity
{
    public long Id { get; set; }
    public string JobId { get; set; } = "";
    public int State { get; set; }
    public DateTime Timestamp { get; set; }
    public string? ServerName { get; set; }
    public string? Reason { get; set; }
    public long? DurationTicks { get; set; }
}
