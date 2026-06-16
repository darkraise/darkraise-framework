namespace Darkraise.Win32UI.Controls;

using System;
using System.Linq;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Reusable theme-axis form. Mirrors the web template's <c>ThemeSwitcher</c>
/// popover body: each axis is a horizontal row with a fixed-width muted
/// label on the left and the matching control on the right. The Radius axis
/// rides a slider with a right-aligned value label; enumerable axes (Mode,
/// Preset, Background) use a toggle group; Accent Color uses a 9-column
/// circular-swatch grid. Wires directly to <see cref="ThemeManager"/>.
/// </summary>
public class ThemeSettings : Panel
{
    private const int LabelWidth = 110;

    private ThemeAxis _visibleAxes = ThemeAxis.All;
    private readonly List<Action> _syncs = [];
    private bool _syncing;

    public ThemeSettings()
    {
        Surface = SurfaceLevel.Raised;
        ShowBorder = true;
        CornerRadius = 8;
        Padding = new Padding(16);
        Layout = new StackLayout(Orientation.Vertical, 12);
        RebuildRows();
        // Rows snapshot ThemeManager state when built; resync them whenever an
        // axis changes elsewhere (another ThemeSettings instance, code) so a
        // long-lived panel — e.g. the ThemeSwitcher popover, which is built
        // once and reopened — doesn't show stale values.
        ThemeManager.TokensChanged += SyncFromTheme;
    }

    private void SyncFromTheme()
    {
        // _syncing suppresses the rows' changed-handlers: the control setters
        // raise their events on programmatic sets too, which would echo the
        // same value back into ThemeManager and re-fire TokensChanged.
        _syncing = true;
        try
        {
            foreach (var sync in _syncs)
                sync();
        }
        finally
        {
            _syncing = false;
        }
        Invalidate();
    }

    protected override void OnDisposing()
    {
        ThemeManager.TokensChanged -= SyncFromTheme;
        base.OnDisposing();
    }

    /// <summary>The set of axes shown in the form. Defaults to <see cref="ThemeAxis.All"/>.</summary>
    public ThemeAxis VisibleAxes
    {
        get => _visibleAxes;
        set
        {
            if (_visibleAxes == value)
                return;
            _visibleAxes = value;
            RebuildRows();
            Invalidate();
        }
    }

    public bool IsAxisVisible(ThemeAxis axis) => (_visibleAxes & axis) == axis;

    public void HideAxis(params ThemeAxis[] axes)
    {
        var next = _visibleAxes;
        foreach (var a in axes)
            next &= ~a;
        VisibleAxes = next;
    }

    public void ShowAxis(params ThemeAxis[] axes)
    {
        var next = _visibleAxes;
        foreach (var a in axes)
            next |= a;
        VisibleAxes = next;
    }

    private void RebuildRows()
    {
        _syncs.Clear();
        foreach (var c in Children.ToArray())
            Remove(c);

        if (IsAxisVisible(ThemeAxis.Mode))
            Add(BuildModeRow());
        if (IsAxisVisible(ThemeAxis.Preset))
            Add(BuildPresetRow());
        if (IsAxisVisible(ThemeAxis.Background))
            Add(BuildBackgroundRow());
        if (IsAxisVisible(ThemeAxis.Accent))
            Add(BuildAccentRow());
        if (IsAxisVisible(ThemeAxis.Radius))
            Add(BuildDiscreteSliderRow<Radius>("Radius", () => ThemeManager.RadiusAxis, ThemeManager.SetRadius));

        bool anyWindow = IsAxisVisible(ThemeAxis.WindowBorderIntensity) || IsAxisVisible(ThemeAxis.AccentTitleBar);
        if (anyWindow)
        {
            Add(new Divider());
            Add(NewHeading("Window"));
        }
        if (IsAxisVisible(ThemeAxis.WindowBorderIntensity))
            Add(
                BuildIntSliderRow(
                    "Border intensity",
                    1,
                    4,
                    () => ThemeManager.WindowBorderIntensity,
                    v => v.ToString(),
                    ThemeManager.SetWindowBorderIntensity
                )
            );
        if (IsAxisVisible(ThemeAxis.AccentTitleBar))
            Add(BuildToggleRow("Accent title bar", () => ThemeManager.AccentTitleBar, ThemeManager.SetAccentTitleBar));
    }

    // ── Row layout helpers ──

    private static Panel NewRow()
    {
        return new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, 12) { Align = StackAlign.Center },
            Padding = new Padding(0),
            Surface = SurfaceLevel.None,
        };
    }

    private static Label NewSectionLabel(string text)
    {
        return new Label
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
            FontWeight = 500,
            Width = LabelWidth,
        };
    }

    private static Label NewHeading(string text)
    {
        return new Label
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
            FontWeight = 600,
        };
    }

    private Panel BuildToggleRow(string label, Func<bool> getCurrent, Action<bool> setCurrent)
    {
        var row = NewRow();
        row.Add(NewSectionLabel(label));
        var toggle = new ToggleSwitch { IsOn = getCurrent() };
        toggle.Toggled += on =>
        {
            if (!_syncing)
                setCurrent(on);
        };
        _syncs.Add(() => toggle.IsOn = getCurrent());
        row.Add(toggle);
        return row;
    }

    private Panel BuildIntSliderRow(
        string label,
        int min,
        int max,
        Func<int> getCurrent,
        Func<int, string> format,
        Action<int> setCurrent
    )
    {
        int current = getCurrent();
        var valueLabel = new Label
        {
            Text = format(current),
            TextColor = ThemeColor.Default,
            FontSizeKind = FontSize.Sm,
            FontWeight = 500,
            HAlign = 2,
            Width = 92,
            Height = 24,
        };

        var slider = new Slider
        {
            Min = min,
            Max = max,
            Step = 1,
            Value = current,
            Height = 24,
        };
        slider.ValueChanged += v =>
        {
            int val = Math.Clamp((int)Math.Round(v), min, max);
            valueLabel.Text = format(val);
            valueLabel.Invalidate();
            if (!_syncing)
                setCurrent(val);
        };
        _syncs.Add(() =>
        {
            int val = Math.Clamp(getCurrent(), min, max);
            slider.Value = val;
            valueLabel.Text = format(val);
        });

        var sectionLabel = NewSectionLabel(label);
        sectionLabel.Height = 24;
        var dock = new DockLayout();
        dock.SetDockPosition(sectionLabel, DockPosition.Left);
        dock.SetDockPosition(valueLabel, DockPosition.Right);
        dock.SetDockPosition(slider, DockPosition.Fill);

        var row = new Panel
        {
            Layout = dock,
            Padding = new Padding(0),
            Surface = SurfaceLevel.None,
            Height = 24,
        };
        row.Add(sectionLabel);
        row.Add(valueLabel);
        row.Add(slider);
        return row;
    }

    // ── Mode (Light/Dark/System) ──

    private Panel BuildModeRow()
    {
        var row = NewRow();
        row.Add(NewSectionLabel("Mode"));
        var seg = new SegmentedControl { Variant = SegmentedVariant.Outlined, SizeVariant = FontSize.Sm };
        seg.AddItem("Light", IconKind.Sun);
        seg.AddItem("Dark", IconKind.Moon);
        seg.AddItem("System", IconKind.Monitor);
        seg.SelectedIndex = (int)ThemeManager.Mode;
        seg.SelectionChanged += idx =>
        {
            if (idx >= 0 && !_syncing)
                ThemeManager.SetMode((ThemeMode)idx);
        };
        _syncs.Add(() => seg.SelectedIndex = (int)ThemeManager.Mode);
        row.Add(seg);
        return row;
    }

    // ── Preset (Default/Glass/Sci-fi) ──

    private Panel BuildPresetRow()
    {
        var row = NewRow();
        row.Add(NewSectionLabel("Preset"));
        var seg = new SegmentedControl { Variant = SegmentedVariant.Outlined, SizeVariant = FontSize.Sm };
        seg.AddItem("Default", IconKind.Square);
        seg.AddItem("Glass", IconKind.Blend);
        seg.AddItem("Sci-fi", IconKind.Zap);
        seg.SelectedIndex = (int)ThemeManager.Preset;
        seg.SelectionChanged += idx =>
        {
            if (idx >= 0 && !_syncing)
                ThemeManager.SetPreset((ThemePreset)idx);
        };
        _syncs.Add(() => seg.SelectedIndex = (int)ThemeManager.Preset);
        row.Add(seg);
        return row;
    }

    // ── Background (Solid/Gradient) ──

    private Panel BuildBackgroundRow()
    {
        var row = NewRow();
        row.Add(NewSectionLabel("Background"));
        var seg = new SegmentedControl { Variant = SegmentedVariant.Outlined, SizeVariant = FontSize.Sm };
        seg.AddItem("Solid", IconKind.Square);
        seg.AddItem("Gradient", IconKind.Blend);
        seg.SelectedIndex = (int)ThemeManager.BackgroundStyle;
        seg.SelectionChanged += idx =>
        {
            if (idx >= 0 && !_syncing)
                ThemeManager.SetBackgroundStyle((BackgroundStyle)idx);
        };
        _syncs.Add(() => seg.SelectedIndex = (int)ThemeManager.BackgroundStyle);
        row.Add(seg);
        return row;
    }

    // ── Accent Color (two-row swatch grid) ──

    private Panel BuildAccentRow()
    {
        var row = NewRow();
        row.Add(NewSectionLabel("Accent Color"));

        const int swatch = 24,
            gap = 6;
        int count = 0;
        foreach (var preset in Enum.GetValues<AccentPreset>())
            if (preset != AccentPreset.Default)
                count++;

        // Split the swatches across exactly two rows. Giving the grid an
        // explicit size makes FlowLayout wrap at that width (instead of the
        // unbounded width a horizontal stack would otherwise hand it, which
        // laid every swatch in one clipped row).
        int cols = (count + 1) / 2;
        var grid = new Panel
        {
            Layout = new FlowLayout(hSpacing: gap, vSpacing: gap),
            Padding = new Padding(0),
            Surface = SurfaceLevel.None,
            Width = cols * swatch + (cols - 1) * gap,
            Height = 2 * swatch + gap,
        };
        foreach (var preset in Enum.GetValues<AccentPreset>())
        {
            if (preset == AccentPreset.Default)
                continue;
            grid.Add(new ThemeAccentSwatch(preset) { IsActive = ThemeManager.Accent == preset });
        }
        _syncs.Add(() =>
        {
            foreach (var c in grid.Children)
            {
                if (c is ThemeAccentSwatch s)
                    s.IsActive = s.Preset == ThemeManager.Accent;
            }
        });
        row.Add(grid);
        return row;
    }

    // ── Discrete axis slider row (Radius) ──

    private Panel BuildDiscreteSliderRow<TEnum>(string label, Func<TEnum> getCurrent, Action<TEnum> setCurrent)
        where TEnum : struct, Enum
    {
        var names = Enum.GetNames<TEnum>();
        var values = Enum.GetValues<TEnum>();
        return BuildIntSliderRow(
            label,
            0,
            values.Length - 1,
            () => Math.Max(0, Array.IndexOf(values, getCurrent())),
            idx => names[idx],
            idx => setCurrent(values[idx])
        );
    }
}

/// <summary>
/// Circular color swatch used by the accent picker — paints a 24×24 filled
/// circle in the accent's shade-500 color, plus a 2-pixel foreground ring
/// when <see cref="IsActive"/> is true. Mirrors the web template's
/// <c>.dr-theme-switcher-swatch</c> button.
/// </summary>
internal sealed class ThemeAccentSwatch : Control
{
    private const int SwatchSize = 24;
    private readonly AccentPreset _preset;

    public ThemeAccentSwatch(AccentPreset preset)
    {
        _preset = preset;
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
        Width = SwatchSize;
        Height = SwatchSize;
    }

    public bool IsActive { get; set; }

    internal AccentPreset Preset => _preset;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle area)
    {
        var color = AccentColor.GetBaseColor(_preset);
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        float r = Math.Min(area.Width, area.Height) / 2f;

        if (IsHovered && !IsActive)
            ctx.FillEllipse(cx - r, cy - r, r * 2, r * 2, ColorHelper.ShiftLightness(color, 0.10f));

        float inset = IsActive ? 3f : 0f;
        ctx.FillEllipse(cx - r + inset, cy - r + inset, (r - inset) * 2, (r - inset) * 2, color);

        if (IsActive)
            ctx.DrawEllipse(cx - r + 1, cy - r + 1, r * 2 - 2, r * 2 - 2, Tokens.Foreground, 2f);
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        ThemeManager.SetAccent(_preset);
        IsActive = true;
        if (Parent is ContainerControl siblings)
        {
            foreach (var c in siblings.Children)
            {
                if (c is ThemeAccentSwatch s && !ReferenceEquals(s, this))
                    s.IsActive = false;
            }
            siblings.Invalidate();
        }
        Invalidate();
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        Invalidate();
    }
}
