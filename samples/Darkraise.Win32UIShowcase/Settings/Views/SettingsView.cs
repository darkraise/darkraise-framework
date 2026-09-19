namespace Darkraise.Win32UIShowcase.Settings.Views;

using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Settings.Controls;
using Darkraise.Win32UIShowcase.Settings.ViewModels;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// The Halcyon settings window body (spec §2): sidebar with search + grouped nav + signed-in
/// footer, a centered 640px scroll column of section cards, an unsaved-changes banner, and a
/// canonical status bar. Supplies the custom title bar via <see cref="ITitleBarProvider"/> and
/// wires the "/" search hotkey once the window exists (<see cref="IWindowAware"/>).
/// </summary>
public sealed class SettingsView : ViewBase<SettingsViewModel>, ITitleBarProvider, IWindowAware
{
    private const int VkOem2 = 0xBF; // '/' on US layouts

    private SettingsViewModel _vm = null!;
    private Window? _window;
    private TextBox _searchInput = null!;
    private ScrollViewer _scroll = null!;
    private Control _scrollContent = null!;
    private readonly List<SidebarItem> _navItems = [];
    private AlertDialog? _clearCacheDialog;
    private AlertDialog? _resetDialog;
    private System.Threading.Timer? _scrollAnimation;

    public WindowTitleBar CreateTitleBar() =>
        new()
        {
            Icon = new AppMark { Letter = "H", TileSize = 18 },
            Title = "Halcyon — Settings",
        };

    public void OnWindowReady(Window window)
    {
        _window = window;
        FocusHotkey.Attach(window, new KeyChord(VkOem2, false, false, false), _searchInput);
    }

    protected override Control BuildView(SettingsViewModel vm)
    {
        _vm = vm;
        vm.ToastPresenter = (message, variant) => Toast.Show(_window, message, variant);
        vm.FolderPicker = PickFolderAsync;

        BuildContentColumn(vm);
        var sidebar = BuildSidebar();
        var statusBar = BuildStatusBar(vm);

        var contentHost = new TeardownPanel { Surface = SurfaceLevel.Base, TearingDown = TeardownView };
        contentHost.Add(_scroll);

        return View.DockPanel().Dock(statusBar, DockPosition.Bottom).Dock(sidebar, DockPosition.Left).Fill(contentHost).Build();
    }

    // Window close offers no view-level callback in this hosting idiom (OnCleanup is only
    // invoked by NavigationHost) — the one deterministic signal is the content tree's
    // disposal, which Window.DisposeContentTree runs on WM_DESTROY.
    private void TeardownView()
    {
        CancelScrollAnimation();
        // Completes synchronously — the screen's OnDeactivatedAsync only detaches its theme hook.
        _ = _vm.DeactivateAsync(close: true);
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

    // ── Sidebar ──

    private Control BuildSidebar()
    {
        _searchInput = new TextBox();
        var search = new AdornedInput(_searchInput) { Placeholder = "Search settings", Height = 32 };
        search.Prefix = View.Icon(IconKind.Search).Size(16).Color(ThemeColor.Muted).Build();
        search.Suffix = View.Kbd("/", Kbd.KbdSize.Sm);

        var sidebar = new Sidebar
        {
            ExpandedWidth = 232,
            ShowCollapseToggle = false,
            Header = search,
        };

        var preferences = sidebar.AddSection("Preferences");
        var general = preferences.AddItem(IconKind.SlidersHorizontal, "General");
        general.IsActive = true;
        var appearance = preferences.AddItem(IconKind.Palette, "Appearance");
        var shortcuts = preferences.AddItem(IconKind.Keyboard, "Shortcuts");

        var system = sidebar.AddSection("System");
        var notifications = system.AddItem(IconKind.Bell, "Notifications");
        notifications.Trailing = new Badge { Text = "3", Size = Badge.BadgeSize.Sm };
        var advanced = system.AddItem(IconKind.Wrench, "Advanced");

        sidebar.Footer = BuildSidebarFooter();

        // General owns the page head — its nav target is the very top, not the card offset.
        WireNav(general, () => 0);
        WireNav(appearance, () => OffsetInScrollContent(_appearanceCard));
        WireNav(shortcuts, () => OffsetInScrollContent(_shortcutsCard));
        WireNav(notifications, () => OffsetInScrollContent(_notificationsCard));
        WireNav(advanced, () => OffsetInScrollContent(_dangerCard));
        return sidebar;
    }

    private Control BuildSidebarFooter()
    {
        var name = View.Label("Quang Nguyen").FontSize(FontSize.Small).Build();
        name.FontWeight = 600;
        var workspace = View.Label("Personal workspace").FontSize(FontSize.Caption).Color(ThemeColor.Subtle).Build();
        var identity = View.HStack(
                View.Avatar("QN", Avatar.AvatarSize.Sm),
                View.VStack(name, workspace).Gap(StackGap.None).Build()
            )
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();

        var row = View.HStack(identity, View.Badge("Pro"))
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Justify(StackJustify.Between)
            .Build();
        row.Margin = new Margin(12, 10, 12, 10);

        return View.VStack(new Divider(), row).Gap(StackGap.None).Build();
    }

    private void WireNav(SidebarItem item, Func<int> scrollTarget)
    {
        _navItems.Add(item);
        item.Click += () =>
        {
            foreach (var other in _navItems)
                other.IsActive = ReferenceEquals(other, item);
            SmoothScrollTo(scrollTarget());
        };
    }

    // ── Content column ──

    private Control _appearanceCard = null!;
    private Control _notificationsCard = null!;
    private Control _shortcutsCard = null!;
    private Control _dangerCard = null!;

    private void BuildContentColumn(SettingsViewModel vm)
    {
        var banner = BuildBanner(vm);

        var heading = View.Label("Settings").FontSize(FontSize.Heading).Build();
        var description = View.Label("Manage how Halcyon looks, behaves, and notifies you. Changes apply to this workspace.")
            .FontSize(FontSize.Body)
            .Muted()
            .Wrap()
            .Build();
        var head = View.VStack(heading, description).Gap(StackGap.Xs).Build();

        var generalCard = BuildGeneralCard(vm);
        _appearanceCard = BuildAppearanceCard(vm);
        _notificationsCard = BuildNotificationsCard(vm);
        _shortcutsCard = BuildShortcutsCard(vm);
        _dangerCard = BuildDangerCard(vm);

        var column = View.VStack(banner, head, generalCard, _appearanceCard, _notificationsCard, _shortcutsCard, _dangerCard)
            .Gap(StackGap.Lg)
            .Build();
        column.MaxWidth = 640;
        column.Padding = new Padding(24, 24, 24, 40);

        _scrollContent = View.Center(column).Build();
        _scroll = View.ScrollViewer(_scrollContent).Build();
    }

    private Control BuildBanner(SettingsViewModel vm)
    {
        var discard = View.Button("Discard").Variant(ButtonVariant.Ghost).Size(ButtonSize.Sm).Command(vm.DiscardCommand).Build();
        var save = View.Button("Save changes").Variant(ButtonVariant.Primary).Size(ButtonSize.Sm).Command(vm.SaveCommand).Build();
        var actions = View.HStack(discard, save).Gap(StackGap.Sm).Align(StackAlign.Center).Build();

        var banner = new Banner
        {
            Variant = SemanticVariant.Warning,
            Icon = IconKind.Info,
            Rounded = Banner.BannerRounded.None,
            Action = actions,
        };
        banner.Bind(vm, x => x.BannerText, text => banner.Text = text);
        banner.BindVisibility(vm, x => x.IsDirty);
        return banner;
    }

    private static Control Card(Control head, params Control[] rows)
    {
        var card = new Card();
        card.Add(head);
        var stack = View.VStack(Interleave(rows)).Gap(StackGap.None).Build();
        card.Add(stack);
        return card;
    }

    private static Control[] Interleave(Control[] rows)
    {
        var children = new List<Control>();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0)
                children.Add(new Divider());
            children.Add(rows[i]);
        }
        return [.. children];
    }

    private Control BuildGeneralCard(SettingsViewModel vm)
    {
        var launch = View.ToggleSwitch().Bind(vm, x => x.LaunchAtStartup).Build();
        var reopen = View.ToggleSwitch().Bind(vm, x => x.ReopenLastWorkspace).Build();

        var language = BuildComboRow(vm, SettingsModel.LanguageOptions, x => x.Language, v => vm.Language = v, () => vm.Language);

        var pathInput = new TextBox { IsReadOnly = true };
        var path = new AdornedInput(pathInput) { Width = 196 };
        path.Prefix = View.Icon(IconKind.FolderOpen).Size(16).Color(ThemeColor.Muted).Build();
        path.Bind(vm, x => x.DefaultProjectFolder, v => path.Text = v);
        var choose = View.Button("Choose folder…")
            .Variant(ButtonVariant.Secondary)
            .Size(ButtonSize.Sm)
            .Command(vm.ChooseFolderCommand)
            .Build();

        return Card(
            new CardHead { Icon = IconKind.SlidersHorizontal, Title = "General" },
            new SettingRow
            {
                Title = "Launch at startup",
                Description = "Start Halcyon automatically when you sign in to Windows.",
                Content = launch,
            },
            new SettingRow
            {
                Title = "Reopen last workspace",
                Description = "Restore the windows and tabs from your previous session.",
                Content = reopen,
            },
            new SettingRow
            {
                Title = "Language",
                Description = "The display language for menus, dialogs, and notifications.",
                Content = language,
            },
            new SettingRow
            {
                Title = "Default project folder",
                Description = "New projects are created inside this folder.",
                Content = View.HStack(path, choose).Gap(StackGap.Sm).Align(StackAlign.Center).Build(),
            }
        );
    }

    private Control BuildAppearanceCard(SettingsViewModel vm)
    {
        var tiles = new[]
        {
            new ThemeModeTile(ThemeMode.Light, "Light"),
            new ThemeModeTile(ThemeMode.Dark, "Dark"),
            new ThemeModeTile(ThemeMode.System, "System"),
        };
        foreach (var tile in tiles)
            tile.Click += () => vm.ThemeMode = tile.Mode;
        var tileGrid = View.UniformGrid(tiles).Columns(3).Spacing(8, 8).Build();
        tileGrid.Bind(
            vm,
            x => x.ThemeMode,
            mode =>
            {
                foreach (var tile in tiles)
                    tile.IsSelected = tile.Mode == mode;
            }
        );

        var swatches = new AccentSwatchRow();
        swatches.SelectionRequested += choice => vm.Accent = choice;
        swatches.CustomColorApplied += vm.ApplyCustomAccent;
        swatches.Bind(vm, x => x.Accent, a => swatches.Selected = a);
        swatches.Bind(vm, x => x.CustomAccent, c => swatches.CustomColor = c);

        var slider = View.Slider().Range(100, 200).Step(5).Bind(vm, x => x.InterfaceScale).Build();
        slider.Width = 168;
        var scaleValue = View.Label().FontSize(FontSize.Small).Mono().Muted().Build();
        scaleValue.BindText(vm, x => x.InterfaceScaleText);

        return Card(
            new CardHead { Icon = IconKind.Palette, Title = "Appearance" },
            new SettingRow
            {
                Title = "Theme",
                Description = "Choose how Halcyon resolves its appearance — or follow the system.",
                Stacked = true,
                Content = tileGrid,
            },
            new SettingRow
            {
                Title = "Accent color",
                Description = "Used for selection, focus, and primary actions.",
                Content = swatches,
            },
            new SettingRow
            {
                Title = "Interface scale",
                Description = "Scale the interface between 100% and 200%.",
                Content = View.HStack(slider, scaleValue).Gap(StackGap.Sm).Align(StackAlign.Center).Build(),
            }
        );
    }

    private Control BuildNotificationsCard(SettingsViewModel vm)
    {
        var desktop = View.ToggleSwitch().Bind(vm, x => x.DesktopNotifications).Build();

        var checks = View.WrapPanel(
                View.CheckBox("Mentions").Bind(vm, x => x.NotifyMentions).Build(),
                View.CheckBox("Job failures").Bind(vm, x => x.NotifyJobFailures).Build(),
                View.CheckBox("Comments").Bind(vm, x => x.NotifyComments).Build(),
                View.CheckBox("Weekly digest").Bind(vm, x => x.NotifyWeeklyDigest).Build()
            )
            .Spacing(16, 12)
            .Build();

        var quietHours = BuildComboRow(
            vm,
            SettingsModel.QuietHoursOptions,
            x => x.QuietHours,
            v => vm.QuietHours = v,
            () => vm.QuietHours
        );

        var help = View.Icon(IconKind.CircleHelp).Size(14).Color(ThemeColor.Muted).Build();
        var tooltip = View.Tooltip(help, "", PopoverPlacement.Right);
        // Popover.Text renders a single line; a width-capped wrapping label gives the spec's
        // 208px wrap width.
        var tooltipText = View.Label("Desktop notifications are silenced during these hours. Mentions still appear in the inbox.")
            .FontSize(FontSize.Small)
            .Wrap()
            .Build();
        tooltipText.MaxWidth = 208;
        tooltip.Content = tooltipText;

        var quietLabel = View.Label("Quiet hours").FontSize(FontSize.Body).Build();
        quietLabel.FontWeight = 600;
        var quietTitleRow = View.HStack(quietLabel, help).Gap(StackGap.Xs).Align(StackAlign.Center).Build();
        var quietDesc = View.Label("Silence notifications on a schedule.").FontSize(FontSize.Small).Muted().Wrap().Build();
        var quietInfo = View.VStack(quietTitleRow, quietDesc).Gap(StackGap.None).Build();

        return Card(
            new CardHead { Icon = IconKind.Bell, Title = "Notifications" },
            new SettingRow
            {
                Title = "Desktop notifications",
                Description = "Show notification banners in the corner of the screen.",
                Content = desktop,
            },
            new SettingRow
            {
                Title = "Notify me about",
                Description = "Pick the events that raise a desktop notification.",
                Stacked = true,
                Content = checks,
            },
            new SettingRow { Info = quietInfo, Content = quietHours }
        );
    }

    private Control BuildShortcutsCard(SettingsViewModel vm)
    {
        var restore = View.Button("Restore defaults")
            .Variant(ButtonVariant.Ghost)
            .Size(ButtonSize.Sm)
            .Command(vm.RestoreShortcutDefaultsCommand)
            .Build();
        restore.Icon = IconKind.RotateCcw;

        var rows = new List<Control>();
        string? currentGroup = null;
        foreach (var shortcut in vm.Shortcuts)
        {
            if (shortcut.Group != currentGroup)
            {
                currentGroup = shortcut.Group;
                var groupLabel = View.Label(currentGroup).FontSize(FontSize.Caption).Color(ThemeColor.Subtle).Build();
                groupLabel.FontWeight = 600;
                groupLabel.Margin = new Margin(0, rows.Count == 0 ? 0 : 12, 0, 4);
                rows.Add(groupLabel);
            }

            var name = View.Label(shortcut.Name).FontSize(FontSize.Body).Build();
            var chord = KbdChord.Build(plusSeparators: true, shortcut.Keys);
            var row = View.DockPanel().Dock(chord, DockPosition.Right).Fill(name).Build();
            row.Margin = new Margin(0, 8, 0, 8);
            rows.Add(row);
        }

        var card = new Card();
        card.Add(
            new CardHead
            {
                Icon = IconKind.Keyboard,
                Title = "Keyboard shortcuts",
                Trailing = restore,
            }
        );
        card.Add(View.VStack([.. rows]).Gap(StackGap.None).Build());
        return card;
    }

    private Control BuildDangerCard(SettingsViewModel vm)
    {
        var title = View.Label("Danger zone").FontSize(FontSize.Emphasis).Color(ThemeColor.Destructive).Build();
        title.FontWeight = 600;
        var head = View.HStack(View.Icon(IconKind.TriangleAlert).Size(15).Color(ThemeColor.Destructive).Build(), title)
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();

        var clear = View.Button("Clear cache").Variant(ButtonVariant.Secondary).Size(ButtonSize.Sm).Build();
        clear.Icon = IconKind.Trash2;
        clear.Click += ConfirmClearCache;

        var reset = View.Button("Reset all settings").Variant(ButtonVariant.Destructive).Size(ButtonSize.Sm).Build();
        reset.Click += ConfirmResetAll;

        var card = (Card)Card(
            head,
            new SettingRow
            {
                Title = "Clear cache",
                Description = $"Remove cached previews and build artifacts — currently {SettingsModel.CacheSizeText}.",
                Content = clear,
            },
            new SettingRow
            {
                Title = "Reset all settings",
                Description = "Restore every setting to its default, including theme and accent.",
                Content = reset,
            }
        );
        card.BorderVariant = SemanticVariant.Destructive;
        return card;
    }

    private ComboBox BuildComboRow(
        SettingsViewModel vm,
        IReadOnlyList<string> items,
        System.Linq.Expressions.Expression<Func<SettingsViewModel, string>> property,
        Action<string> write,
        Func<string> read
    )
    {
        var combo = new ComboBox { Width = 236 };
        combo.Items.AddRange(items);
        combo.SelectedIndex = combo.Items.IndexOf(read());
        combo.SelectionChanged += index =>
        {
            if (index >= 0 && index < combo.Items.Count)
                write(combo.Items[index]);
        };
        combo.Bind(
            vm,
            property,
            value =>
            {
                int index = combo.Items.IndexOf(value);
                if (index >= 0 && index != combo.SelectedIndex)
                    combo.SelectedIndex = index;
            }
        );
        return combo;
    }

    // ── Status bar ──

    private Control BuildStatusBar(SettingsViewModel vm)
    {
        var lastSaved = StatusBarPanel.MonoCell(vm.LastSavedText);
        lastSaved.BindText(vm, x => x.LastSavedText);
        var savedCell = View.HStack(View.Icon(IconKind.Check).Size(12).Color(ThemeColor.Success).Build(), lastSaved)
            .Gap(StackGap.Xs)
            .Align(StackAlign.Center)
            .Build();

        var leading = View.HStack(
                StatusBarPanel.TextCell(SettingsModel.VersionText),
                StatusBarPanel.Divider(),
                StatusBarPanel.TextCell(SettingsModel.IdentityText)
            )
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();

        return StatusBarPanel.Build(leading, savedCell);
    }

    // ── Interactions ──

    private void ConfirmClearCache()
    {
        if (_window is not { } window)
            return;
        if (_clearCacheDialog is null)
        {
            _clearCacheDialog = new AlertDialog
            {
                Variant = SemanticVariant.Warning,
                Title = "Clear cache",
                Message =
                    $"This removes {SettingsModel.CacheSizeText} of cached previews and build artifacts. "
                    + "Halcyon rebuilds them on demand, so the next open of each project is slower.",
                ConfirmText = "Clear cache",
            };
            _clearCacheDialog.Confirmed += () => _vm.ClearCacheCommand.Execute(null);
            window.Add(_clearCacheDialog);
        }
        _clearCacheDialog.IsOpen = true;
    }

    private void ConfirmResetAll()
    {
        if (_window is not { } window)
            return;
        if (_resetDialog is null)
        {
            _resetDialog = new AlertDialog
            {
                Variant = SemanticVariant.Destructive,
                Title = "Reset all settings",
                Message =
                    "This restores every Halcyon setting to its default — including theme, accent, "
                    + "notifications, and shortcuts. Your projects are not touched. This cannot be undone.",
                ConfirmText = "Reset all settings",
            };
            _resetDialog.Confirmed += () => _vm.ResetAllCommand.Execute(null);
            window.Add(_resetDialog);
        }
        _resetDialog.IsOpen = true;
    }

    private async Task<string?> PickFolderAsync(string initialDir)
    {
        if (_window is not { } window)
            return null;
        string? initial = Directory.Exists(initialDir) ? initialDir : null;
        return await FileDialogs.OpenFolderAsync(window, initial);
    }

    // ── Scrolling ──

    private int OffsetInScrollContent(Control card)
    {
        int y = 0;
        for (Control? current = card; current is not null && !ReferenceEquals(current, _scrollContent); current = current.Parent)
            y += current.Y;
        return Math.Max(0, y - 12);
    }

    /// <summary>
    /// Eased programmatic scroll — <see cref="ScrollViewer.ScrollTo"/> snaps, so nav clicks
    /// drive it per-frame from a one-shot timer (the wheel path's SmoothScroller is internal).
    /// </summary>
    private void SmoothScrollTo(int target)
    {
        CancelScrollAnimation();
        int start = _scroll.ScrollY;
        int delta = target - start;
        if (delta == 0)
            return;

        const int durationMs = 240;
        long startedAt = Environment.TickCount64;
        System.Threading.Timer? timer = null;
        timer = new System.Threading.Timer(
            _ =>
                MessageLoop.BeginInvoke(() =>
                {
                    if (_window is null || _window.Handle == IntPtr.Zero)
                    {
                        timer!.Dispose();
                        return;
                    }
                    float t = Math.Min(1f, (Environment.TickCount64 - startedAt) / (float)durationMs);
                    float eased = 1f - (1f - t) * (1f - t) * (1f - t);
                    _scroll.ScrollTo(start + (int)(delta * eased));
                    if (t >= 1f)
                        timer!.Dispose();
                }),
            null,
            0,
            16
        );
        _scrollAnimation = timer;
    }

    private void CancelScrollAnimation()
    {
        _scrollAnimation?.Dispose();
        _scrollAnimation = null;
    }

    internal bool HasScrollAnimationForTests => _scrollAnimation is not null;

    internal void StartScrollAnimationForTests(int target) => SmoothScrollTo(target);
}
