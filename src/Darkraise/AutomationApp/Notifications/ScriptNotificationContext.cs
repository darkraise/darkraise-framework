namespace Darkraise.AutomationApp.Notifications;

public class ScriptNotificationContext
{
    public required string ScriptName { get; init; }
    public required StopReason StopReason { get; init; }
    public string? Details { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;
}
