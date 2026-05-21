namespace Darkraise.Win32UIDemo;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Sticky footer at the bottom of the demo sidebar exposing the most-used
/// theme axes (mode + accent) so reviewers can flip themes while viewing
/// any component page without navigating to the full ThemeSwitcher.
/// </summary>
public class ShellThemeBar : Panel
{
    public ShellThemeBar()
    {
        Surface = SurfaceLevel.Sidebar;
        Padding = new Padding(8);
        Layout = new StackLayout(Orientation.Vertical, 6);
        Height = 96;

        // Row 1 — compact mode toggle (Light / Dark)
        var modeRow = new Panel
        {
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Horizontal, 4) { Align = StackAlign.Stretch },
        };
        _lightBtn = new Button { Text = "Light", Variant = ButtonVariant.Outline, Width = 90 };
        _darkBtn = new Button { Text = "Dark", Variant = ButtonVariant.Outline, Width = 90 };
        _lightBtn.Click += () => SetMode(AppTheme.Light);
        _darkBtn.Click += () => SetMode(AppTheme.Dark);
        modeRow.Add(_lightBtn);
        modeRow.Add(_darkBtn);
        Add(modeRow);

        // Row 2 — accent dropdown
        var accentRow = new Panel
        {
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Horizontal, 6) { Align = StackAlign.Center },
        };
        accentRow.Add(new Label { Text = "Accent", FontSizeKind = FontSize.Sm, Width = 50, TextColor = ThemeColor.Muted });
        _accentBox = new ComboBox { Width = 132 };
        foreach (var name in System.Enum.GetNames<AccentPreset>())
            _accentBox.Items.Add(name);
        _accentBox.SelectedIndex = System.Array.IndexOf(_accentBox.Items.ToArray(), ThemeManager.Accent.ToString());
        _accentBox.SelectionChanged += idx =>
        {
            if (idx < 0) return;
            ThemeManager.SetAccent((AccentPreset)idx);
        };
        accentRow.Add(_accentBox);
        Add(accentRow);

        SyncModeButtons();
        ThemeManager.TokensChanged += OnTokensChanged;
    }

    private readonly Button _lightBtn;
    private readonly Button _darkBtn;
    private readonly ComboBox _accentBox;

    private void SetMode(AppTheme mode)
    {
        if (ThemeManager.Theme == mode) return;
        ThemeManager.SetTheme(mode);
    }

    private void SyncModeButtons()
    {
        // Primary variant indicates the active mode; the other stays Outline.
        var dark = ThemeManager.Theme == AppTheme.Dark;
        _lightBtn.Variant = dark ? ButtonVariant.Outline : ButtonVariant.Primary;
        _darkBtn.Variant = dark ? ButtonVariant.Primary : ButtonVariant.Outline;
        _lightBtn.InvalidateBoxStyleNow();
        _darkBtn.InvalidateBoxStyleNow();
    }

    private void OnTokensChanged()
    {
        SyncModeButtons();
        var idx = System.Array.IndexOf(_accentBox.Items.ToArray(), ThemeManager.Accent.ToString());
        if (idx >= 0 && idx != _accentBox.SelectedIndex)
            _accentBox.SelectedIndex = idx;
    }
}

/// <summary>Helper extension for forcing an immediate box-style refresh after a Variant flip.</summary>
internal static class ButtonInvalidateExt
{
    public static void InvalidateBoxStyleNow(this Button btn) => btn.Invalidate();
}
