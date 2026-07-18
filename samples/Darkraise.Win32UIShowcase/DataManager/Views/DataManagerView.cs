namespace Darkraise.Win32UIShowcase.DataManager.Views;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.DataManager.Controls;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// The Northwind admin window body (spec §2): a menu title bar, a 208px sidebar with the current
/// item marker and a user footer, an app bar with a view switcher, a live filter row, a checkbox
/// DataGrid with a bulk-action selection bar and real pagination, a Table↔Cards switch, a 24px
/// status bar, and modal edit/add + destructive delete flows. Supplies its own chrome
/// (<see cref="ITitleBarProvider"/>) and grabs the window for Ctrl+K and dialog hosting
/// (<see cref="IWindowAware"/>). No UI leaks into the ViewModel.
/// </summary>
public sealed partial class DataManagerView : ViewBase<DataManagerViewModel>, ITitleBarProvider, IWindowAware
{
    private const int VkK = 0x4B;

    private DataManagerViewModel _vm = null!;
    private Window? _window;

    private TextBox _searchInput = null!;
    private DateRangePicker _dateRange = null!;
    private SelectionBar _selectionBar = null!;

    private readonly List<SidebarItem> _navItems = [];
    private readonly Dictionary<SidebarItem, Control> _pages = [];
    private Panel _bodyHost = null!;

    // ── Title bar (spec §2: AppMark "N", menu, centered muted title) ──

    public WindowTitleBar CreateTitleBar()
    {
        var menu = BuildMenu();
        // FW-3 (Stage 3 verdict): a title-bar-hosted Menu must drop its standalone strip chrome.
        menu.ShowChrome = false;
        // A menu with no explicit width fills whatever it is offered; pin it to its intrinsic
        // width so the DockLayout's Left slot doesn't hand it the whole caption.
        menu.Width = menu.Measure(new Size(int.MaxValue, int.MaxValue)).Width;

        var title = View.Label("Northwind admin").FontSize(FontSize.Sm).Color(ThemeColor.Muted).Build();
        title.FontWeight = 600;
        title.IsHitTestVisible = false;
        var centered = View.HStack(title).Justify(StackJustify.Center).Align(StackAlign.Center).Build();
        var content = View.DockPanel().Dock(menu, DockPosition.Left).Fill(centered).Build();

        return new WindowTitleBar
        {
            Icon = new AppMark { Letter = "N", TileSize = 18 },
            TitleVisible = false,
            Content = content,
        };
    }

    public void OnWindowReady(Window window)
    {
        _window = window;
        FocusHotkey.Attach(window, new KeyChord(VkK, true, false, false), _searchInput);
    }

    // ── Body ──

    protected override Control BuildView(DataManagerViewModel vm)
    {
        _vm = vm;

        var main = BuildMainColumn(vm);
        var sidebar = BuildSidebar(main);
        var statusBar = BuildStatusBar(vm);

        var host = new TeardownPanel { Surface = SurfaceLevel.Base, TearingDown = TeardownView };
        host.Add(_bodyHost);

        return View.DockPanel().Dock(statusBar, DockPosition.Bottom).Dock(sidebar, DockPosition.Left).Fill(host).Build();
    }

    private void TeardownView() => _ = _vm.DeactivateAsync(close: true);

    private sealed class TeardownPanel : Panel
    {
        public Action? TearingDown { get; init; }

        protected override void OnDisposing()
        {
            TearingDown?.Invoke();
            base.OnDisposing();
        }
    }

    // ── Sidebar (spec §2: three sections, Users active, user footer) ──

    private Control BuildSidebar(Control usersPage)
    {
        var sidebar = new Sidebar { ExpandedWidth = 208, ShowCollapseToggle = false };

        var workspace = sidebar.AddSection("Workspace");
        var dashboard = workspace.AddItem(IconKind.LayoutDashboard, "Dashboard");
        var activity = workspace.AddItem(IconKind.Activity, "Activity");

        var directory = sidebar.AddSection("Directory");
        var users = directory.AddItem(IconKind.Users, "Users");
        users.IsActive = true;
        var teams = directory.AddItem(IconKind.Layers, "Teams");
        var rolesPerm = directory.AddItem(IconKind.Shield, "Roles & permissions");

        var system = sidebar.AddSection("System");
        var audit = system.AddItem(IconKind.FileText, "Audit log");
        var settings = system.AddItem(IconKind.Settings, "Settings");

        sidebar.Footer = BuildSidebarFooter();

        _bodyHost = new Panel { Surface = SurfaceLevel.Base };
        _bodyHost.Add(usersPage);
        RegisterPage(users, usersPage);
        RegisterPlaceholder(dashboard, IconKind.LayoutDashboard);
        RegisterPlaceholder(activity, IconKind.Activity);
        RegisterPlaceholder(teams, IconKind.Layers);
        RegisterPlaceholder(rolesPerm, IconKind.Shield);
        RegisterPlaceholder(audit, IconKind.FileText);
        RegisterPlaceholder(settings, IconKind.Settings);

        return sidebar;
    }

    private void RegisterPlaceholder(SidebarItem item, IconKind icon)
    {
        var pane = PlaceholderPane.Build(
            icon,
            "Nothing here yet — this showcase implements Users.",
            "Pick Users in the sidebar to explore the directory."
        );
        pane.Visible = false;
        _bodyHost.Add(pane);
        RegisterPage(item, pane);
    }

    private void RegisterPage(SidebarItem item, Control page)
    {
        _navItems.Add(item);
        _pages[item] = page;
        item.Click += () =>
        {
            foreach (var other in _navItems)
            {
                other.IsActive = ReferenceEquals(other, item);
                if (_pages.TryGetValue(other, out var pane))
                    pane.Visible = ReferenceEquals(other, item);
            }
        };
    }

    private static Control BuildSidebarFooter()
    {
        var name = View.Label("Nadia Osei").FontSize(FontSize.Small).Build();
        name.FontWeight = 600;
        var role = View.Label("Workspace admin").FontSize(FontSize.Caption).Color(ThemeColor.Subtle).Build();
        var avatar = View.Avatar("NO", Avatar.AvatarSize.Sm);
        avatar.IdentityKey = "nadia.osei@northwind.dev";
        avatar.UseIdentityColor = true;

        var identity = View.HStack(avatar, View.VStack(name, role).Gap(StackGap.None).Build())
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();
        identity.Margin = new Margin(12, 10, 12, 10);

        return View.VStack(new Divider(), identity).Gap(StackGap.None).Build();
    }

    // ── Main column (spec §2: app bar, filter row, selection bar, grid card) ──

    private Control BuildMainColumn(DataManagerViewModel vm)
    {
        var appBar = BuildAppBar(vm);
        var filterRow = BuildFilterRow(vm);
        _selectionBar = BuildSelectionBar(vm);
        var gridCard = BuildGridCard(vm);

        // Fixed-height rows stack at the top; the grid card fills the rest (spec §2.4).
        var top = View.VStack(appBar, filterRow, _selectionBar).Gap(StackGap.Md).Build();
        top.Margin = new Margin(0, 0, 0, ThemeManager.Current.SpacingMd);

        var column = View.DockPanel().Dock(top, DockPosition.Top).Fill(gridCard).Build();
        column.Padding = new Padding(
            ThemeManager.Current.SpacingLg,
            ThemeManager.Current.SpacingLg,
            ThemeManager.Current.SpacingLg,
            ThemeManager.Current.SpacingMd
        );
        return column;
    }

    private Control BuildAppBar(DataManagerViewModel vm)
    {
        var heading = View.Label("Users").FontSize(FontSize.Title).Build();
        heading.FontWeight = 600;
        var badge = View.Badge(vm.CountBadgeText, Badge.BadgeVariant.Default, Badge.BadgeSize.Md);
        badge.Bind(vm, x => x.CountBadgeText, t => badge.Text = t);
        var titleRow = View.HStack(heading, badge).Gap(StackGap.Sm).Align(StackAlign.Center).Build();

        var subtitle = View.Label("Manage who can sign in to Northwind and what they can change.")
            .FontSize(FontSize.Small)
            .Muted()
            .Build();
        var titleBlock = View.VStack(titleRow, subtitle).Gap(StackGap.Xs).Build();

        var switcher = View.SegmentedControl()
            .Item("Table", IconKind.Table)
            .Item("Cards", IconKind.LayoutGrid)
            .Filled()
            .Size(FontSize.Sm)
            .SelectedIndex(0)
            .OnSelectionChanged(SwitchView)
            .Build();

        return View.DockPanel().Dock(switcher, DockPosition.Right).Fill(titleBlock).Build();
    }

    private Control BuildFilterRow(DataManagerViewModel vm)
    {
        _searchInput = new TextBox();
        var search = new AdornedInput(_searchInput)
        {
            Placeholder = "Search name or email",
            Height = ThemeManager.Current.ControlHeight,
            Width = 280,
        };
        search.Prefix = View.Icon(IconKind.Search).Size(16).Color(ThemeColor.Muted).Build();
        search.Suffix = KbdChord.Build(plusSeparators: false, "Ctrl", "K");
        search.TextChanged += text => vm.SetSearch(text);

        var status = new ComboBox { Width = 150 };
        status.Items.AddRange(DataManagerSeed.StatusFilterOptions);
        status.SelectedIndex = 0;
        status.SelectionChanged += index => vm.SetStatusFilter(Math.Max(0, index));

        // The framework DateRangePicker owns the trigger + calendar popover; the app supplies the seed
        // range (for the boot label) and the smart same-year label format, and reacts to a committed range.
        _dateRange = new DateRangePicker { Width = 190, LabelFormatter = DataManagerSeed.RangeLabel };
        _dateRange.SetRange(DataManagerSeed.RangeDefaultStart, DataManagerSeed.RangeDefaultEnd);
        _dateRange.RangeChanged += (start, end) =>
        {
            if (start is { } s && end is { } e)
                vm.SetRange(s, e);
        };

        var export = View.Button("Export").Variant(ButtonVariant.Secondary).Size(ButtonSize.Md).OnClick(ExportUsers).Build();
        export.Icon = IconKind.Download;
        var add = View.Button("Add user").Variant(ButtonVariant.Primary).Size(ButtonSize.Md).OnClick(OpenAddDialog).Build();
        add.Icon = IconKind.Plus;

        var left = View.HStack(search, status, _dateRange).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        var right = View.HStack(export, add).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        return View.DockPanel().Dock(right, DockPosition.Right).Fill(left).Build();
    }

    private SelectionBar BuildSelectionBar(DataManagerViewModel vm)
    {
        var bar = new SelectionBar();
        bar.CountText = vm.CheckedCountText;
        bar.Bind(vm, x => x.CheckedCountText, t => bar.CountText = t);
        bar.BindVisibility(vm, x => x.HasChecked);
        bar.AssignRoleClicked += OpenBulkAssignRoleMenu;
        bar.DeactivateClicked += () => vm.BulkDeactivate();
        bar.DeleteClicked += () => ConfirmDelete([.. vm.CheckedUsers]);
        bar.ClearClicked += ClearChecks;
        return bar;
    }

    // ── Status bar (spec §2/shared: 24px, counts + sync) ──

    private Control BuildStatusBar(DataManagerViewModel vm)
    {
        var usersCount = StatusBarPanel.TextCell(vm.UsersCountText);
        usersCount.BindText(vm, x => x.UsersCountText);
        var selected = StatusBarPanel.TextCell(vm.SelectedStatusText);
        selected.BindText(vm, x => x.SelectedStatusText);

        var leading = View.HStack(usersCount, StatusBarPanel.Divider(), selected)
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();

        var synced = View.HStack(
                StatusBarPanel.TextCell("Synced 2 minutes ago"),
                View.Icon(IconKind.RefreshCw).Size(12).Color(ThemeColor.Muted).Build()
            )
            .Gap(StackGap.Xs)
            .Align(StackAlign.Center)
            .Build();

        return StatusBarPanel.Build(leading, synced);
    }

    // ── Export toast (dressing) ──

    private void ExportUsers() => Toast.Show(_window, _vm.ExportSummary(), Darkraise.Win32UI.Controls.SemanticVariant.Success);
}
