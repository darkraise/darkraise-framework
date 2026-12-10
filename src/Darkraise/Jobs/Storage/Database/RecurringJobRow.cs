namespace Darkraise.Jobs.Storage.Database;

/// <summary>One row of the recurring jobs table: the public properties of <see cref="RecurringJobRecord"/>.</summary>
internal sealed class RecurringJobRow
{
    public string Id { get; set; } = "";

    public string JobTypeName { get; set; } = "";

    public string? ArgsTypeName { get; set; }

    public string? SerializedArgs { get; set; }

    public string CronExpression { get; set; } = "";

    public DateTime CreatedAt { get; set; }

    public DateTime? LastExecutedAt { get; set; }

    public DateTime? NextExecutionAt { get; set; }

    public string? LastJobId { get; set; }

    public JobState? LastJobState { get; set; }
}
