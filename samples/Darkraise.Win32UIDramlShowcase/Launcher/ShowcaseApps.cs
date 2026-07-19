namespace Darkraise.Win32UIDramlShowcase.Launcher;

using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UIDramlShowcase.Shared;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.Settings.ViewModels;

/// <summary>
/// The three markup showcase screens (the CodeEditor app is not mirrored in markup — see the plan).
/// Each descriptor opens its real screen window through <see cref="ShowcaseWindows"/>, so
/// re-launching an open screen activates it rather than duplicating it.
/// </summary>
public static class ShowcaseApps
{
    public static IReadOnlyList<ShowcaseAppDescriptor> All { get; } =
    [
        new(
            "settings",
            "Halcyon",
            "A grouped settings screen: theme tiles, accent swatches, dirty tracking, danger zone — in markup.",
            IconKind.Settings,
            Mark: "H",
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
            "A job-automation dashboard: KPI cards, a chart, and a recent-runs data grid — in markup.",
            IconKind.Zap,
            Mark: "",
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
            "datamanager",
            "Northwind admin",
            "A CRUD admin screen: filters, a data grid, bulk actions, pagination, dialogs — in markup.",
            IconKind.Database,
            Mark: "N",
            Open: () =>
                ShowcaseWindows.OpenScreen<DataManagerViewModel>(
                    DarkraiseApplication.Current!.Container,
                    key: "datamanager",
                    title: "Northwind admin",
                    size: new Size(1120, 720),
                    min: new Size(900, 620),
                    icon: AppIcon.FromKind(IconKind.Database)
                )
        ),
    ];
}
