namespace Darkraise.Win32UIShowcase.Launcher;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// The five showcase apps. Every app is placeholder-launch until its stage lands:
/// the descriptor opens a real top-level window (through <see cref="ShowcaseWindows"/>,
/// so re-launch activates) at the app's final size, hosting a <see cref="PlaceholderPane"/>
/// and the canonical status bar.
/// </summary>
public static class ShowcaseApps
{
    public static IReadOnlyList<ShowcaseAppDescriptor> All { get; } =
    [
        Placeholder(
            "settings",
            "Halcyon",
            "A grouped settings screen: theme tiles, accent swatches, dirty tracking, danger zone.",
            IconKind.Settings,
            mark: "H",
            stage: 1,
            width: 980,
            height: 764,
            minWidth: 800,
            minHeight: 600
        ),
        Placeholder(
            "dashboard",
            "Darkraise Jobs",
            "A job-automation dashboard: KPI cards, charts, and a recent-runs data grid.",
            IconKind.Zap,
            mark: "",
            stage: 2,
            width: 1200,
            height: 760,
            minWidth: 960,
            minHeight: 600
        ),
        Placeholder(
            "code-editor",
            "Darkraise Studio",
            "An IDE-style shell putting the code editor at hero scale: tabs, explorer, find bar.",
            IconKind.Code,
            mark: "D",
            stage: 3,
            width: 1200,
            height: 760,
            minWidth: 900,
            minHeight: 600
        ),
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
        Placeholder(
            "photo",
            "Darkfoto",
            "A photo-editor workspace: custom canvas, crop overlay, adjustment sliders, layers.",
            IconKind.Image,
            mark: "Df",
            stage: 5,
            width: 1280,
            height: 800,
            minWidth: 1020,
            minHeight: 600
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
            StatusBarPanel.MonoCell($"Stage {d.Stage} of 5")
        );
        var root = View.DockPanel().Dock(statusBar, DockPosition.Bottom).Fill(pane).Build();
        window.Add(root);

        window.Show();
        window.SetAppIcon(AppIcon.FromKind(d.Icon));
        return window;
    }
}
