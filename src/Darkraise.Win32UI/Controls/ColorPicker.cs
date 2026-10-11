namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A hex colour picker mirroring the web template's <c>&lt;ColorPicker&gt;</c>: a current-colour
/// swatch and an uppercase hex input on a control row, with a popover (or, when
/// <see cref="Embedded"/>, an inline panel) holding a saturation/value square, a hue strip, and a
/// preset grid. Hue/saturation/value are the authoritative state so dragging through black or grey
/// never loses the hue. <see cref="Value"/> changes raise <see cref="ValueChanged"/>.
/// </summary>
public class ColorPicker : Panel
{
    /// <summary>Default preset row — matches the web template's demo presets.</summary>
    [ThemeExempt("fixed reference swatch table — the presets are content offered for picking, not theme chrome")]
    public static readonly IReadOnlyList<Color> DefaultPresets =
    [
        new(0xEF, 0x44, 0x44), // red
        new(0xF5, 0x9E, 0x0B), // amber
        new(0x10, 0xB9, 0x81), // emerald
        new(0x3B, 0x82, 0xF6), // blue
        new(0x8B, 0x5C, 0xF6), // violet
        new(0xEC, 0x48, 0x99), // pink
        new(0x14, 0xB8, 0xA6), // teal
        new(0x00, 0x00, 0x00), // black
        new(0xFF, 0xFF, 0xFF), // white
    ];

    // Authoritative state: HSV (H 0-360, S/V 0-100) plus an alpha byte. Value is derived.
    private double _h;
    private double _s;
    private double _v;
    private byte _a = 255; // opaque unless ShowAlpha is on; keeps the default path byte-identical

    [ThemeExempt(
        "initial Value seed: the selected color is user data, not themed chrome; black matches the web template's default"
    )]
    private Color _value = new(0, 0, 0);

    private bool _built;
    private bool _pushing; // precautionary: suppress re-entry if a child setter ever raises back into us
    private bool _disabled;

    // Structural options — read once when the tree is built (set them at construction).
    private bool _embedded;
    private bool _showHexInput = true;
    private bool _showTrigger = true;
    private bool _showPresets = true;
    private bool _showArea = true;
    private bool _showAlpha;
    private string? _label;
    private IReadOnlyList<Color> _presets = DefaultPresets;

    // Children.
    private ColorSwatchButton? _swatch;
    private TextBox? _hexInput;
    private Button? _trigger;
    private ColorSpectrum? _spectrum;
    private HueSlider? _hueSlider;
    private AlphaSlider? _alphaSlider;
    private Panel? _presetGroup;
    private Label? _labelControl;
    private Popover? _popover;
    private readonly List<ColorSwatchButton> _presetItems = [];

    public ColorPicker()
    {
        Layout = new StackLayout(Orientation.Vertical, ThemeTokens.FormLabelGap) { Align = StackAlign.Stretch };
    }

    /// <summary>
    /// The selected colour. Opaque when <see cref="ShowAlpha"/> is off (any alpha on an assigned value is
    /// masked away on read); when it is on, the value carries the picked opacity in its alpha channel.
    /// Setting it re-syncs the picker surfaces. Assigning a translucent colour is order-independent with
    /// <see cref="ShowAlpha"/>: the alpha is retained internally and surfaces the moment alpha is enabled.
    /// </summary>
    public Color Value
    {
        get => ExposedValue;
        set => SetValue(value, raise: true);
    }

    // The externally visible colour: masked to opaque while ShowAlpha is off (so _a survives internally
    // without ever being exposed or painted), the stored colour verbatim while on.
    private Color ExposedValue => _showAlpha ? _value : _value.WithAlpha(255);

    /// <summary>
    /// The current colour as lowercase hex. Six-digit <c>#rrggbb</c> by default; when
    /// <see cref="ShowAlpha"/> is on this becomes the eight-digit CSS <c>#rrggbbaa</c> form (alpha last).
    /// </summary>
    public string Hex => _showAlpha ? ColorMath.ToHexRgba(_value) : ColorMath.ToHex(_value);

    /// <summary>Render the area + presets inline instead of inside a popover. Set before first layout.</summary>
    public bool Embedded
    {
        get => _embedded;
        set => _embedded = value;
    }

    /// <summary>Show the hex text input on the control row. Set before first layout.</summary>
    public bool ShowHexInput
    {
        get => _showHexInput;
        set => _showHexInput = value;
    }

    /// <summary>Show the chevron trigger button (popover mode only). Set before first layout.</summary>
    public bool ShowTrigger
    {
        get => _showTrigger;
        set => _showTrigger = value;
    }

    /// <summary>Show the preset swatch grid. Set before first layout.</summary>
    public bool ShowPresets
    {
        get => _showPresets;
        set => _showPresets = value;
    }

    /// <summary>Show the saturation/value square and hue strip. Set before first layout.</summary>
    public bool ShowArea
    {
        get => _showArea;
        set => _showArea = value;
    }

    /// <summary>
    /// Opt in to alpha (opacity) picking. Structural — set before first layout, like the other
    /// <c>Show*</c> flags. When on, an <see cref="AlphaSlider"/> joins the hue strip (only when
    /// <see cref="ShowArea"/> is also on — the hex input and swatch still carry alpha without it), the
    /// trigger swatch gains a transparency checkerboard, and — following the CSS convention —
    /// <see cref="Hex"/> and the hex input switch to the EIGHT-digit <c>#RRGGBBAA</c> form (alpha last);
    /// <see cref="Value"/> then carries the picked opacity in its alpha channel. Defaults to <c>false</c>,
    /// where the picker is byte-for-byte its original opaque self: six-digit <c>#RRGGBB</c> hex, an opaque
    /// <see cref="Value"/>, and no alpha surfaces. Enabling it is order-independent with <see cref="Value"/>
    /// — a translucent colour assigned before <c>ShowAlpha</c> keeps its alpha.
    /// </summary>
    public bool ShowAlpha
    {
        get => _showAlpha;
        set => _showAlpha = value;
    }

    /// <summary>Optional label rendered above the control row. Set before first layout.</summary>
    public string? Label
    {
        get => _label;
        set => _label = value;
    }

    /// <summary>Preset colours for the grid. Set before first layout.</summary>
    public IReadOnlyList<Color> Presets
    {
        get => _presets;
        set => _presets = value ?? DefaultPresets;
    }

    /// <summary>Raised whenever <see cref="Value"/> changes (drag, hex commit, preset, or set).</summary>
    public event Action<Color>? ValueChanged;

    /// <summary>
    /// Disable the whole picker: every interactive surface stops responding and the control dims to
    /// 60% opacity, mirroring the web template's <c>disabled</c> prop. Cascades to the built children.
    /// </summary>
    public bool Disabled
    {
        get => _disabled;
        set
        {
            if (_disabled == value)
                return;
            _disabled = value;
            ApplyDisabled();
        }
    }

    private void ApplyDisabled()
    {
        Opacity = _disabled ? 0.6f : 1f;
        bool enabled = !_disabled;
        if (_swatch is not null)
            _swatch.Enabled = enabled;
        if (_hexInput is not null)
            _hexInput.Enabled = enabled;
        if (_trigger is not null)
            _trigger.Enabled = enabled;
        if (_spectrum is not null)
            _spectrum.Enabled = enabled;
        if (_hueSlider is not null)
            _hueSlider.Enabled = enabled;
        if (_alphaSlider is not null)
            _alphaSlider.Enabled = enabled;
        foreach (var item in _presetItems)
            item.Enabled = enabled;
    }

    // ── Build (once, lazily, after object-initializer options are set) ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        EnsureBuilt();
    }

    protected override void OnDisposing()
    {
        // The popover and its content live outside Children, so DisposeTree never reaches them.
        _popover?.Dispose();
        base.OnDisposing();
    }

    private void EnsureBuilt()
    {
        if (_built)
            return;
        _built = true;

        if (!string.IsNullOrEmpty(_label))
        {
            _labelControl = new Label
            {
                Text = _label!,
                FontWeight = Tokens.FontWeightBold,
                TextColor = ThemeColor.Default,
            };
            Add(_labelControl);
        }

        bool hasBody = _showArea || _showPresets;
        Add(BuildControlRow(hasBody));

        if (hasBody)
        {
            var body = BuildBody(popover: !_embedded);
            if (_embedded)
            {
                Add(body);
            }
            else if (_swatch is not null)
            {
                _popover = new Popover
                {
                    Target = _swatch,
                    Content = body,
                    Placement = PopoverPlacement.BottomStart,
                    Offset = 4,
                };
                if (_trigger is not null)
                    _trigger.Click += () => _popover.Toggle();
            }
        }

        PushToChildren();
        ApplyDisabled();
    }

    private Control BuildControlRow(bool hasBody)
    {
        _swatch = new ColorSwatchButton
        {
            Diameter = 32,
            Radius = Tokens.RadiusMd,
            ShowCheckerboard = _showAlpha,
        };

        var dock = new DockLayout();
        var row = new Panel { Layout = dock, Height = Tokens.Cell };

        dock.SetDockPosition(_swatch, DockPosition.Left);
        row.Add(_swatch);

        if (_showTrigger && !_embedded && hasBody)
        {
            _trigger = new Button
            {
                Icon = IconKind.ChevronDown,
                IconSize = 16f,
                Variant = ButtonVariant.Outline,
                Width = 32,
                Height = 32,
            };
            dock.SetDockPosition(_trigger, DockPosition.Right);
            row.Add(_trigger);
        }

        if (_showHexInput)
        {
            _hexInput = new TextBox { Placeholder = _showAlpha ? "#000000ff" : "#000000" };
            _hexInput.Submitted += CommitHexInput;
            _hexInput.Cancelled += RevertHexInput;
            dock.SetDockPosition(_hexInput, DockPosition.Fill);
            row.Add(_hexInput);
        }

        return row;
    }

    private Control BuildBody(bool popover)
    {
        // w-72 popover (288) minus p-3 padding (12*2) ≈ 264 inner width; inline stretches to host.
        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, Tokens.SpacingMd) { Align = StackAlign.Stretch } };
        if (popover)
            body.Width = 264;

        if (_showArea)
        {
            _spectrum = new ColorSpectrum();
            _spectrum.Changed += OnSpectrumChanged;
            _hueSlider = new HueSlider();
            _hueSlider.Changed += OnHueChanged;

            var area = new Panel
            {
                Layout = new StackLayout(Orientation.Vertical, Tokens.SpacingSm) { Align = StackAlign.Stretch },
            };
            area.Add(_spectrum);
            area.Add(_hueSlider);
            if (_showAlpha)
            {
                _alphaSlider = new AlphaSlider();
                _alphaSlider.Changed += OnAlphaChanged;
                area.Add(_alphaSlider);
            }
            body.Add(area);
        }

        if (_showPresets)
        {
            _presetGroup = new Panel { Layout = new FlowLayout(Tokens.SpacingSm, Tokens.SpacingSm) };
            foreach (var preset in _presets)
            {
                var item = new ColorSwatchButton
                {
                    Diameter = 24,
                    Radius = Tokens.RadiusSm,
                    SwatchColor = preset,
                    BorderlessWhenInactive = true,
                };
                var captured = preset;
                item.Click += () => Value = captured;
                _presetItems.Add(item);
                _presetGroup.Add(item);
            }
            body.Add(_presetGroup);
        }

        return body;
    }

    // ── State plumbing ──

    private void SetValue(Color value, bool raise)
    {
        // Retain the incoming alpha internally REGARDLESS of ShowAlpha, so a translucent colour assigned
        // before ShowAlpha is enabled is not destroyed (initializer order is then irrelevant). The default-
        // off contract stays byte-identical because _a is only ever surfaced through ExposedValue, which
        // masks to opaque while off — and the event fires only when the EXPOSED colour actually changes.
        var oldExposed = ExposedValue;
        if (_value == value)
            return;
        _value = value;
        _a = value.A;
        SyncHsvFromValue();
        PushToChildren();
        if (raise && ExposedValue != oldExposed)
            ValueChanged?.Invoke(ExposedValue);
    }

    private void SyncHsvFromValue()
    {
        var hsv = ColorMath.RgbToHsv(_value);
        _s = hsv.S;
        _v = hsv.V;
        // Preserve hue through greys/black so the surfaces don't jump to red.
        if (hsv.S > 0 && hsv.V > 0)
            _h = hsv.H;
    }

    private void CommitHsv()
    {
        // HsvToRgb returns an OPAQUE colour; compose the alpha byte afterwards. While ShowAlpha is off the
        // composed alpha is masked away by ExposedValue, so the raised value stays opaque and byte-identical.
        var oldExposed = ExposedValue;
        var next = ColorMath.HsvToRgb(new Hsv(_h, _s, _v)).WithAlpha(_a);
        if (_value == next)
            return;
        _value = next;
        PushToChildren();
        if (ExposedValue != oldExposed)
            ValueChanged?.Invoke(ExposedValue);
    }

    private void OnSpectrumChanged()
    {
        if (_spectrum is null)
            return;
        _s = _spectrum.Saturation;
        _v = _spectrum.Value;
        CommitHsv();
    }

    private void OnHueChanged()
    {
        if (_hueSlider is null)
            return;
        _h = _hueSlider.Hue;
        CommitHsv();
    }

    private void OnAlphaChanged()
    {
        if (_alphaSlider is null)
            return;
        _a = _alphaSlider.Alpha;
        CommitHsv(); // an alpha-only change is still a Value change and raises ValueChanged
    }

    private void PushToChildren()
    {
        if (_pushing)
            return;
        _pushing = true;
        try
        {
            var exposed = ExposedValue;
            if (_swatch is not null)
                _swatch.SwatchColor = exposed;
            if (_spectrum is not null)
            {
                _spectrum.Hue = _h;
                _spectrum.Saturation = _s;
                _spectrum.Value = _v;
            }
            if (_hueSlider is not null)
                _hueSlider.Hue = _h;
            if (_alphaSlider is not null)
            {
                _alphaSlider.Hue = _h;
                _alphaSlider.Alpha = _a;
            }
            if (_hexInput is not null)
                _hexInput.Text = Hex.ToUpperInvariant();
            foreach (var item in _presetItems)
                item.Active = item.SwatchColor == exposed;
        }
        finally
        {
            _pushing = false;
        }
    }

    private void CommitHexInput()
    {
        if (_hexInput is null)
            return;
        var parsed = _showAlpha ? ColorMath.HexToColorRgba(_hexInput.Text) : ColorMath.HexToColor(_hexInput.Text);
        if (parsed is { } color)
            SetValue(color, raise: true);
        else
            RevertHexInput(); // restore the last valid value
    }

    private void RevertHexInput()
    {
        if (_hexInput is not null)
            _hexInput.Text = Hex.ToUpperInvariant();
    }

    public override Size MeasureOverride(Size available)
    {
        EnsureBuilt();
        return base.MeasureOverride(available);
    }

    // ── Theme change ──

    /// <summary>
    /// <see cref="ColorSwatchButton.Radius"/> has no token knowledge of its own and is snapshotted
    /// once from <see cref="Control.Tokens"/> at construction (the trigger swatch and each preset
    /// item), so a live Radius-axis switch must re-push the current tokens here. Explicitly drives
    /// each child's own <see cref="Control.OnThemeChanged"/> rather than relying solely on the
    /// ambient tree walk, since preset items built for the popover live in <see cref="Popover.Content"/>
    /// — outside this control's own <see cref="ContainerControl.Children"/> — and are only reached by
    /// that walk once the popover has its own handle.
    /// </summary>
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        if (_swatch is not null)
        {
            _swatch.Radius = Tokens.RadiusMd;
            _swatch.OnThemeChanged();
        }
        foreach (var item in _presetItems)
        {
            item.Radius = Tokens.RadiusSm;
            item.OnThemeChanged();
        }
    }

    // ── Test seams ──

    internal double HueForTests => _h;
    internal double SaturationForTests => _s;
    internal double ValueChannelForTests => _v;
    internal int AlphaForTests => _a;
    internal ColorSwatchButton? SwatchForTests => _swatch;
    internal AlphaSlider? AlphaSliderForTests => _alphaSlider;
    internal IReadOnlyList<ColorSwatchButton> PresetItemsForTests => _presetItems;

    internal void EnsureBuiltForTests() => EnsureBuilt();

    internal void DragSpectrumForTests(double saturation, double value)
    {
        EnsureBuilt();
        _spectrum!.Saturation = saturation;
        _spectrum!.Value = value;
        OnSpectrumChanged();
    }

    internal void DragHueForTests(double hue)
    {
        EnsureBuilt();
        _hueSlider!.Hue = hue;
        OnHueChanged();
    }

    internal void DragAlphaForTests(byte alpha)
    {
        EnsureBuilt();
        _alphaSlider!.Alpha = alpha;
        OnAlphaChanged();
    }

    internal void CommitHexForTests(string hex)
    {
        EnsureBuilt();
        _hexInput!.Text = hex;
        CommitHexInput();
    }
}
