namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ThemeSettingsTests
{
    public ThemeSettingsTests() => ThemeManager.Initialize();

    private static T? FindDescendant<T>(Control root)
        where T : Control
    {
        if (root is T match)
            return match;
        if (root is ContainerControl cc)
        {
            foreach (var child in cc.Children)
            {
                if (FindDescendant<T>(child) is { } found)
                    return found;
            }
        }
        return null;
    }

    [Fact]
    public void ToggleRow_ReflectsExternalThemeChange()
    {
        bool initial = ThemeManager.AccentTitleBar;
        var settings = new ThemeSettings();
        try
        {
            var toggle = Assert.IsType<ToggleSwitch>(FindDescendant<ToggleSwitch>(settings));
            Assert.Equal(initial, toggle.IsOn);

            // External change (another panel, code) — the row must resync.
            ThemeManager.SetAccentTitleBar(!initial);
            Assert.Equal(!initial, toggle.IsOn);
        }
        finally
        {
            ThemeManager.SetAccentTitleBar(initial);
        }
    }

    [Fact]
    public void ModeRow_ReflectsExternalThemeChange()
    {
        var initial = ThemeManager.Mode;
        var settings = new ThemeSettings();
        try
        {
            var seg = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings)); // first row = Mode
            Assert.Equal((int)initial, seg.SelectedIndex);

            var other = initial == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.Dark;
            ThemeManager.SetMode(other);
            Assert.Equal((int)other, seg.SelectedIndex);
        }
        finally
        {
            ThemeManager.SetMode(initial);
        }
    }

    [Fact]
    public void PanelCorner_TracksThemeRadius()
    {
        var initial = ThemeManager.RadiusAxis;
        var settings = new ThemeSettings();
        try
        {
            // Default (Rounded) → the panel corner equals the medium radius token, not a hardcoded value.
            Assert.Equal(ThemeManager.Current.RadiusMd, settings.CornerRadius!.Value);

            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(0, settings.CornerRadius!.Value); // square

            ThemeManager.SetRadius(Radius.Pill);
            Assert.Equal(ThemeManager.Current.RadiusMd, settings.CornerRadius!.Value); // larger
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }

    [Fact]
    public void ExternalChange_DoesNotEchoTokensChanged()
    {
        bool initial = ThemeManager.AccentTitleBar;
        var settings = new ThemeSettings();
        int fired = 0;
        Action count = () => fired++;
        ThemeManager.TokensChanged += count;
        try
        {
            ThemeManager.SetAccentTitleBar(!initial);
            // The sync must not feed the same value back into ThemeManager
            // (control setters raise their changed events on programmatic sets).
            Assert.Equal(1, fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= count;
            ThemeManager.SetAccentTitleBar(initial);
            _ = settings;
        }
    }

    [Fact]
    public void UserToggle_StillAppliesTheSetting()
    {
        bool initial = ThemeManager.AccentTitleBar;
        var settings = new ThemeSettings();
        try
        {
            var toggle = Assert.IsType<ToggleSwitch>(FindDescendant<ToggleSwitch>(settings));
            toggle.OnMouseDown(MouseButton.Left, 5, 8); // press on the switch column (only that is interactive)
            toggle.OnClick();
            Assert.Equal(!initial, ThemeManager.AccentTitleBar);
        }
        finally
        {
            ThemeManager.SetAccentTitleBar(initial);
        }
    }

    [Fact]
    public void DisposedPanel_StopsSyncing()
    {
        bool initial = ThemeManager.AccentTitleBar;
        var settings = new ThemeSettings();
        var host = new Panel();
        host.Add(settings);
        var toggle = Assert.IsType<ToggleSwitch>(FindDescendant<ToggleSwitch>(settings));
        try
        {
            host.Remove(settings); // disposes the subtree — must unsubscribe
            ThemeManager.SetAccentTitleBar(!initial);
            Assert.Equal(initial, toggle.IsOn); // no further sync after disposal
        }
        finally
        {
            ThemeManager.SetAccentTitleBar(initial);
        }
    }

    [Fact]
    public void Size_defaults_to_medium() => Assert.Equal(ThemeSettingsSize.Md, new ThemeSettings().Size);

    [Theory]
    [InlineData(ThemeSettingsSize.Sm, 280)]
    [InlineData(ThemeSettingsSize.Md, 340)]
    [InlineData(ThemeSettingsSize.Lg, 420)]
    public void Size_drives_an_explicit_width(ThemeSettingsSize size, int expectedWidth)
    {
        var settings = new ThemeSettings { Size = size };
        Assert.Equal(expectedWidth, settings.Width);
        Assert.True(settings.HasExplicitWidth); // so a stretching parent honours it
    }

    [Fact]
    public void Explicit_width_overrides_the_size_preset()
    {
        var settings = new ThemeSettings { Size = ThemeSettingsSize.Lg, Width = 500 };
        Assert.Equal(500, settings.Width);
    }
}
