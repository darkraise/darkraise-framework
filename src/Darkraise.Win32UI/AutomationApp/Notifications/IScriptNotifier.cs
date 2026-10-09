namespace Darkraise.Win32UI.AutomationApp.Notifications;

public interface IScriptNotifier
{
    Task NotifyAsync(ScriptNotificationContext context, CancellationToken cancellationToken = default);
}
