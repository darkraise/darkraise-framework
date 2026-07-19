namespace Darkraise.Win32UIShowcase.Dashboard.ViewModels;

using Darkraise.DependencyInjection;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// The "Darkraise Jobs" shell (dashboard spec §2/§6): six pages in Monitoring/System sections
/// (Overview is the real screen, the rest are canonical placeholders), the app bar (breadcrumb,
/// Ctrl+K search, New job, bell, account cluster), the job-server sidebar footer card, and the
/// status bar. Hosted in the framework <see cref="AppShellView"/> via ShowcaseWindows.OpenScreen;
/// transient so every window opens over fresh controls.
/// </summary>
[ViewModel(ServiceLifetime.Transient)]
public sealed class DashboardShellViewModel : AppShellViewModel, IWindowAware
{
    private const int VkK = 0x4B;

    private static ThemeTokens Tokens => ThemeManager.Current;

    private readonly TextBox _searchInput;
    private Window? _window;

    public DashboardShellViewModel()
    {
        DisplayName = "Darkraise Jobs";
        TitleMode = ShellTitleMode.AppOnly;
        TitleIcon = new Icon
        {
            Kind = IconKind.Zap,
            IconSize = 18,
            Color = ThemeColor.Primary,
        };

        AddScreenPage("overview", "Overview", IconKind.LayoutDashboard, CreateOverview, "Monitoring");
        AddPlaceholderPage(
            "jobs",
            "Jobs",
            IconKind.Briefcase,
            "Monitoring",
            "Job definitions are not part of this showcase.",
            "Create, pause, and schedule automation jobs from this page.",
            badge: "3"
        );
        AddPlaceholderPage(
            "schedules",
            "Schedules",
            IconKind.CalendarClock,
            "Monitoring",
            "Schedules are not part of this showcase.",
            "Cron timelines and calendar views land here."
        );
        AddPlaceholderPage(
            "storage",
            "Storage",
            IconKind.Database,
            "System",
            "Storage settings are not part of this showcase.",
            "Job persistence lives in EF Core (SQLite)."
        );
        AddPlaceholderPage(
            "logs",
            "Logs",
            IconKind.ScrollText,
            "System",
            "Logs are not part of this showcase.",
            "Structured run output and worker logs stream here."
        );
        AddPlaceholderPage(
            "settings",
            "Settings",
            IconKind.Settings,
            "System",
            "Dashboard settings are not part of this showcase.",
            "The Halcyon showcase covers the full settings screen."
        );

        _searchInput = new TextBox();
        AppBar = BuildAppBar();
        BottomPanel = BuildStatusBar();
        SidebarFooter = BuildJobServerCard();
    }

    public void OnWindowReady(Window window)
    {
        _window = window;
        FocusHotkey.Attach(window, new KeyChord(VkK, Ctrl: true, Shift: false, Alt: false), _searchInput);
    }

    private OverviewViewModel CreateOverview()
    {
        var vm = Resolve<OverviewViewModel>();
        vm.HostWindow = _window;
        vm.ToastPresenter = (title, message, variant) =>
            Toast.Show(_window, title, message, variant, position: NotificationPosition.BottomRight);
        return vm;
    }

    private void AddPlaceholderPage(
        string key,
        string label,
        IconKind icon,
        string category,
        string line,
        string hint,
        string? badge = null
    )
    {
        AddControlPage(
            key,
            label,
            icon,
            () =>
            {
                var back = View.Button("Back to overview").Variant(ButtonVariant.Secondary).Size(ButtonSize.Sm).Build();
                back.Click += () => _ = NavigateAsync("overview");
                return PlaceholderPane.Build(icon, line, hint, back);
            },
            category,
            badge
        );
    }

    // ── App bar ──

    private AppBar BuildAppBar()
    {
        var crumbRoot = View.Label("Jobs").FontSize(FontSize.Body).Muted().Build();
        var crumbSep = View.Icon(IconKind.ChevronRight).Size(14).Color(ThemeColor.Subtle).Build();
        var crumbPage = View.Label("Overview").FontSize(FontSize.Title).Build();
        var breadcrumb = View.HStack(crumbRoot, crumbSep, crumbPage).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        breadcrumb.Margin = new Margin(Tokens.SpacingMd, 0, 0, 0);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ActiveItem) || ActiveItem is not { } page)
                return;
            // The root crumb already reads "Jobs"; on the Jobs page itself, drop the duplicate page
            // crumb (and its separator) so the bar reads "Jobs", not "Jobs › Jobs".
            bool duplicatesRoot = page.DisplayName == crumbRoot.Text;
            crumbSep.Visible = !duplicatesRoot;
            crumbPage.Visible = !duplicatesRoot;
            crumbPage.Text = page.DisplayName;
        };

        var search = new AdornedInput(_searchInput) { Placeholder = "Search jobs, runs, schedules", Width = 300 };
        search.Prefix = View.Icon(IconKind.Search).Size(16).Color(ThemeColor.Muted).Build();
        search.Suffix = KbdChord.Build(plusSeparators: false, "Ctrl", "K");

        var newJob = View.Button("New job…").Variant(ButtonVariant.Primary).Size(ButtonSize.Sm).Build();
        newJob.Icon = IconKind.Plus;
        newJob.Click += () =>
            Toast.Show(
                _window,
                "New job",
                "Creating jobs is not part of this showcase.",
                SemanticVariant.Info,
                position: NotificationPosition.BottomRight
            );

        var bell = new NotificationBell { UnreadCount = 3 };

        var trailing = View.HStack(newJob, bell, BuildAccountCluster()).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        trailing.Margin = new Margin(0, 0, Tokens.SpacingMd, 0);

        return new AppBar
        {
            Height = 56,
            Leading = breadcrumb,
            Center = search,
            Trailing = trailing,
        };
    }

    private static Control BuildAccountCluster()
    {
        var name = View.Label("Quang Nguyen").FontSize(FontSize.Small).Build();
        name.FontWeight = 600;
        var role = View.Label("Administrator").FontSize(FontSize.Caption).Color(ThemeColor.Subtle).Build();
        var cluster = View.HStack(
                View.Avatar("QN", Avatar.AvatarSize.Sm),
                View.VStack(name, role).Gap(StackGap.None).Build(),
                View.Icon(IconKind.ChevronDown).Size(14).Color(ThemeColor.Muted).Build()
            )
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();
        cluster.Cursor = CursorType.Hand;
        MakeInert(cluster);

        var menu = new DropdownMenu { Target = cluster };
        menu.AddItem("Profile", IconKind.User, () => { });
        menu.AddSeparator();
        menu.AddItem("Sign out", IconKind.LogOut, () => { });
        return cluster;
    }

    // The cluster row is the single click target for its dropdown — display children must
    // not intercept the hit-test (deepest-hit rule).
    private static void MakeInert(Control control)
    {
        if (control is ContainerControl container)
        {
            foreach (var child in container.Children)
            {
                child.IsHitTestVisible = false;
                MakeInert(child);
            }
        }
    }

    // ── Status bar ──

    private static Panel BuildStatusBar()
    {
        var leading = View.HStack(
                StatusBarPanel.DotCell(DashboardSeed.StatusConnected, ThemeColor.Success),
                StatusBarPanel.Divider(),
                StatusBarPanel.TextCell(DashboardSeed.StatusWorkers),
                StatusBarPanel.Divider(),
                StatusBarPanel.TextCell(DashboardSeed.StatusQueue)
            )
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();

        return StatusBarPanel.Build(
            leading,
            StatusBarPanel.TextCell(DashboardSeed.StatusStorage),
            StatusBarPanel.Divider(),
            StatusBarPanel.MonoCell(DashboardSeed.StatusRefreshed)
        );
    }

    // ── Sidebar footer ──

    private static Control BuildJobServerCard()
    {
        var title = View.Label("Job server").FontSize(FontSize.Small).Build();
        title.FontWeight = 600;
        var detail = View.Label("Online · 4 workers").FontSize(FontSize.Caption).Color(ThemeColor.Subtle).Build();
        var row = View.HStack(new HaloDot(), View.VStack(title, detail).Gap(StackGap.None).Build())
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();

        var card = new FooterCard { Padding = new Padding(10, 8), Margin = new Margin(8) };
        card.Add(row);
        return card;
    }

    private sealed class FooterCard : Panel
    {
        public FooterCard() => Surface = SurfaceLevel.Raised;

        protected override BoxStyle ComputeBoxStyle() =>
            base.ComputeBoxStyle() with
            {
                BorderColor = Tokens.BorderSubtle,
                BorderWidth = 1,
                Radius = new CornerRadius(Tokens.RadiusMd),
            };
    }

    /// <summary>8px Success disc with a 3px subtle halo ring (spec §7's status-dot recipe).</summary>
    private sealed class HaloDot : Control
    {
        public HaloDot() => IsHitTestVisible = false;

        public override Size MeasureOverride(Size available) => new(14, 14);

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            var success = ThemeManager.Current.Success.Base;
            ctx.FillEllipse(0, 0, 14, 14, success.WithAlpha(70));
            ctx.FillEllipse(3, 3, 8, 8, success);
        }
    }
}
