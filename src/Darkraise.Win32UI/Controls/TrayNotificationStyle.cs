namespace Darkraise.Win32UI.Controls;

/// <summary>How <see cref="TrayIcon.ShowNotification"/> presents a notification.</summary>
public enum TrayNotificationStyle
{
    /// <summary>The native Windows shell balloon/toast anchored to the tray icon.</summary>
    Balloon,

    /// <summary>An in-app, themed <see cref="NotificationBanner"/> that matches the rest of the UI.</summary>
    Banner,
}
