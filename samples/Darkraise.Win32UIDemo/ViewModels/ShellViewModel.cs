using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo;
// The inherited AppShellViewModel.StatusBar slot shadows the control's type name inside this class.
using StatusBarControl = Darkraise.Win32UI.Controls.StatusBar;

namespace Darkraise.Win32UIDemo.ViewModels;

[RootViewModel]
public class ShellViewModel : AppShellViewModel
{
    private readonly Label _pageCell = StatusBarControl.TextCell("—");
    private readonly Label _sizeCell = StatusBarControl.MonoCell("—");
    private readonly Label _positionCell = StatusBarControl.MonoCell("—");
    private readonly Label _stateCell = StatusBarControl.TextCell(WindowState.Normal.ToString());
    private readonly Label _fontCell = StatusBarControl.TextCell(ThemeManager.Current.FontFamily);
    private readonly Action _onTokensChanged;

    public ShellViewModel()
    {
        var ordered = ComponentDemos
            .All.OrderByDescending(e => e.Name == "Theme")
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ordered)
        {
            var captured = entry;
            AddControlPage(captured.Name, captured.Name, captured.Icon, captured.Build, captured.Category);
        }

        RightPanel = DockPaneShowcases.BuildInspectorPane();
        BottomPanel = DockPaneShowcases.BuildOutputPane();
        TitleBarTrailing = BuildThemeSwap();
        StatusBar = BuildStatusBar();

        _onTokensChanged = () => _fontCell.Text = ThemeManager.Current.FontFamily;
        ThemeManager.TokensChanged += _onTokensChanged;
        PropertyChanged += OnShellPropertyChanged;
    }

    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        // The bootstrapper creates the window before it activates this ViewModel, so MainWindow is
        // already the shell's own window. Position and state have no other public source.
        if (Window.MainWindow is { } window)
        {
            window.Moved += (x, y) => _positionCell.Text = $"{x}, {y}";
            window.Resized += (w, h) => _sizeCell.Text = $"{w} × {h}";
            window.StateChanged += state => _stateCell.Text = state.ToString();
            _stateCell.Text = window.State.ToString();
        }
        return Task.CompletedTask;
    }

    protected override Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
            ThemeManager.TokensChanged -= _onTokensChanged;
        return base.OnDeactivatedAsync(close, cancellationToken);
    }

    private StatusBarControl BuildStatusBar()
    {
        var bar = new StatusBarControl();
        bar.AddCell(StatusBarControl.TextCell($"{CountPublicControls()} controls"));
        bar.AddCell(StatusBarControl.TextCell($"{ComponentDemos.All.Count} demos"));
        bar.AddCell(_pageCell);
        bar.AddCell(_sizeCell);
        bar.AddCell(_positionCell);
        bar.AddCell(_stateCell);
        bar.AddCell(_fontCell);
        return bar;
    }

    // The shell has no back-reference to its AppShell, so the current page comes from the conductor's
    // own ActiveItem — the same source AppShellView composes the window caption from.
    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActiveItem))
            _pageCell.Text = ActiveItem?.DisplayName ?? "—";
    }

    // Counted in the DEMO, never in the library (Darkraise.Win32UI is IsAotCompatible). The result is
    // trim-dependent: this app publishes with PublishAot and roots only its own assembly, so an AOT
    // build reports however many control types survived trimming, not the full shipped set.
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "Diagnostic display only — an under-count after trimming misreports a number, it breaks nothing."
    )]
    private static int CountPublicControls() =>
        typeof(Control).Assembly.GetExportedTypes().Count(t => t.IsClass && !t.IsAbstract && typeof(Control).IsAssignableFrom(t));

    // A sun/moon Swap hosted in the title bar (beside the built-in switcher) — toggles the app theme.
    private static Swap BuildThemeSwap()
    {
        var swap = new Swap
        {
            Animation = SwapAnimation.Rotate,
            Width = 32,
            Height = 32,
            OffContent = new Icon
            {
                Kind = IconKind.Sun,
                IconSize = 18,
                Color = ThemeColor.Default,
            },
            OnContent = new Icon
            {
                Kind = IconKind.Moon,
                IconSize = 18,
                Color = ThemeColor.Default,
            },
            IsOn = ThemeManager.Theme == AppTheme.Dark,
            Variant = SwapVariant.Outlined,
        };
        swap.IsOnChanged += on =>
        {
            var want = on ? AppTheme.Dark : AppTheme.Light;
            if (ThemeManager.Theme != want)
                ThemeManager.SetTheme(want);
        };
        // Keep the icon in sync when the theme is changed elsewhere (e.g. the built-in switcher).
        ThemeManager.TokensChanged += () => swap.IsOn = ThemeManager.Theme == AppTheme.Dark;
        return swap;
    }
}
