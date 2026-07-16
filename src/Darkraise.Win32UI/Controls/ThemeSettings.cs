namespace Darkraise.Win32UI.Controls;

using System;
using System.Linq;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Semantic width presets for <see cref="ThemeSettings"/> — prefer these over a raw pixel width.</summary>
public enum ThemeSettingsSize
{
    /// <summary>Small — tight popovers and narrow side panels (280px).</summary>
    Sm,

    /// <summary>Medium — the default; comfortable for most settings pages (340px).</summary>
    Md,

    /// <summary>Large — roomy popovers and full appearance panels (420px).</summary>
    Lg,
}

/// <summary>Editor widget for a discrete theme axis (Density / Radius) in <see cref="ThemeSettings"/>.</summary>
public enum AxisEditor
{
    /// <summary>A continuous slider with a value label (the default).</summary>
    Slider,

    /// <summary>A segmented button group, one segment per enum value.</summary>
    Segmented,
}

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
    private int FormPadding => Tokens.ContainerPadding;
    private int RowGap => Tokens.StackGap;

    [ThemeExempt(
        "6px accent-swatch grid gap is web-parity (mirrors the web ThemeSwitcher swatch grid) and feeds the "
            + "wrap/column math — a grid-gap role off the §5 scale, distinct from the FormLabelGap label-gap role "
            + "(controller ruling 1); snapping to SpacingXs/SpacingSm would visibly change the grid"
    )]
    private const int SwatchGridGap = 6;

    // Below this width the side-by-side label + control row doesn't leave room for the segmented
    // controls (~210px), so rows stack the label above a full-width control instead.
    private const int CompactWidth = 380;

    private ThemeAxis _visibleAxes = ThemeAxis.All;
    private ThemeSettingsSize _size = ThemeSettingsSize.Md;
    private bool _builtCompact;
    private readonly List<Action> _syncs = [];
    private bool _syncing;
    private AxisEditor _discreteEditor = AxisEditor.Slider;
    private readonly Dictionary<ThemeAxis, AxisEditor> _axisEditors = [];
    private SegmentedVariant _segmentedVariant = SegmentedVariant.Outlined;
    private bool? _onOverlay;

    /// <summary>Stack rows vertically (label above control) when too narrow for the side-by-side form.</summary>
    private bool IsCompact => Width is > 0 and < CompactWidth;

    /// <summary>Usable width inside the form padding.</summary>
    private int ContentWidth => Math.Max(0, Width - 2 * FormPadding);

    public ThemeSettings()
    {
        Surface = SurfaceLevel.Raised;
        ShowBorder = true;
        CornerRadius = Tokens.RadiusMd; // tracks the theme radius axis (kept in sync by SyncFromTheme)
        Padding = new Padding(FormPadding);
        Layout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
        Width = WidthForSize(_size); // semantic default; setting Width or Size directly overrides it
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
        // The radius axis is one of the synced tokens — re-resolve the panel's own corner so the
        // container tracks the setting (the rows above only resync their values, not the chrome).
        // Padding and the row-stack gap snapshot token values at construction, so they re-resolve
        // here too.
        CornerRadius = Tokens.RadiusMd;
        Padding = new Padding(FormPadding);
        Layout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
        InvalidateBoxStyle(animate: false);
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

    /// <summary>
    /// Semantic width preset. Setting it applies the matching pixel width (so a stretching parent
    /// honours it); set <see cref="Control.Width"/> directly only when a custom pixel width is needed.
    /// Defaults to <see cref="ThemeSettingsSize.Md"/>.
    /// </summary>
    public ThemeSettingsSize Size
    {
        get => _size;
        set
        {
            _size = value;
            Width = WidthForSize(value);
            RebuildRows(); // re-flow rows (side-by-side vs stacked) for the new width
        }
    }

    /// <summary>Default editor for the discrete axes (Density / Radius). Defaults to <see cref="AxisEditor.Slider"/>.</summary>
    public AxisEditor DiscreteEditor
    {
        get => _discreteEditor;
        set
        {
            if (_discreteEditor == value)
                return;
            _discreteEditor = value;
            RebuildRows();
            Invalidate();
        }
    }

    /// <summary>
    /// Visual variant for every segmented control in the form (Mode, Background, and any segmented
    /// discrete axis). Defaults to <see cref="SegmentedVariant.Outlined"/>.
    /// </summary>
    public SegmentedVariant SegmentedVariant
    {
        get => _segmentedVariant;
        set
        {
            if (_segmentedVariant == value)
                return;
            _segmentedVariant = value;
            RebuildRows();
            Invalidate();
        }
    }

    /// <summary>
    /// True when this panel is hosted on a <c>SurfaceOverlay</c>-family surface (e.g. the
    /// <see cref="ThemeSwitcher"/> popover) — propagates to the "Window" section's <see cref="Divider"/>
    /// so its stroke escalates the same way a directly-opted-in <see cref="Divider.OnOverlay"/> does.
    /// Unset, it resolves from <see cref="Control.HostSurface"/> — the inner Divider then resolves
    /// its own host through the parent chain; an explicit set still wins and is propagated.
    /// </summary>
    public bool OnOverlay
    {
        get => _onOverlay ?? HostSurface.IsOverlayFamily();
        set
        {
            if (_onOverlay == value)
                return;
            _onOverlay = value;
            RebuildRows();
            Invalidate();
        }
    }

    /// <summary>Override the editor for a single discrete axis, taking precedence over <see cref="DiscreteEditor"/>.</summary>
    public void SetAxisEditor(ThemeAxis axis, AxisEditor editor)
    {
        _axisEditors[axis] = editor;
        RebuildRows();
        Invalidate();
    }

    private AxisEditor ResolveEditor(ThemeAxis axis) => _axisEditors.TryGetValue(axis, out var e) ? e : _discreteEditor;

    protected internal override void OnResize()
    {
        // A raw Width change (rather than via Size) can also cross the compact threshold.
        if (IsCompact != _builtCompact)
            RebuildRows();
        base.OnResize();
    }

    [ThemeExempt(
        "ThemeSettingsSize preset form widths (280/340/420) are intrinsic control design mirroring the web "
            + "ThemeSwitcher popover body width; no width token exists to express overall form widths"
    )]
    private static int WidthForSize(ThemeSettingsSize size) =>
        size switch
        {
            ThemeSettingsSize.Sm => 280,
            ThemeSettingsSize.Lg => 420,
            _ => 340,
        };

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
        _builtCompact = IsCompact;
        _syncs.Clear();
        foreach (var c in Children.ToArray())
            Remove(c);

        if (IsAxisVisible(ThemeAxis.Mode))
            Add(BuildModeRow());
        // No preset row: Default is the only preset, so there is nothing to choose.
        if (IsAxisVisible(ThemeAxis.Background))
            Add(BuildBackgroundRow());
        if (IsAxisVisible(ThemeAxis.Accent))
            Add(BuildAccentRow());
        if (IsAxisVisible(ThemeAxis.Radius))
            Add(BuildDiscreteRow<Radius>(ThemeAxis.Radius, "Radius", () => ThemeManager.RadiusAxis, ThemeManager.SetRadius));
        if (IsAxisVisible(ThemeAxis.Density))
            Add(BuildDiscreteRow<Density>(ThemeAxis.Density, "Density", () => ThemeManager.Density, ThemeManager.SetDensity));

        bool anyWindow = IsAxisVisible(ThemeAxis.WindowBorderIntensity) || IsAxisVisible(ThemeAxis.AccentTitleBar);
        if (anyWindow)
        {
            // An explicit opt-in propagates; unset, the Divider resolves its own host through the
            // parent chain (it is a real child of this panel).
            Add(_onOverlay is { } explicitOverlay ? new Divider { OnOverlay = explicitOverlay } : new Divider());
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

    private Panel NewRow()
    {
        return new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, RowGap) { Align = StackAlign.Center },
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
            FontWeight = ThemeManager.Current.FontWeightBold,
            Width = LabelWidth,
        };
    }

    /// <summary>A natural-width axis label for the stacked (compact) layout — no fixed column width.</summary>
    private static Label NewInlineLabel(string text)
    {
        return new Label
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
            FontWeight = ThemeManager.Current.FontWeightBold,
        };
    }

    /// <summary>
    /// Lay out an axis label and its control: side-by-side (label column left) when wide, or
    /// stacked (label above a full-width control) when <see cref="IsCompact"/>.
    /// </summary>
    private Panel LabeledRow(string label, Control control) => LabeledRow(label, control, IsCompact);

    /// <summary>As <see cref="LabeledRow(string, Control)"/> but with an explicit stack decision,
    /// so a row can stack independently of the global compact threshold (e.g. a wide control that
    /// does not fit beside the label column).</summary>
    private Panel LabeledRow(string label, Control control, bool stack)
    {
        if (stack)
        {
            var col = new Panel
            {
                Layout = new StackLayout(Orientation.Vertical, Tokens.FormLabelGap) { Align = StackAlign.Stretch },
                Surface = SurfaceLevel.None,
            };
            col.Add(NewInlineLabel(label));
            col.Add(control);
            return col;
        }

        var row = NewRow();
        row.Add(NewSectionLabel(label));
        row.Add(control);
        return row;
    }

    /// <summary>A segmented control preconfigured with the form's shared <see cref="SegmentedVariant"/>.</summary>
    private SegmentedControl NewSegmented() => new() { Variant = _segmentedVariant, SizeVariant = FontSize.Sm };

    /// <summary>
    /// Lay out a segmented control so it always covers its labels: size it to fill the available
    /// slot but never below its own min-content width, and stack (label above) when it does not fit
    /// beside the fixed label column.
    /// </summary>
    private Panel SegmentedRow(string label, SegmentedControl seg)
    {
        // Stack (label above) when the control's min-content doesn't fit beside the label column, so
        // it gets the full content width; otherwise keep it side-by-side. Either way it fills its slot
        // — the widest label then fits in slot/count (the measured padding is breathing room, not a
        // hard floor), so labels stay visible without overflowing the fixed-width panel.
        int content = seg.Measure(new Size(int.MaxValue, int.MaxValue)).Width;
        int sideBudget = Math.Max(0, ContentWidth - LabelWidth - RowGap);
        bool stack = IsCompact || content > sideBudget;
        seg.Width = stack ? ContentWidth : sideBudget;
        return LabeledRow(label, seg, stack);
    }

    private static Label NewHeading(string text)
    {
        return new Label
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
            FontWeight = ThemeManager.Current.FontWeightBold,
        };
    }

    private Panel BuildToggleRow(string label, Func<bool> getCurrent, Action<bool> setCurrent)
    {
        var row = NewRow();
        row.Add(NewSectionLabel(label));
        var toggle = new ToggleSwitch { IsOn = getCurrent() };
        toggle.IsOnChanged += on =>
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
            FontWeight = Tokens.FontWeightBold,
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

        if (IsCompact)
        {
            // Stacked: label on top, then a full-width [slider | value] row.
            var bottomDock = new DockLayout();
            bottomDock.SetDockPosition(valueLabel, DockPosition.Right);
            bottomDock.SetDockPosition(slider, DockPosition.Fill);
            var bottom = new Panel
            {
                Layout = bottomDock,
                Surface = SurfaceLevel.None,
                Height = 24,
            };
            bottom.Add(valueLabel);
            bottom.Add(slider);

            var col = new Panel
            {
                Layout = new StackLayout(Orientation.Vertical, Tokens.FormLabelGap) { Align = StackAlign.Stretch },
                Surface = SurfaceLevel.None,
            };
            col.Add(NewInlineLabel(label));
            col.Add(bottom);
            return col;
        }

        var sectionLabel = NewSectionLabel(label);
        sectionLabel.Height = 24;
        var dock = new DockLayout();
        dock.SetDockPosition(sectionLabel, DockPosition.Left);
        dock.SetDockPosition(valueLabel, DockPosition.Right);
        dock.SetDockPosition(slider, DockPosition.Fill);

        var row = new Panel
        {
            Layout = dock,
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
        var seg = NewSegmented();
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
        return SegmentedRow("Mode", seg);
    }

    // ── Background (Solid/Gradient) ──

    private Panel BuildBackgroundRow()
    {
        var seg = NewSegmented();
        seg.AddItem("Solid", IconKind.Square);
        seg.AddItem("Gradient", IconKind.Blend);
        seg.SelectedIndex = (int)ThemeManager.BackgroundStyle;
        seg.SelectionChanged += idx =>
        {
            if (idx >= 0 && !_syncing)
                ThemeManager.SetBackgroundStyle((BackgroundStyle)idx);
        };
        _syncs.Add(() => seg.SelectedIndex = (int)ThemeManager.BackgroundStyle);
        return SegmentedRow("Background", seg);
    }

    // ── Accent Color (two-row swatch grid) ──

    private Panel BuildAccentRow()
    {
        const int swatch = 24;
        const int gap = SwatchGridGap;
        int count = 0;
        foreach (var preset in Enum.GetValues<AccentPreset>())
            if (preset != AccentPreset.Default)
                count++;

        // Fit the swatch grid to the width available to the control so it wraps into as many rows as
        // needed instead of overflowing. The wide layout reserves the label column; compact gets the
        // full content width. Giving the grid an explicit size makes FlowLayout wrap at that width.
        int budget = IsCompact ? ContentWidth : ContentWidth - LabelWidth - RowGap;
        int maxCols = Math.Max(1, (budget + gap) / (swatch + gap));
        int cols = count == 0 ? 1 : Math.Clamp(maxCols, 1, count);
        int gridRows = count == 0 ? 0 : (count + cols - 1) / cols;

        var grid = new Panel
        {
            Layout = new FlowLayout(hSpacing: gap, vSpacing: gap),
            Surface = SurfaceLevel.None,
            Width = cols * swatch + (cols - 1) * gap,
            Height = Math.Max(swatch, gridRows * swatch + Math.Max(0, gridRows - 1) * gap),
        };
        foreach (var preset in Enum.GetValues<AccentPreset>())
        {
            if (preset == AccentPreset.Default)
                continue;
            grid.Add(new ThemeAccentSwatch(preset) { IsActive = preset == AccentColor.Resolve(ThemeManager.Accent) });
        }
        _syncs.Add(() =>
        {
            foreach (var c in grid.Children)
            {
                if (c is ThemeAccentSwatch s)
                    s.IsActive = s.Preset == AccentColor.Resolve(ThemeManager.Accent);
            }
        });
        return LabeledRow("Accent Color", grid);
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

    private Panel BuildDiscreteRow<TEnum>(ThemeAxis axis, string label, Func<TEnum> getCurrent, Action<TEnum> setCurrent)
        where TEnum : struct, Enum =>
        ResolveEditor(axis) == AxisEditor.Segmented
            ? BuildDiscreteSegmentedRow(label, getCurrent, setCurrent)
            : BuildDiscreteSliderRow(label, getCurrent, setCurrent);

    // ── Discrete axis segmented row (mirrors BuildModeRow / BuildBackgroundRow) ──

    private Panel BuildDiscreteSegmentedRow<TEnum>(string label, Func<TEnum> getCurrent, Action<TEnum> setCurrent)
        where TEnum : struct, Enum
    {
        var names = Enum.GetNames<TEnum>();
        var values = Enum.GetValues<TEnum>();
        var seg = NewSegmented();
        foreach (var name in names)
            seg.AddItem(name);
        seg.SelectedIndex = Math.Max(0, Array.IndexOf(values, getCurrent())); // set before subscribing → no init echo
        seg.SelectionChanged += idx =>
        {
            if (idx >= 0 && !_syncing)
                setCurrent(values[idx]);
        };
        _syncs.Add(() => seg.SelectedIndex = Math.Max(0, Array.IndexOf(values, getCurrent())));
        return SegmentedRow(label, seg);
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

    // MS-29/§10: the swatch was a silent tab stop — Enter/Space now fire OnClick like a click.
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            // Circular radius so the §6 ring follows the swatch circle, not a square.
            Radius = new CornerRadius(SwatchSize / 2f),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle area)
    {
        var color = AccentColor.GetBaseColor(_preset);
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        float r = Math.Min(area.Width, area.Height) / 2f;

        // MS-29: the hover shift IS the fill — painting the base color over it at identical
        // bounds (the pre-fix code) made hover feedback invisible.
        var fill = IsHovered && !IsActive ? ColorHelper.ShiftLightness(color, 0.10f) : color;

        float inset = IsActive ? 3f : 0f;
        ctx.FillEllipse(cx - r + inset, cy - r + inset, (r - inset) * 2, (r - inset) * 2, fill);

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
