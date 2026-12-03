namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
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
    public void Rows_NameTheirEditorsForAutomation()
    {
        var settings = new ThemeSettings();
        try
        {
            var mode = Assert.IsType<SegmentedControl>(FindDescendant<SegmentedControl>(settings));
            var toggle = Assert.IsType<ToggleSwitch>(FindDescendant<ToggleSwitch>(settings));

            Assert.Equal("Mode", mode.AutomationName);
            Assert.Equal("theme.mode", mode.AutomationId);
            Assert.False(string.IsNullOrEmpty(toggle.AutomationName));
            Assert.StartsWith("theme.", toggle.AutomationId);
        }
        finally
        {
            settings.Dispose();
        }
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
            // Default (Rounded) → the panel corner equals the medium radius token, not a hardcoded
            // value. The radius is the panel's own (ComputeBoxStyle); the universal CornerRadius
            // knob stays null so a consumer's override wins and survives theme changes.
            Assert.Null(settings.CornerRadius);
            Assert.Equal(new CornerRadius(ThemeManager.Current.RadiusMd), settings.CurrentBoxStyle.Radius);

            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(new CornerRadius(0), settings.CurrentBoxStyle.Radius); // square

            ThemeManager.SetRadius(Radius.Pill);
            Assert.Equal(new CornerRadius(ThemeManager.Current.RadiusMd), settings.CurrentBoxStyle.Radius); // larger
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
    public void DefaultChrome_MatchesTheThemeSwitcherContract()
    {
        // ThemeSwitcher hosts `ThemeSettings { Size = Lg }` in its popover and relies on the
        // default card chrome — this pins that visual contract (surface, border, radius, padding).
        var settings = new ThemeSettings { Size = ThemeSettingsSize.Lg };
        Assert.Equal(SurfaceLevel.Raised, settings.Surface);
        Assert.True(settings.ShowBorder);
        Assert.Null(settings.CornerRadius); // the universal knob stays free for consumers
        Assert.Equal(new Padding(ThemeManager.Current.ContainerPadding), settings.Padding);
        Assert.Equal(420, settings.Width);

        var style = settings.CurrentBoxStyle;
        Assert.Equal(ThemeManager.Current.SurfaceRaised, style.Background);
        Assert.Equal(ThemeManager.Current.Border, style.BorderColor);
        Assert.Equal(1f, style.BorderWidth);
        Assert.Equal(new CornerRadius(ThemeManager.Current.RadiusMd), style.Radius);
        Assert.False(style.ClipChildren);
    }

    [Fact]
    public void Chromeless_StripsCardChromeAndReleasesWidth()
    {
        var settings = new ThemeSettings { Chromeless = true };
        Assert.Equal(SurfaceLevel.None, settings.Surface);
        Assert.False(settings.ShowBorder);
        Assert.Equal(new Padding(0), settings.Padding);
        Assert.Equal(0, settings.Width); // auto/stretch — fills whatever the host arranges
        Assert.False(settings.HasExplicitWidth);

        var style = settings.CurrentBoxStyle;
        Assert.Null(style.Background);
        Assert.Null(style.BorderColor);
        Assert.Equal(new CornerRadius(0), style.Radius);
    }

    [Theory] // the outcome must not depend on object-initializer order
    [InlineData(true)]
    [InlineData(false)]
    public void Chromeless_KeepsAnExplicitSizeOrWidth(bool chromeFlagLast)
    {
        var sized = chromeFlagLast
            ? new ThemeSettings { Size = ThemeSettingsSize.Lg, Chromeless = true }
            : new ThemeSettings { Chromeless = true, Size = ThemeSettingsSize.Lg };
        Assert.True(sized.Chromeless);
        Assert.Equal(420, sized.Width);

        var custom = chromeFlagLast
            ? new ThemeSettings { Width = 500, Chromeless = true }
            : new ThemeSettings { Chromeless = true, Width = 500 };
        Assert.Equal(500, custom.Width);
    }

    [Fact]
    public void Chromeless_ZeroWidth_IsNotCompact_AndReflowsOnArrange()
    {
        var settings = new ThemeSettings { Chromeless = true };
        // A zero (stretch) width must not read as compact: the side-by-side layout keeps its
        // fixed-width label column (the accent row follows the global compact decision).
        Label AccentLabel() => FindLabels(settings).First(l => l.Text == "Accent Color");
        Assert.True(AccentLabel().HasExplicitWidth);
        Assert.Equal(settings.LabelWidth, AccentLabel().Width);

        // First arrange lands a width under the compact threshold → rows re-flow to the stacked
        // layout, whose inline labels carry no fixed column width.
        settings.ArrangeOverride(new Rectangle(0, 0, 300, 600));
        Assert.False(AccentLabel().HasExplicitWidth);
    }

    [Fact]
    public void ChromelessOff_RestoresTheCardChrome()
    {
        var settings = new ThemeSettings { Chromeless = true };
        settings.Chromeless = false;
        Assert.Equal(SurfaceLevel.Raised, settings.Surface);
        Assert.True(settings.ShowBorder);
        Assert.Equal(new Padding(ThemeManager.Current.ContainerPadding), settings.Padding);
        Assert.Equal(340, settings.Width); // the Md preset width returns with the chrome
    }

    [Fact]
    public void CreateAxisEditor_Mode_ReflectsAndApplies()
    {
        var initial = ThemeManager.Mode;
        var panel = new ThemeSettings();
        try
        {
            var seg = Assert.IsType<SegmentedControl>(panel.CreateAxisEditor(ThemeAxis.Mode));
            Assert.Equal((int)initial, seg.SelectedIndex);

            var other = initial == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.Dark;
            seg.SelectedIndex = (int)other;
            Assert.Equal(other, ThemeManager.Mode);
        }
        finally
        {
            ThemeManager.SetMode(initial);
            panel.Dispose();
        }
    }

    [Fact]
    public void CreateAxisEditor_StaysLive_AcrossThemeChangeAndRowRebuild()
    {
        bool initial = ThemeManager.AccentTitleBar;
        var panel = new ThemeSettings();
        try
        {
            var toggle = Assert.IsType<ToggleSwitch>(panel.CreateAxisEditor(ThemeAxis.AccentTitleBar));
            Assert.Equal(initial, toggle.IsOn);

            panel.VisibleAxes = ThemeAxis.Mode; // rebuilds the rows — must not drop the handed-out widget's sync
            ThemeManager.SetAccentTitleBar(!initial);
            Assert.Equal(!initial, toggle.IsOn);
        }
        finally
        {
            ThemeManager.SetAccentTitleBar(initial);
            panel.Dispose();
        }
    }

    [Fact]
    public void CreateAxisEditor_DetachesOnPanelDispose_NoTokensChangedLeak()
    {
        bool initial = ThemeManager.AccentTitleBar;
        int baseline = ThemeManager.TokensChangedHandlerCount;
        var panel = new ThemeSettings();
        ToggleSwitch toggle;
        try
        {
            toggle = Assert.IsType<ToggleSwitch>(panel.CreateAxisEditor(ThemeAxis.AccentTitleBar));
            // Handed-out widgets ride the panel's single subscription — no extra handler per widget.
            Assert.Equal(baseline + 1, ThemeManager.TokensChangedHandlerCount);
        }
        finally
        {
            panel.Dispose();
        }
        try
        {
            Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
            ThemeManager.SetAccentTitleBar(!initial);
            Assert.Equal(initial, toggle.IsOn); // no callback reaches the widget after disposal
        }
        finally
        {
            ThemeManager.SetAccentTitleBar(initial);
        }
    }

    [Fact]
    public void CreateAxisEditor_DisposedWidgetIsPruned_OthersKeepSyncing()
    {
        bool initial = ThemeManager.AccentTitleBar;
        var panel = new ThemeSettings();
        try
        {
            var doomed = panel.CreateAxisEditor(ThemeAxis.AccentTitleBar);
            var survivor = Assert.IsType<ToggleSwitch>(panel.CreateAxisEditor(ThemeAxis.AccentTitleBar));
            doomed.Dispose();

            ThemeManager.SetAccentTitleBar(!initial); // must not touch the dead widget
            Assert.Equal(!initial, survivor.IsOn);
        }
        finally
        {
            ThemeManager.SetAccentTitleBar(initial);
            panel.Dispose();
        }
    }

    [Theory]
    [InlineData(ThemeAxis.None)]
    [InlineData(ThemeAxis.Preset)]
    [InlineData(ThemeAxis.Mode | ThemeAxis.Accent)]
    public void CreateAxisEditor_RejectsNonEditorAxes(ThemeAxis axis)
    {
        var panel = new ThemeSettings();
        try
        {
            Assert.Throws<ArgumentException>(() => panel.CreateAxisEditor(axis));
        }
        finally
        {
            panel.Dispose();
        }
    }

    [Fact]
    public void CreateAxisEditor_HonoursTheConfiguredDiscreteEditor()
    {
        var panel = new ThemeSettings { DiscreteEditor = AxisEditor.Segmented };
        try
        {
            Assert.IsType<SegmentedControl>(panel.CreateAxisEditor(ThemeAxis.Radius));

            panel.SetAxisEditor(ThemeAxis.Radius, AxisEditor.Slider);
            var strip = panel.CreateAxisEditor(ThemeAxis.Radius);
            Assert.NotNull(FindDescendant<Slider>(strip));
        }
        finally
        {
            panel.Dispose();
        }
    }

    [Fact]
    public void LabelWidth_DefaultsTo110_AndDrivesTheLabelColumn()
    {
        var settings = new ThemeSettings();
        Assert.Equal(110, settings.LabelWidth);

        settings.LabelWidth = 150;
        Assert.Contains(FindLabels(settings), l => l.Width == 150);
        Assert.DoesNotContain(FindLabels(settings), l => l.Width == 110);
    }

    [Fact]
    public void SliderRow_DockedLabels_AreVerticallyCentered()
    {
        // Same bug class as AdornedInput's text affix: sectionLabel/valueLabel dock Left/Right beside
        // a Fill Slider in a DockLayout strip, which stretches them to the full row height. Width 420
        // (Lg) keeps the row non-compact (CompactWidth = 380) so the DockLayout branch — not the
        // stacked one — is actually exercised (ThemeSettings.cs:78, :707-708).
        var settings = new ThemeSettings { Size = ThemeSettingsSize.Lg, VisibleAxes = ThemeAxis.Radius };
        var dockedLabels = FindLabels(settings).Where(l => l.Parent?.Layout is DockLayout).ToList();

        Assert.NotEmpty(dockedLabels);
        Assert.All(dockedLabels, l => Assert.Equal(1, l.VAlign));
    }

    private static List<Label> FindLabels(Control root)
    {
        var list = new List<Label>();
        void Walk(Control c)
        {
            if (c is Label l)
                list.Add(l);
            if (c is ContainerControl cc)
                foreach (var child in cc.Children)
                    Walk(child);
        }
        Walk(root);
        return list;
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
    public void ConsumerPadding_SurvivesThemeChange()
    {
        bool initial = ThemeManager.AccentTitleBar;
        var settings = new ThemeSettings { Padding = new Padding(4) };
        try
        {
            ThemeManager.SetAccentTitleBar(!initial); // fires TokensChanged
            Assert.Equal(new Padding(4), settings.Padding);
        }
        finally
        {
            ThemeManager.SetAccentTitleBar(initial);
        }
    }

    [Fact]
    public void ConsumerCornerRadius_SurvivesThemeChange()
    {
        var initial = ThemeManager.RadiusAxis;
        var settings = new ThemeSettings { CornerRadius = 2 };
        try
        {
            ThemeManager.SetRadius(initial == Radius.Sharp ? Radius.Pill : Radius.Sharp);
            Assert.Equal(2, settings.CornerRadius);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }

    [Fact]
    public void ConsumerLayout_SurvivesThemeChange()
    {
        bool initial = ThemeManager.AccentTitleBar;
        var custom = new StackLayout(Orientation.Vertical, 4);
        var settings = new ThemeSettings { Layout = custom };
        try
        {
            ThemeManager.SetAccentTitleBar(!initial);
            Assert.Same(custom, settings.Layout);
        }
        finally
        {
            ThemeManager.SetAccentTitleBar(initial);
        }
    }

    [Fact]
    public void UntouchedPadding_StillTracksTheDensityAxis()
    {
        var initial = ThemeManager.Density;
        var settings = new ThemeSettings();
        try
        {
            ThemeManager.SetDensity(initial == Density.Compact ? Density.Comfortable : Density.Compact);
            Assert.Equal(new Padding(ThemeManager.Current.ContainerPadding), settings.Padding);
        }
        finally
        {
            ThemeManager.SetDensity(initial);
        }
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
