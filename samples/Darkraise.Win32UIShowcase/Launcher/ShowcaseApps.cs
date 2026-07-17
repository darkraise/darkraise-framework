namespace Darkraise.Win32UIShowcase.Launcher;

using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.Settings.ViewModels;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// The four showcase apps (the photo editor is deferred to the darkfoto repository — see
/// commit 9e74754). Landed stages open their real app window; the rest are
/// placeholder-launch: the descriptor opens a real top-level window (through
/// <see cref="ShowcaseWindows"/>, so re-launch activates) at the app's final size,
/// hosting a <see cref="PlaceholderPane"/> and the canonical status bar.
/// </summary>
public static class ShowcaseApps
{
    public static IReadOnlyList<ShowcaseAppDescriptor> All { get; } =
    [
        new(
            "settings",
            "Halcyon",
            "A grouped settings screen: theme tiles, accent swatches, dirty tracking, danger zone.",
            IconKind.Settings,
            Mark: "H",
            Stage: 1,
            Open: () =>
                ShowcaseWindows.OpenScreen<SettingsViewModel>(
                    DarkraiseApplication.Current!.Container,
                    key: "settings",
                    title: "Halcyon — Settings",
                    size: new Size(980, 764),
                    min: new Size(800, 600),
                    icon: AppIcon.FromKind(IconKind.Settings)
                )
        ),
        new(
            "dashboard",
            "Darkraise Jobs",
            "A job-automation dashboard: KPI cards, charts, and a recent-runs data grid.",
            IconKind.Zap,
            Mark: "",
            Stage: 2,
            Open: () =>
                ShowcaseWindows.OpenScreen<DashboardShellViewModel>(
                    DarkraiseApplication.Current!.Container,
                    key: "dashboard",
                    title: "Darkraise Jobs",
                    size: new Size(1200, 760),
                    min: new Size(960, 600),
                    icon: AppIcon.FromKind(IconKind.Zap)
                )
        ),
        new(
            "code-editor",
            "Darkraise Studio",
            "An IDE-style shell putting the code editor at hero scale: tabs, explorer, find bar.",
            IconKind.Code,
            Mark: "D",
            Stage: 3,
            Open: () =>
                ShowcaseWindows.Open("code-editor", () => new CodeEditor.CodeEditorWindow(), AppIcon.FromKind(IconKind.Code))
        )
        {
            // The app's one-shot ~4s analysis spinner (spec §5.10) must finish before a capture.
            CaptureSettleMs = 4800,
        },
        Placeholder(
            "datamanager",
            "Northwind admin",
            "A full CRUD admin screen: filters, grid editing, bulk actions, pagination, dialogs.",
            IconKind.Database,
            mark: "N",
            stage: 4,
            width: 1120,
            height: 720,
            minWidth: 900,
            minHeight: 620
        ),
    ];

    private static ShowcaseAppDescriptor Placeholder(
        string key,
        string title,
        string tagline,
        IconKind icon,
        string mark,
        int stage,
        int width,
        int height,
        int minWidth,
        int minHeight
    )
    {
        ShowcaseAppDescriptor descriptor = null!;
        descriptor = new ShowcaseAppDescriptor(
            key,
            title,
            tagline,
            icon,
            mark,
            stage,
            () => ShowcaseWindows.Open(key, () => CreatePlaceholderWindow(descriptor, width, height, minWidth, minHeight))
        );
        return descriptor;
    }

    private static Window CreatePlaceholderWindow(ShowcaseAppDescriptor d, int width, int height, int minWidth, int minHeight)
    {
        var window = new Window
        {
            Title = d.Title,
            Width = width,
            Height = height,
            MinWidth = minWidth,
            MinHeight = minHeight,
        };

        var pane = PlaceholderPane.Build(d.Icon, $"{d.Title} arrives in Stage {d.Stage}", d.Tagline);
        var statusBar = StatusBarPanel.Build(
            leading: StatusBarPanel.TextCell("Placeholder"),
            center: null,
            StatusBarPanel.DotCell("Scaffold", Darkraise.Win32UI.Theming.ThemeColor.Success),
            StatusBarPanel.Divider(),
            StatusBarPanel.MonoCell($"Stage {d.Stage} of 4")
        );
        var root = View.DockPanel().Dock(statusBar, DockPosition.Bottom).Fill(pane).Build();
        window.Add(root);

        window.Show();
        window.SetAppIcon(AppIcon.FromKind(d.Icon));
        return window;
    }
}
