namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class TrayIconDemos
{
    // One shared icon for the demo so navigating away and back never leaves a duplicate in the tray.
    private static TrayIcon? _tray;
    private static Label? _status;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Tray icon",
            IconKind.Bell,
            () =>
                Page(
                    "Tray icon",
                    "A system tray (notification area) icon. It owns a hidden top-level window; clicks and "
                        + "notifications are dispatched on the UI thread, so handlers can touch windows and view models.",
                    BuildPage()
                )
        );
    }

    private static Window? HostOf(Control c)
    {
        for (Control? cursor = c; cursor is not null; cursor = cursor.Parent)
            if (cursor is Window w)
                return w;
        return null;
    }

    private static TrayIcon EnsureTray(Window host)
    {
        if (_tray is not null)
            return _tray;

        var tray = new TrayIcon { Icon = AppIcon.FromKind(IconKind.Sparkles), Tooltip = "Darkraise Win32UI Demo" };
        tray.LeftClick += () =>
        {
            SetStatus("Left-clicked → window activated");
            host.Activate();
        };
        tray.RegistrationFailed += () =>
        {
            host.Activate();
            SetStatus("Tray registration failed; the window remains available.");
        };
        tray.DoubleClick += () => SetStatus("Double-clicked");
        tray.RightClick += () => SetStatus("Right-clicked (context menu)");

        var menu = new ContextMenu();
        menu.Items.Add(
            new MenuItem
            {
                Text = "Open window",
                Icon = IconKind.ExternalLink,
                Command = new RelayCommand(host.Activate),
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Say hello",
                Icon = IconKind.Hand,
                Command = new RelayCommand(() =>
                    tray.ShowNotification(
                        "Hello",
                        "Greetings from the tray icon.",
                        TrayNotificationIcon.Info,
                        TrayNotificationStyle.Banner
                    )
                ),
            }
        );
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(
            new MenuItem
            {
                Text = "Hide icon",
                Icon = IconKind.EyeOff,
                Command = new RelayCommand(() =>
                {
                    host.Activate();
                    tray.Hide();
                }),
            }
        );
        tray.ContextMenu = menu;

        _tray = tray;
        return tray;
    }

    private static void SetStatus(string text)
    {
        if (_status is not null)
            _status.Text = "Last event: " + text;
    }

    private static Control BuildPage()
    {
        _status = new Label { Text = "Last event: —" };
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        Button Action(string text, ButtonVariant variant, Action<TrayIcon> onClick)
        {
            var btn = new Button { Text = text, Variant = variant };
            btn.Click += () =>
            {
                if (HostOf(btn) is { } host)
                    onClick(EnsureTray(host));
            };
            return btn;
        }

        stack.Add(
            Section(
                "Visibility",
                "var tray = new TrayIcon { Icon = AppIcon.FromKind(IconKind.Sparkles), Tooltip = \"My App\" };\n"
                    + "if (tray.TryShow()) window.Hide(); // hide only after registration succeeds\n"
                    + "tray.Hide();   // removes it",
                Row(
                    Action(
                        "Show in tray",
                        ButtonVariant.Primary,
                        t => SetStatus(t.TryShow() ? "Tray icon registered" : "Tray registration failed")
                    ),
                    Action("Hide icon", ButtonVariant.Secondary, t => t.Hide()),
                    Action(
                        "Hide window",
                        ButtonVariant.Secondary,
                        t =>
                        {
                            if (t.TryShow() && _status is { } status)
                                HostOf(status)?.Hide();
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Native balloon notifications",
                "tray.ShowNotification(\"Title\", \"Body text\", TrayNotificationIcon.Warning);",
                Row(
                    Action(
                        "Info",
                        ButtonVariant.Secondary,
                        t => t.ShowNotification("Information", "Something happened.", TrayNotificationIcon.Info)
                    ),
                    Action(
                        "Warning",
                        ButtonVariant.Secondary,
                        t => t.ShowNotification("Warning", "Check your settings.", TrayNotificationIcon.Warning)
                    ),
                    Action(
                        "Error",
                        ButtonVariant.Destructive,
                        t => t.ShowNotification("Error", "Operation failed.", TrayNotificationIcon.Error)
                    )
                )
            )
        );

        stack.Add(
            Section(
                "In-app banner notifications",
                "// Themed NotificationBanner instead of the native balloon — works even when the icon is hidden:\n"
                    + "tray.ShowNotification(\"Title\", \"Body\", TrayNotificationIcon.Info, TrayNotificationStyle.Banner);",
                Row(
                    Action(
                        "Info",
                        ButtonVariant.Secondary,
                        t =>
                            t.ShowNotification(
                                "Information",
                                "Rendered with NotificationBanner.",
                                TrayNotificationIcon.Info,
                                TrayNotificationStyle.Banner
                            )
                    ),
                    Action(
                        "Warning",
                        ButtonVariant.Secondary,
                        t =>
                            t.ShowNotification(
                                "Warning",
                                "Check your settings.",
                                TrayNotificationIcon.Warning,
                                TrayNotificationStyle.Banner
                            )
                    ),
                    Action(
                        "Error",
                        ButtonVariant.Destructive,
                        t =>
                            t.ShowNotification(
                                "Error",
                                "Operation failed.",
                                TrayNotificationIcon.Error,
                                TrayNotificationStyle.Banner
                            )
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Interaction",
                "tray.LeftClick += () => window.Activate();   // restore + focus the app\n"
                    + "tray.ContextMenu = menu;                     // right-click menu (auto-flips on-screen)",
                new Label
                {
                    Text =
                        "Show the icon, then minimize this window and LEFT-CLICK the tray icon to restore it. "
                        + "RIGHT-CLICK opens the menu (it flips above the cursor near the screen edge).",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                }
            )
        );

        stack.Add(Section("Status", _status));
        return stack;
    }
}
