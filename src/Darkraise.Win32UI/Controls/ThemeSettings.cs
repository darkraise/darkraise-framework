namespace Darkraise.Win32UI.Controls;

using System;
using System.Globalization;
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
    private static int FormPadding => Tokens.ContainerPadding;
    private static int RowGap => Tokens.StackGap;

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
    private int _builtWidth;
    private readonly List<Action> _syncs = [];
    private readonly List<(Control Widget, Action Sync)> _externalSyncs = [];
    private bool _syncing;
    private AxisEditor _discreteEditor = AxisEditor.Slider;
    private readonly Dictionary<ThemeAxis, AxisEditor> _axisEditors = [];
    private SegmentedVariant _segmentedVariant = SegmentedVariant.Outlined;
    private int _labelWidth = 110;
    private bool _chromeless;
    private bool _sizePinned;
    private bool _reflowing;
    private Padding _appliedPadding;
    private ILayoutManager? _appliedLayout;
    private bool _consumerPadding;
    private bool _consumerLayout;

    /// <summary>Stack rows vertically (label above control) when too narrow for the side-by-side
    /// form. A zero (auto/stretch) width is never compact: the form builds the side-by-side layout
    /// and re-flows on arrange once the host assigns the real width.</summary>
    private bool IsCompact => Width is > 0 and < CompactWidth;

    /// <summary>Usable width inside the panel's padding.</summary>
    private int ContentWidth => Math.Max(0, Width - Padding.Horizontal);

    public ThemeSettings()
    {
        Surface = SurfaceLevel.Raised;
        ShowBorder = true;
        ApplyManagedPadding();
        ApplyManagedLayout();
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
        _externalSyncs.RemoveAll(e => e.Widget.IsDisposed);
        // _syncing suppresses the rows' changed-handlers: the control setters
        // raise their events on programmatic sets too, which would echo the
        // same value back into ThemeManager and re-fire TokensChanged.
        _syncing = true;
        try
        {
            foreach (var sync in _syncs)
                sync();
            foreach (var (_, sync) in _externalSyncs)
                sync();
        }
        finally
        {
            _syncing = false;
        }
        // Padding and the row-stack gap snapshot token values at construction, so they re-resolve
        // here — but only while still theme-managed: a consumer-set value must survive
        // TokensChanged. The panel corner needs no re-apply — ComputeBoxStyle reads the radius
        // token live on the invalidate below.
        if (!ConsumerOwnsPadding())
            ApplyManagedPadding();
        if (!ConsumerOwnsLayout())
            ApplyManagedLayout();
        InvalidateBoxStyle(animate: false);
        Invalidate();
    }

    // ── Theme-managed chrome ──
    // The panel re-resolves its padding and row-stack layout from theme tokens on every
    // TokensChanged. To keep a consumer-assigned value from being clobbered by that re-apply, the
    // panel records the exact value (padding) / instance (layout) it last applied; any divergence
    // means a consumer wrote the property — through whatever path (directly, a builder, Draml) —
    // and management stops for good. The corner radius needs none of this: it lives in
    // ComputeBoxStyle as the panel's OWN radius, so the universal Control.CornerRadius knob stays
    // null until a consumer sets it, and Control layers a set knob on top centrally.

    private void ApplyManagedPadding()
    {
        Padding = _chromeless ? Padding.Zero : new Padding(FormPadding);
        _appliedPadding = Padding;
    }

    private void ApplyManagedLayout()
    {
        Layout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
        _appliedLayout = Layout;
    }

    private bool ConsumerOwnsPadding() => _consumerPadding |= Padding != _appliedPadding;

    private bool ConsumerOwnsLayout() => _consumerLayout |= !ReferenceEquals(Layout, _appliedLayout);

    protected override BoxStyle ComputeBoxStyle()
    {
        var style = base.ComputeBoxStyle();
        return _chromeless ? style : style with { Radius = new CornerRadius(Tokens.RadiusMd) };
    }

    protected override void OnDisposing()
    {
        ThemeManager.TokensChanged -= SyncFromTheme;
        _externalSyncs.Clear();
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
            _sizePinned = true;
            Width = WidthForSize(value);
            RebuildRows(); // re-flow rows (side-by-side vs stacked) for the new width
        }
    }

    /// <summary>
    /// Strips the card chrome for embedding in a consumer-styled container: no surface fill, no
    /// border, no corner radius, and no form padding. Enabling it also releases the width to 0
    /// (auto/stretch — the form fills whatever its host arranges, laying out side-by-side and
    /// re-flowing once real bounds land) unless <see cref="Size"/> was chosen or
    /// <see cref="Control.Width"/> holds a non-preset value. Disabling restores the default card
    /// chrome and, while the width is still 0, the <see cref="Size"/> preset width. Defaults to
    /// <see langword="false"/>.
    /// </summary>
    public bool Chromeless
    {
        get => _chromeless;
        set
        {
            if (_chromeless == value)
                return;
            bool ownsPadding = ConsumerOwnsPadding(); // resolve before the mode flips the managed value
            _chromeless = value;
            if (value)
            {
                Surface = SurfaceLevel.None;
                ShowBorder = false;
                if (!_sizePinned && Width == WidthForSize(_size))
                    Width = 0;
            }
            else
            {
                Surface = SurfaceLevel.Raised;
                ShowBorder = true;
                if (Width <= 0)
                    Width = WidthForSize(_size);
            }
            if (!ownsPadding)
                ApplyManagedPadding();
            RebuildRows();
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    /// <summary>
    /// Pixel width of the fixed label column in the side-by-side row layout (compact/stacked rows
    /// put a natural-width label above the control instead). Defaults to 110, mirroring the web
    /// ThemeSwitcher's label column.
    /// </summary>
    public int LabelWidth
    {
        get => _labelWidth;
        set
        {
            if (_labelWidth == value)
                return;
            _labelWidth = value;
            RebuildRows();
            Invalidate();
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

    /// <summary>Override the editor for a single discrete axis, taking precedence over <see cref="DiscreteEditor"/>.</summary>
    public void SetAxisEditor(ThemeAxis axis, AxisEditor editor)
    {
        _axisEditors[axis] = editor;
        RebuildRows();
        Invalidate();
    }

    private AxisEditor ResolveEditor(ThemeAxis axis) => _axisEditors.TryGetValue(axis, out var e) ? e : _discreteEditor;

    /// <summary>
    /// Creates a single live-wired editor widget for <paramref name="axis"/> — the bare control
    /// (segmented group, slider strip, swatch grid, or toggle) without the form's label column or
    /// card chrome — for placement anywhere in a consumer-built layout. The widget shows the
    /// current <see cref="ThemeManager"/> value, applies user input back to it, honours the
    /// panel's <see cref="DiscreteEditor"/> / <see cref="SetAxisEditor"/> / <see cref="SegmentedVariant"/>
    /// configuration, and stays in sync across theme changes through this panel's single
    /// <c>ThemeManager.TokensChanged</c> subscription.
    /// <para>
    /// Lifetime: the panel owns the sync wiring; the caller owns the widget's placement and
    /// disposal. A handed-out widget must NOT outlive the panel that created it — disposing the
    /// panel unhooks <c>TokensChanged</c> (see <see cref="OnDisposing"/>), permanently freezing
    /// every widget it handed out. Disposing a widget before the panel is safe: its sync entry is
    /// pruned on the next theme change.
    /// </para>
    /// </summary>
    /// <param name="axis">Exactly one axis flag. <see cref="ThemeAxis.Preset"/> has no editor
    /// (the application chooses its preset).</param>
    /// <exception cref="ArgumentException">Zero or multiple flags, or an axis with no editor.</exception>
    public Control CreateAxisEditor(ThemeAxis axis)
    {
        var syncs = new List<Action>();
        Control editor = axis switch
        {
            ThemeAxis.Mode => CreateModeEditor(syncs),
            ThemeAxis.Background => CreateBackgroundEditor(syncs),
            ThemeAxis.Accent => CreateAccentGrid(budget: null, syncs),
            ThemeAxis.Radius => CreateDiscreteEditor<Radius>(
                ThemeAxis.Radius,
                () => ThemeManager.RadiusAxis,
                ThemeManager.SetRadius,
                syncs
            ),
            ThemeAxis.Density => CreateDiscreteEditor<Density>(
                ThemeAxis.Density,
                () => ThemeManager.Density,
                ThemeManager.SetDensity,
                syncs
            ),
            ThemeAxis.WindowBorderIntensity => CreateIntSliderEditor(
                1,
                4,
                () => ThemeManager.WindowBorderIntensity,
                v => v.ToString(CultureInfo.CurrentCulture),
                ThemeManager.SetWindowBorderIntensity,
                syncs
            ),
            ThemeAxis.AccentTitleBar => CreateToggle(() => ThemeManager.AccentTitleBar, ThemeManager.SetAccentTitleBar, syncs),
            ThemeAxis.Preset => throw new ArgumentException(
                "ThemeAxis.Preset has no editor — the application chooses its preset.",
                nameof(axis)
            ),
            _ => throw new ArgumentException($"CreateAxisEditor requires exactly one axis flag, got '{axis}'.", nameof(axis)),
        };
        _externalSyncs.Add(
            (
                editor,
                syncs is [var only]
                    ? only
                    : () =>
                    {
                        foreach (var sync in syncs)
                            sync();
                    }
            )
        );
        return editor;
    }

    protected internal override void OnResize()
    {
        // A raw Width change (rather than via Size) can cross the compact threshold or stale the
        // width-derived row math (segmented slot widths, accent-grid wrap).
        if (Width != _builtWidth)
            RebuildRows();
        base.OnResize();
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        // A stretch host only hands the panel its real width here (visual nodes get no WM_SIZE),
        // so rows built for a stale width — e.g. the zero auto width of a Chromeless fill —
        // re-flow now and the host re-measures against them. The guard stops the host-layout
        // re-entry from rebuilding a second time.
        if (_reflowing || Width == _builtWidth)
            return;
        _reflowing = true;
        try
        {
            RebuildRows();
            PerformLayout();
            RequestHostLayout();
        }
        finally
        {
            _reflowing = false;
        }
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
        _builtWidth = Width;
        _syncs.Clear();
        foreach (var c in Children.ToArray())
            Remove(c);

        if (IsAxisVisible(ThemeAxis.Mode))
            Add(BuildModeRow());
        // No preset row: the application chooses its preset, so there is nothing to choose here.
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
                    v => v.ToString(CultureInfo.CurrentCulture),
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
            Layout = new StackLayout(Orientation.Horizontal, RowGap) { Align = StackAlign.Center },
            Surface = SurfaceLevel.None,
        };
    }

    private Label NewSectionLabel(string text)
    {
        return new Label
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
            FontWeight = ThemeManager.Current.FontWeightBold,
            Width = _labelWidth,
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
                Layout = new StackLayout(Orientation.Vertical, ThemeTokens.FormLabelGap) { Align = StackAlign.Stretch },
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

    private ToggleSwitch CreateToggle(Func<bool> getCurrent, Action<bool> setCurrent, List<Action> syncs)
    {
        var toggle = new ToggleSwitch { IsOn = getCurrent() };
        toggle.IsOnChanged += on =>
        {
            if (!_syncing)
                setCurrent(on);
        };
        syncs.Add(() => toggle.IsOn = getCurrent());
        return toggle;
    }

    private Panel BuildToggleRow(string label, Func<bool> getCurrent, Action<bool> setCurrent)
    {
        var row = NewRow();
        row.Add(NewSectionLabel(label));
        row.Add(CreateToggle(getCurrent, setCurrent, _syncs));
        return row;
    }

    private (Slider Slider, Label ValueLabel) CreateSliderPair(
        int min,
        int max,
        Func<int> getCurrent,
        Func<int, string> format,
        Action<int> setCurrent,
        List<Action> syncs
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
            VAlign = 1, // SliderStrip docks this Right in a DockLayout, which stretches it to the
            // full row height — without this it paints top-aligned above the slider's own centre.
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
        syncs.Add(() =>
        {
            int val = Math.Clamp(getCurrent(), min, max);
            slider.Value = val;
            valueLabel.Text = format(val);
        });
        return (slider, valueLabel);
    }

    /// <summary>A full-width [slider | value-label] strip — the label-less body of a slider row.</summary>
    private static Panel SliderStrip(Slider slider, Label valueLabel)
    {
        var dock = new DockLayout();
        dock.SetDockPosition(valueLabel, DockPosition.Right);
        dock.SetDockPosition(slider, DockPosition.Fill);
        var strip = new Panel
        {
            Layout = dock,
            Surface = SurfaceLevel.None,
            Height = 24,
        };
        strip.Add(valueLabel);
        strip.Add(slider);
        return strip;
    }

    private Panel CreateIntSliderEditor(
        int min,
        int max,
        Func<int> getCurrent,
        Func<int, string> format,
        Action<int> setCurrent,
        List<Action> syncs
    )
    {
        var (slider, valueLabel) = CreateSliderPair(min, max, getCurrent, format, setCurrent, syncs);
        return SliderStrip(slider, valueLabel);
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
        var (slider, valueLabel) = CreateSliderPair(min, max, getCurrent, format, setCurrent, _syncs);

        if (IsCompact)
        {
            // Stacked: label on top, then a full-width [slider | value] row.
            var col = new Panel
            {
                Layout = new StackLayout(Orientation.Vertical, ThemeTokens.FormLabelGap) { Align = StackAlign.Stretch },
                Surface = SurfaceLevel.None,
            };
            col.Add(NewInlineLabel(label));
            col.Add(SliderStrip(slider, valueLabel));
            return col;
        }

        var sectionLabel = NewSectionLabel(label);
        sectionLabel.Height = 24;
        sectionLabel.VAlign = 1; // docked Left in the DockLayout below — same full-row-height stretch as valueLabel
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

    private SegmentedControl CreateModeEditor(List<Action> syncs)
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
        syncs.Add(() => seg.SelectedIndex = (int)ThemeManager.Mode);
        return seg;
    }

    private Panel BuildModeRow() => SegmentedRow("Mode", CreateModeEditor(_syncs));

    // ── Background (Solid/Gradient) ──

    private SegmentedControl CreateBackgroundEditor(List<Action> syncs)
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
        syncs.Add(() => seg.SelectedIndex = (int)ThemeManager.BackgroundStyle);
        return seg;
    }

    private Panel BuildBackgroundRow() => SegmentedRow("Background", CreateBackgroundEditor(_syncs));

    /// <summary>
    /// Creates a standalone preset picker for applications that offer live appearance changes.
    /// Keep this settings panel alive while the picker is displayed. The standard panel continues
    /// to leave preset selection to the application.
    /// </summary>
    public SegmentedControl CreatePresetPicker()
    {
        var picker = NewSegmented();
        picker.Name = "Appearance";
        var choices = Enum.GetValues<ThemePreset>();
        foreach (var choice in choices)
            picker.AddItem(Presets.For(choice).Name);
        void Sync() => picker.SelectedIndex = Array.IndexOf(choices, ThemeManager.Preset);
        Sync();
        picker.SelectionChanged += index =>
        {
            if (!_syncing && (uint)index < (uint)choices.Length && choices[index] != ThemeManager.Preset)
                ThemeManager.SetPreset(choices[index]);
        };
        _externalSyncs.Add((picker, Sync));
        return picker;
    }

    // ── Accent Color (two-row swatch grid) ──

    /// <summary>
    /// The circular-swatch accent grid, wrapped to <paramref name="budget"/> pixels — or a single
    /// row when <paramref name="budget"/> is null (the standalone axis-editor shape).
    /// </summary>
    private static Panel CreateAccentGrid(int? budget, List<Action> syncs)
    {
        const int swatch = 24;
        const int gap = SwatchGridGap;
        int count = 0;
        foreach (var preset in Enum.GetValues<AccentPreset>())
            if (preset != AccentPreset.Default)
                count++;

        // Fit the swatch grid to the width available to the control so it wraps into as many rows as
        // needed instead of overflowing. Giving the grid an explicit size makes FlowLayout wrap at
        // that width.
        int maxCols = budget is { } b ? Math.Max(1, (b + gap) / (swatch + gap)) : count;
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
            grid.Add(
                new ThemeAccentSwatch(preset)
                {
                    IsActive = !ThemeManager.UsesWindowsAccent && preset == AccentColor.Resolve(ThemeManager.Accent),
                }
            );
        }
        syncs.Add(() =>
        {
            foreach (var c in grid.Children)
            {
                if (c is ThemeAccentSwatch s)
                    s.IsActive = !ThemeManager.UsesWindowsAccent && s.Preset == AccentColor.Resolve(ThemeManager.Accent);
            }
        });
        return grid;
    }

    private Panel BuildAccentRow()
    {
        // The wide layout reserves the label column; compact gets the full content width.
        int budget = IsCompact ? ContentWidth : ContentWidth - LabelWidth - RowGap;
        return LabeledRow("Accent Color", CreateAccentGrid(budget, _syncs));
    }

    // ── Discrete axis editors (Radius / Density) ──

    private Control CreateDiscreteEditor<TEnum>(
        ThemeAxis axis,
        Func<TEnum> getCurrent,
        Action<TEnum> setCurrent,
        List<Action> syncs
    )
        where TEnum : struct, Enum
    {
        if (ResolveEditor(axis) == AxisEditor.Segmented)
            return CreateDiscreteSegmented(getCurrent, setCurrent, syncs);
        var names = Enum.GetNames<TEnum>();
        var values = Enum.GetValues<TEnum>();
        return CreateIntSliderEditor(
            0,
            values.Length - 1,
            () => Math.Max(0, Array.IndexOf(values, getCurrent())),
            idx => names[idx],
            idx => setCurrent(values[idx]),
            syncs
        );
    }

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

    private SegmentedControl CreateDiscreteSegmented<TEnum>(Func<TEnum> getCurrent, Action<TEnum> setCurrent, List<Action> syncs)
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
        syncs.Add(() => seg.SelectedIndex = Math.Max(0, Array.IndexOf(values, getCurrent())));
        return seg;
    }

    private Panel BuildDiscreteSegmentedRow<TEnum>(string label, Func<TEnum> getCurrent, Action<TEnum> setCurrent)
        where TEnum : struct, Enum => SegmentedRow(label, CreateDiscreteSegmented(getCurrent, setCurrent, _syncs));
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
