namespace Darkraise.Win32UIDramlShowcase.Dashboard;

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Dashboard;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// Markup twin of the fluent Overview/Dashboard screen. The KPI stat cards, the chart card, and the
/// recent-runs DataGrid are declared in <c>Dashboard/DashboardShellView.draml</c> and bound to a
/// shared <see cref="OverviewViewModel"/> (the shell VM is an <c>AppShellViewModel</c>; the overview
/// holds the live data). The chart is data-driven, so the shim builds it from the seed and drops it
/// into a named host; the shell VM's own app bar, status bar, and job-server footer card are reused
/// around the body.
/// </summary>
public sealed class DashboardShellView : ViewBase<DashboardShellViewModel>, ITitleBarProvider, IWindowAware
{
    private DashboardShellViewModel _shellVm = null!;
    private OverviewViewModel _overview = null!;
    private Window? _window;

    public WindowTitleBar CreateTitleBar() =>
        new()
        {
            Icon = new Icon
            {
                Kind = IconKind.Zap,
                IconSize = 18,
                Color = ThemeColor.Primary,
            },
            Title = "Darkraise Jobs",
        };

    public void OnWindowReady(Window window)
    {
        _window = window;
        _overview.HostWindow = window;
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The app roots its own assembly (TrimmerRootAssembly), preserving members draml reflects on."
    )]
    protected override Control BuildView(DashboardShellViewModel shellVm)
    {
        _shellVm = shellVm;
        _overview = DarkraiseApplication.Current!.Container.GetRequiredService<OverviewViewModel>();
        _overview.ToastPresenter = (title, message, variant) =>
            Toast.Show(_window, title, message, variant, position: NotificationPosition.BottomRight);
        // Seed the working set synchronously (OnInitializedAsync builds the runs) so the grid's
        // ItemsSource binding has rows the moment the markup loads.
        _ = _overview.ActivateAsync();

        var body = DramlView.LoadFile(PagePath("Dashboard/DashboardShellView"), _overview);
        WireBody(body);

        var content = View.DockPanel().Dock(shellVm.AppBar!, DockPosition.Top).Fill(WrapBody(body.Root)).Build();
        var sidebar = BuildSidebar(shellVm);
        return View.DockPanel()
            .Dock(shellVm.BottomPanel!, DockPosition.Bottom)
            .Dock(sidebar, DockPosition.Left)
            .Fill(content)
            .Build();
    }

    private static Control WrapBody(Control body)
    {
        var host = new Panel { Surface = SurfaceLevel.Base };
        host.Add(body);
        return host;
    }

    private static string PagePath(string relative) => Path.Combine(AppContext.BaseDirectory, relative + ".draml");

    private void WireBody(DramlView body)
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Area,
            Height = 240,
            ShowLegend = true,
            ShowGrid = true,
        };
        ApplyRange(chart, _overview.CurrentRange);
        body.Find<Panel>("chartHost").Add(chart);

        _overview.PropertyChanged += OnOverviewChanged(chart);

        var grid = body.Find<DataGrid>("runsGrid");
        grid.ShowSelectionColumn = true;
        grid.CheckedChanged += items => _overview.SetChecked([.. items.OfType<JobRun>()]);
    }

    private PropertyChangedEventHandler OnOverviewChanged(Chart chart) =>
        (_, e) =>
        {
            if (e.PropertyName == nameof(OverviewViewModel.RangeIndex))
                ApplyRange(chart, _overview.CurrentRange);
        };

    // Replace both series with the range's tables — semantic colors from the live tokens.
    private static void ApplyRange(Chart chart, ChartRange range)
    {
        var tokens = ThemeManager.Current;
        chart.Labels = range.XLabels;
        chart.YMax = range.YMax;
        chart.ClearSeries();
        chart.AddSeries(
            new ChartSeries("Completed", range.Completed) { Color = tokens.Success.Base, Kind = Chart.ChartKind.Area }
        );
        chart.AddSeries(new ChartSeries("Failed", range.Failed) { Color = tokens.Destructive.Base, Kind = Chart.ChartKind.Line });
    }

    // A minimal nav sidebar (Overview is the only live page) reusing the shell VM's job-server footer
    // card. The other items are inert markers — this markup showcase mirrors the Overview screen only.
    private static Control BuildSidebar(DashboardShellViewModel shellVm)
    {
        var sidebar = new Sidebar { ExpandedWidth = 240, ShowCollapseToggle = false };

        var monitoring = sidebar.AddSection("Monitoring");
        var overview = monitoring.AddItem(IconKind.LayoutDashboard, "Overview");
        overview.IsActive = true;
        var jobs = monitoring.AddItem(IconKind.Briefcase, "Jobs");
        jobs.Trailing = new Badge { Text = "3", Size = Badge.BadgeSize.Sm };
        monitoring.AddItem(IconKind.CalendarClock, "Schedules");

        var system = sidebar.AddSection("System");
        system.AddItem(IconKind.Database, "Storage");
        system.AddItem(IconKind.ScrollText, "Logs");
        system.AddItem(IconKind.Settings, "Settings");

        if (shellVm.SidebarFooter is { } footer)
            sidebar.Footer = footer;
        return sidebar;
    }
}
