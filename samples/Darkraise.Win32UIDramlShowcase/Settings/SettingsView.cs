namespace Darkraise.Win32UIDramlShowcase.Settings;

using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Settings;
using Darkraise.Win32UIShowcase.Settings.Controls;
using Darkraise.Win32UIShowcase.Settings.ViewModels;
using Darkraise.Win32UIShowcase.Shared;
using Grid = Darkraise.Win32UI.Controls.LayoutPrimitives.Grid;

/// <summary>
/// Markup twin of the fluent <c>SettingsView</c>. The scrollable content column (section cards,
/// dirty banner, save/discard) is declared in <c>Settings/SettingsView.draml</c> and bound to the
/// shared <see cref="SettingsViewModel"/>; this shim composes the parts markup can't express — the
/// sidebar, the status bar, the theme tiles, the shortcut rows, the danger-zone dialogs, and the
/// "/" search hotkey — around that body, mirroring how the fluent view does it.
/// </summary>
public sealed class SettingsView : ViewBase<SettingsViewModel>, ITitleBarProvider, IWindowAware
{
    private const int VkOem2 = 0xBF; // '/' on US layouts

    private SettingsViewModel _vm = null!;
    private Window? _window;
    private TextBox _searchInput = null!;
    private AlertDialog? _clearCacheDialog;
    private AlertDialog? _resetDialog;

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

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The app roots its own assembly (TrimmerRootAssembly), preserving members draml reflects on."
    )]
    protected override Control BuildView(SettingsViewModel vm)
    {
        _vm = vm;
        vm.ToastPresenter = (message, variant) => Toast.Show(_window, message, variant);
        vm.FolderPicker = PickFolderAsync;

        var body = DramlView.LoadFile(PagePath("Settings/SettingsView"), vm);
        WireBody(body, vm);

        var sidebar = BuildSidebar();
        var statusBar = BuildStatusBar(vm);

        var host = new TeardownPanel { Surface = SurfaceLevel.Base, TearingDown = () => _ = vm.DeactivateAsync(close: true) };
        host.Add(body.Root);

        return View.DockPanel().Dock(statusBar, DockPosition.Bottom).Dock(sidebar, DockPosition.Left).Fill(host).Build();
    }

    private static string PagePath(string relative) => Path.Combine(AppContext.BaseDirectory, relative + ".draml");

    // ── Imperative wiring the markup can't express ──

    private void WireBody(DramlView body, SettingsViewModel vm)
    {
        WireCombo(
            body.Find<ComboBox>("languageCombo"),
            SettingsModel.LanguageOptions,
            () => vm.Language,
            v => vm.Language = v,
            x => x.Language
        );
        WireCombo(
            body.Find<ComboBox>("quietCombo"),
            SettingsModel.QuietHoursOptions,
            () => vm.QuietHours,
            v => vm.QuietHours = v,
            x => x.QuietHours
        );

        var slider = body.Find<Slider>("scaleSlider");
        slider.Min = 100;
        slider.Max = 200;
        slider.Step = 5;

        WireThemeTiles(body.Find<Grid>("themeTiles"), vm);
        WireAccentRow(body.Find<AccentSwatchRow>("accentRow"), vm);
        BuildShortcuts(body.Find<StackPanel>("shortcutsHost"), vm);

        var dangerCard = body.Find<Card>("dangerCard");
        dangerCard.BorderVariant = SemanticVariant.Destructive;

        body.Find<Button>("clearCacheButton").Click += ConfirmClearCache;
        body.Find<Button>("resetButton").Click += ConfirmResetAll;
    }

    private void WireCombo(
        ComboBox combo,
        IReadOnlyList<string> items,
        Func<string> read,
        Action<string> write,
        System.Linq.Expressions.Expression<Func<SettingsViewModel, string>> property
    )
    {
        combo.Items.AddRange(items);
        combo.SelectedIndex = combo.Items.IndexOf(read());
        combo.SelectionChanged += index =>
        {
            if (index >= 0 && index < combo.Items.Count)
                write(combo.Items[index]);
        };
        combo.Bind(
            _vm,
            property,
            value =>
            {
                int index = combo.Items.IndexOf(value);
                if (index >= 0 && index != combo.SelectedIndex)
                    combo.SelectedIndex = index;
            }
        );
    }

    private void WireThemeTiles(Grid host, SettingsViewModel vm)
    {
        var tiles = new[]
        {
            new ThemeModeTile(ThemeMode.Light, "Light"),
            new ThemeModeTile(ThemeMode.Dark, "Dark"),
            new ThemeModeTile(ThemeMode.System, "System"),
        };
        foreach (var tile in tiles)
        {
            tile.Click += () => vm.ThemeMode = tile.Mode;
            host.Add(tile);
        }
        host.Bind(
            vm,
            x => x.ThemeMode,
            mode =>
            {
                foreach (var tile in tiles)
                    tile.IsSelected = tile.Mode == mode;
            }
        );
    }

    private void WireAccentRow(AccentSwatchRow swatches, SettingsViewModel vm)
    {
        swatches.SelectionRequested += choice => vm.Accent = choice;
        swatches.CustomColorApplied += vm.ApplyCustomAccent;
        swatches.Bind(vm, x => x.Accent, a => swatches.Selected = a);
        swatches.Bind(vm, x => x.CustomAccent, c => swatches.CustomColor = c);
    }

    private static void BuildShortcuts(StackPanel host, SettingsViewModel vm)
    {
        string? currentGroup = null;
        bool first = true;
        foreach (var shortcut in vm.Shortcuts)
        {
            if (shortcut.Group != currentGroup)
            {
                currentGroup = shortcut.Group;
                var groupLabel = View.Label(currentGroup).FontSize(FontSize.Caption).Color(ThemeColor.Subtle).Build();
                groupLabel.FontWeight = 600;
                groupLabel.Margin = new Margin(0, first ? 0 : 12, 0, 4);
                host.Add(groupLabel);
            }
            first = false;

            var name = View.Label(shortcut.Name).FontSize(FontSize.Body).Build();
            var chord = KbdChord.Build(plusSeparators: true, shortcut.Keys);
            var row = View.DockPanel().Dock(chord, DockPosition.Right).Fill(name).Build();
            row.Margin = new Margin(0, 8, 0, 8);
            host.Add(row);
        }
    }

    // ── Sidebar (built in code, as in the fluent view) ──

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
        preferences.AddItem(IconKind.Palette, "Appearance");
        preferences.AddItem(IconKind.Keyboard, "Shortcuts");

        var system = sidebar.AddSection("System");
        var notifications = system.AddItem(IconKind.Bell, "Notifications");
        notifications.Trailing = new Badge { Text = "3", Size = Badge.BadgeSize.Sm };
        system.AddItem(IconKind.Wrench, "Advanced");

        sidebar.Footer = BuildSidebarFooter();
        return sidebar;
    }

    private static Control BuildSidebarFooter()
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

    // ── Status bar (built in code — StatusBarPanel is a static .Core helper, not a control) ──

    private static Control BuildStatusBar(SettingsViewModel vm)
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

    // ── Danger-zone confirmations ──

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
