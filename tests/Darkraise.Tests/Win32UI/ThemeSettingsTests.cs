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

    [Fact]
    public void DiscreteEditor_DefaultsToSlider()
    {
        // Show only Radius: with the default editor it is a Slider, not a SegmentedControl.
        var settings = new ThemeSettings { VisibleAxes = ThemeAxis.Radius };
        Assert.NotNull(FindDescendant<Slider>(settings));
        Assert.Null(FindDescendant<SegmentedControl>(settings));
    }

    [Fact]
    public void SegmentedRadius_ReflectsAndAppliesTheAxis()
    {
        var initial = ThemeManager.RadiusAxis;
        var settings = new ThemeSettings { VisibleAxes = ThemeAxis.Radius, DiscreteEditor = AxisEditor.Segmented };
        try
        {
            var seg = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings));
            Assert.Equal((int)ThemeManager.RadiusAxis, seg.SelectedIndex);

            seg.SelectedIndex = (int)Radius.Sharp;
            Assert.Equal(Radius.Sharp, ThemeManager.RadiusAxis);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }

    [Fact]
    public void SegmentedRow_ResyncsOnExternalChange_NoEcho()
    {
        var initial = ThemeManager.RadiusAxis;
        var settings = new ThemeSettings { VisibleAxes = ThemeAxis.Radius, DiscreteEditor = AxisEditor.Segmented };
        try
        {
            var seg = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings));
            var target = ThemeManager.RadiusAxis == Radius.Sharp ? Radius.Pill : Radius.Sharp;
            ThemeManager.SetRadius(target);
            Assert.Equal((int)target, seg.SelectedIndex);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }

    [Fact]
    public void PerAxisOverride_SelectsEditorPerAxis()
    {
        // Radius overridden to Segmented (global default Slider): a SegmentedControl, no Slider.
        var radiusSeg = new ThemeSettings { VisibleAxes = ThemeAxis.Radius };
        radiusSeg.SetAxisEditor(ThemeAxis.Radius, AxisEditor.Segmented);
        Assert.NotNull(FindDescendant<SegmentedControl>(radiusSeg));
        Assert.Null(FindDescendant<Slider>(radiusSeg));

        // Density overridden to Slider (global default Segmented): a Slider, no SegmentedControl.
        var densitySlider = new ThemeSettings { VisibleAxes = ThemeAxis.Density, DiscreteEditor = AxisEditor.Segmented };
        densitySlider.SetAxisEditor(ThemeAxis.Density, AxisEditor.Slider);
        Assert.NotNull(FindDescendant<Slider>(densitySlider));
        Assert.Null(FindDescendant<SegmentedControl>(densitySlider));
    }

    [Fact]
    public void SegmentedVariant_PropagatesToSegmentedControls()
    {
        var settings = new ThemeSettings { SegmentedVariant = SegmentedVariant.Filled };
        var seg = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings));
        Assert.Equal(SegmentedVariant.Filled, seg.Variant);
    }

    [Fact]
    public void SegmentedVariant_DefaultsToOutlined()
    {
        var settings = new ThemeSettings();
        var seg = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings));
        Assert.Equal(SegmentedVariant.Outlined, seg.Variant);
    }

    [Fact]
    public void SegmentedVariant_PropagatesToSegmentedControls_ElevatedOutline()
    {
        // Round-trips the fourth variant the same way Filled does above — ThemeSettings stores and
        // forwards SegmentedVariant generically (no switch over its values), so a new enum member
        // needs no code change there; this pins that it actually reaches the child control.
        var settings = new ThemeSettings { SegmentedVariant = SegmentedVariant.ElevatedOutline };
        var seg = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings));
        Assert.Equal(SegmentedVariant.ElevatedOutline, seg.Variant);
    }

    [Fact]
    public void Builder_SegmentedVariant_SetsVariant()
    {
        var settings = new Darkraise.Win32UI.Builder.ThemeSettingsBuilder().SegmentedVariant(SegmentedVariant.Filled).Build();
        var seg = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings));
        Assert.Equal(SegmentedVariant.Filled, seg.Variant);
    }

    [Fact]
    public void SegmentedControl_FillsContentWidth_ToCoverLabels()
    {
        // The old bug clamped the segmented narrower than its labels. It must now be given a concrete
        // width that fills its slot: at the default Md preset the row stacks and the segmented spans
        // the panel's content width (panel width minus the 16px form padding on each side).
        var settings = new ThemeSettings { VisibleAxes = ThemeAxis.Density, DiscreteEditor = AxisEditor.Segmented };
        var seg = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings));

        Assert.True(seg.HasExplicitWidth, "the segmented row must be given a concrete width");
        const int formPaddingBothSides = 32; // 2 × ThemeSettings FormPadding (16)
        Assert.Equal(settings.Width - formPaddingBothSides, seg.Width);
    }
}
