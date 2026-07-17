namespace Darkraise.Win32UIShowcase.Launcher;

using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.Settings.ViewModels;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// The four showcase apps (the photo editor is deferred to the darkfoto repository — see
/// commit 9e74754). Each descriptor opens its real app window through
/// <see cref="ShowcaseWindows"/>, so re-launching an open app activates it rather than
/// duplicating it.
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
        new(
            "datamanager",
            "Northwind admin",
            "A full CRUD admin screen: filters, grid editing, bulk actions, pagination, dialogs.",
            IconKind.Database,
            Mark: "N",
            Stage: 4,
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
