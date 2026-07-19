namespace Darkraise.Win32UIDramlShowcase.DataManager;

using System.Diagnostics.CodeAnalysis;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.DataManager;
using Darkraise.Win32UIShowcase.DataManager.Controls;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// Markup twin of the fluent Northwind admin screen. The app bar, filter row, selection bar,
/// runtime DataGrid (<c>ItemsSource</c> + <c>&lt;Column&gt;</c> repeaters), and pagination footer are
/// declared in <c>DataManager/DataManagerView.draml</c> and bound to the shared
/// <see cref="DataManagerViewModel"/>; this shim builds the sidebar/status bar/title bar and wires
/// the interactions markup can't express — search, status/date filters, bulk actions, dialogs, and
/// pagination.
/// </summary>
public sealed class DataManagerView : ViewBase<DataManagerViewModel>, ITitleBarProvider, IWindowAware
{
    private const int VkK = 0x4B;

    private DataManagerViewModel _vm = null!;
    private Window? _window;
    private DataGrid _grid = null!;
    private TextBox _searchInput = null!;

    public WindowTitleBar CreateTitleBar() =>
        new()
        {
            Icon = new AppMark { Letter = "N", TileSize = 18 },
            Title = "Northwind admin",
        };

    public void OnWindowReady(Window window)
    {
        _window = window;
        FocusHotkey.Attach(window, new KeyChord(VkK, Ctrl: true, Shift: false, Alt: false), _searchInput);
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The app roots its own assembly (TrimmerRootAssembly), preserving members draml reflects on."
    )]
    protected override Control BuildView(DataManagerViewModel vm)
    {
        _vm = vm;

        var body = DramlView.LoadFile(PagePath("DataManager/DataManagerView"), vm);
        WireBody(body, vm);

        var host = new TeardownPanel { Surface = SurfaceLevel.Base, TearingDown = () => _ = vm.DeactivateAsync(close: true) };
        host.Add(body.Root);

        var sidebar = BuildSidebar();
        var statusBar = BuildStatusBar(vm);
        return View.DockPanel().Dock(statusBar, DockPosition.Bottom).Dock(sidebar, DockPosition.Left).Fill(host).Build();
    }

    private static string PagePath(string relative) => Path.Combine(AppContext.BaseDirectory, relative + ".draml");

    // ── Imperative wiring ──

    private void WireBody(DramlView body, DataManagerViewModel vm)
    {
        _searchInput = body.Find<TextBox>("searchInput");
        _searchInput.TextChanged += vm.SetSearch;

        var statusFilter = body.Find<ComboBox>("statusFilter");
        statusFilter.SelectedIndex = 0;
        statusFilter.SelectionChanged += index => vm.SetStatusFilter(Math.Max(0, index));

        var dateRange = body.Find<DateRangePicker>("dateRange");
        dateRange.LabelFormatter = DataManagerSeed.RangeLabel;
        dateRange.SetRange(DataManagerSeed.RangeDefaultStart, DataManagerSeed.RangeDefaultEnd);
        dateRange.RangeChanged += (start, end) =>
        {
            if (start is { } s && end is { } e)
                vm.SetRange(s, e);
        };

        body.Find<Button>("exportButton").Click += ExportUsers;
        body.Find<Button>("addButton").Click += OpenAddDialog;

        WireSelectionBar(body.Find<SelectionBar>("selBar"), vm);

        _grid = body.Find<DataGrid>("usersGrid");
        _grid.ShowSelectionColumn = true;
        _grid.ShowSelectAllHeader = true;
        _grid.CheckedChanged += items => vm.SetChecked([.. items.OfType<User>()]);

        var pageSize = body.Find<ComboBox>("pageSizeCombo");
        pageSize.SelectedIndex = 0;
        pageSize.SelectionChanged += index =>
        {
            if (index >= 0 && index < DataManagerSeed.PageSizes.Count)
                vm.SetPageSize(DataManagerSeed.PageSizes[index]);
        };

        var pager = body.Find<Pagination>("pager");
        pager.TotalPages = vm.PageCount;
        pager.CurrentPage = vm.CurrentPage;
        pager.Bind(vm, x => x.PageCount, pages => pager.TotalPages = pages);
        pager.Bind(vm, x => x.CurrentPage, page => pager.CurrentPage = page);
        pager.PageChanged += vm.SetPage;
    }

    private void WireSelectionBar(SelectionBar bar, DataManagerViewModel vm)
    {
        bar.CountText = vm.CheckedCountText;
        bar.Bind(vm, x => x.CheckedCountText, t => bar.CountText = t);
        bar.AssignRoleClicked += OpenBulkAssignRoleMenu;
        bar.DeactivateClicked += vm.BulkDeactivate;
        bar.DeleteClicked += () => ConfirmDelete([.. vm.CheckedUsers]);
        bar.ClearClicked += ClearChecks;
    }

    private void ClearChecks()
    {
        _grid.ItemsSource = _vm.PagedUsers.ToList();
        _vm.SetChecked([]);
    }

    // ── Sidebar / status bar (built in code) ──

    private static Control BuildSidebar()
    {
        var sidebar = new Sidebar { ExpandedWidth = 208, ShowCollapseToggle = false };

        var workspace = sidebar.AddSection("Workspace");
        workspace.AddItem(IconKind.LayoutDashboard, "Dashboard");
        workspace.AddItem(IconKind.Activity, "Activity");

        var directory = sidebar.AddSection("Directory");
        var users = directory.AddItem(IconKind.Users, "Users");
        users.IsActive = true;
        directory.AddItem(IconKind.Layers, "Teams");
        directory.AddItem(IconKind.Shield, "Roles & permissions");

        var system = sidebar.AddSection("System");
        system.AddItem(IconKind.FileText, "Audit log");
        system.AddItem(IconKind.Settings, "Settings");

        sidebar.Footer = BuildSidebarFooter();
        return sidebar;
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

    private static Control BuildStatusBar(DataManagerViewModel vm)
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

    // ── Interactions ──

    private void ExportUsers() => Toast.Show(_window, _vm.ExportSummary(), SemanticVariant.Success);

    private void OpenBulkAssignRoleMenu()
    {
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;
        var menu = new ContextMenu();
        foreach (var role in DataManagerSeed.Roles)
            menu.Items.Add(
                new MenuItem
                {
                    Text = DataManagerSeed.RoleLabel(role),
                    Command = new RelayCommand(() => _vm.BulkAssignRole(role)),
                }
            );
        menu.Show(window.Handle);
    }

    private void ConfirmDelete(IReadOnlyList<User> users)
    {
        if (users.Count == 0)
            return;
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;

        string noun = users.Count == 1 ? "user" : $"{users.Count} users";
        var dialog = new AlertDialog
        {
            Variant = SemanticVariant.Destructive,
            BadgeIcon = IconKind.TriangleAlert,
            Title = $"Delete {noun}",
            Message =
                $"This permanently removes {DataManagerViewModel.DescribeUsers(users)} from the directory. This cannot be undone.",
            ConfirmText = $"Delete {noun}",
        };
        dialog.Confirmed += () => _vm.DeleteUsers(users);
        dialog.Closed += () => window.Remove(dialog);
        window.Add(dialog);
        dialog.IsOpen = true;
    }

    private void OpenAddDialog()
    {
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;

        var nameBox = new TextBox();
        var emailBox = new TextBox();
        var roleCombo = new ComboBox();
        roleCombo.Items.AddRange(DataManagerSeed.Roles.Select(DataManagerSeed.RoleLabel));
        roleCombo.SelectedIndex = (int)UserRole.Editor;
        var toggle = View.ToggleSwitch().IsOn(true).Build();

        var form = View.VStack(
                View.Field("Full name", nameBox),
                View.Field("Email", emailBox, "first.last@northwind.dev"),
                View.Field("Role", roleCombo, "Editors can create and edit records but can't manage users."),
                BuildSwitchRow(toggle)
            )
            .Gap(StackGap.Md)
            .Build();

        var dialog = new ModalDialog
        {
            Title = "Add user",
            CardWidth = 400,
            Dismissible = true,
            Content = form,
        };
        var cancel = View.Button("Cancel").Variant(ButtonVariant.Ghost).OnClick(() => dialog.IsOpen = false).Build();
        var save = View.Button("Save")
            .Variant(ButtonVariant.Primary)
            .OnClick(() =>
            {
                var picked = DataManagerSeed.Roles[Math.Clamp(roleCombo.SelectedIndex, 0, DataManagerSeed.Roles.Count - 1)];
                _vm.AddUser(
                    nameBox.Text.Trim(),
                    emailBox.Text.Trim(),
                    picked,
                    toggle.IsOn ? UserStatus.Active : UserStatus.Invited
                );
                dialog.IsOpen = false;
            })
            .Build();
        dialog.Footer = View.HStack(cancel, save).Gap(StackGap.Sm).Justify(StackJustify.End).Build();
        dialog.Closed += () => window.Remove(dialog);
        window.Add(dialog);
        dialog.IsOpen = true;
    }

    private static Control BuildSwitchRow(ToggleSwitch toggle)
    {
        var heading = View.Label("Account active").FontSize(FontSize.Body).Build();
        heading.FontWeight = 600;
        var subtitle = View.Label("Deactivated users keep their data but can't sign in.")
            .FontSize(FontSize.Small)
            .Muted()
            .Wrap()
            .Build();
        var text = View.VStack(heading, subtitle).Gap(StackGap.None).Build();

        var card = new Card();
        card.Add(View.DockPanel().Dock(toggle, DockPosition.Right).Fill(text).Build());
        return card;
    }

    private sealed class TeardownPanel : Panel
    {
        public Action? TearingDown { get; init; }

        protected override void OnDisposing()
        {
            TearingDown?.Invoke();
            base.OnDisposing();
        }
    }
}
