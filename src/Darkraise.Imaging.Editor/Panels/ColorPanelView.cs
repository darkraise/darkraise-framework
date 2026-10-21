using System.ComponentModel;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Projects <see cref="ColorPanelViewModel"/> onto the Color panel (FR-UI-17): the foreground/
/// background wells, the HSV square and hue strip, left untouched beyond their
/// <see cref="ColorSquareControl.State"/>/<see cref="HueStripControl.State"/> assignment, an alpha
/// slider, RGB and HSL number rows, a hex field, and the recent-colours strip. Every control is a
/// projection of the SAME <see cref="ColorState"/> — <see cref="ColorPanelViewModel.Active"/> — so no
/// control here converts a colour itself; each just calls the one <see cref="ColorState"/> setter that
/// already owns that conversion.
/// </summary>
public static class ColorPanelView
{
    private const string HexBoxName = "hex";
    private const string SwapButtonName = "swap";
    private const string AlphaSliderName = "alpha";
    private const string RNumberName = "r";
    private const string GNumberName = "g";
    private const string BNumberName = "b";
    private const string HNumberName = "h";
    private const string SNumberName = "s";
    private const string LNumberName = "l";

    /// <summary>
    /// Builds the panel, adds it to <paramref name="host"/>, and keeps it in sync with
    /// <paramref name="model"/> until the returned handle is disposed.
    /// </summary>
    public static IDisposable Attach(Panel host, ColorPanelViewModel model)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(model);
        return new Attachment(host, model);
    }

    internal static string HexTextForTest(Panel host) => Find<TextBox>(host, HexBoxName)?.Text ?? "";

    /// <summary>
    /// Takes the attachment, not the host: setting the field's text alone cannot exercise the
    /// commit — <see cref="TextBox.Submitted"/> can only be raised by a live native EDIT's Enter
    /// keypress or by Darkraise.Win32UI's own <c>RaiseSubmittedForTest</c>, an internal seam granted
    /// only to that assembly's test project, unreachable from here (mirrors
    /// <see cref="HistoryPanelView.ActivateForTest"/>'s identical cast-through-the-handle shape for
    /// the same reason).
    /// </summary>
    internal static void SetHexForTest(IDisposable attachment, string hex) => ((Attachment)attachment).SetHexForTest(hex);

    internal static Control? ControlForTest(Panel host, string name) => Find<Control>(host, name);

    internal static Button ButtonForTest(Panel host, string name) => Find<Button>(host, name)!;

    internal static ControlRow RowForTest(Panel host, string label) => Find<ControlRow>(host, "row:" + label)!;

    internal static void SwapForTest(Panel host) => Find<Button>(host, SwapButtonName)?.Command?.Execute(null);

    internal static void SetAlphaForTest(Panel host, double value)
    {
        if (Find<Slider>(host, AlphaSliderName) is { } slider)
            slider.Value = value;
    }

    internal static void SetRgbForTest(Panel host, byte r, byte g, byte b)
    {
        if (Find<NumberInput>(host, RNumberName) is { } rNum)
            rNum.Value = r;
        if (Find<NumberInput>(host, GNumberName) is { } gNum)
            gNum.Value = g;
        if (Find<NumberInput>(host, BNumberName) is { } bNum)
            bNum.Value = b;
    }

    /// <summary>
    /// Writes L before S before H: at L=0 (or 1) the HSL model has no saturation, so writing S while
    /// L still reads 0 from the model — the same degenerate edge <see cref="ColorState.SetFromRgb"/>
    /// guards against for black — would silently collapse back to grey once L caught up. Moving L off
    /// the degenerate value first is what lets a caller's intended S actually stick.
    /// </summary>
    internal static void SetHslForTest(Panel host, double h, double s, double l)
    {
        if (Find<NumberInput>(host, LNumberName) is { } lNum)
            lNum.Value = l;
        if (Find<NumberInput>(host, SNumberName) is { } sNum)
            sNum.Value = s;
        if (Find<NumberInput>(host, HNumberName) is { } hNum)
            hNum.Value = h;
    }

    internal static double HNumberValueForTest(Panel host) => Find<NumberInput>(host, HNumberName)?.Value ?? double.NaN;

    internal static double SNumberValueForTest(Panel host) => Find<NumberInput>(host, SNumberName)?.Value ?? double.NaN;

    internal static double LNumberValueForTest(Panel host) => Find<NumberInput>(host, LNumberName)?.Value ?? double.NaN;

    /// <summary>How many times the model-&gt;view push has run — see the doc on the property this
    /// forwards to for what it proves.</summary>
    internal static int RefreshCountForTest(IDisposable attachment) => ((Attachment)attachment).RefreshCountForTest;

    private static T? Find<T>(Panel host, string name)
        where T : Control
    {
        foreach (var child in host.Children)
            if (Find<T>(child, name) is { } found)
                return found;
        return null;
    }

    private static T? Find<T>(Control control, string name)
        where T : Control
    {
        if (control is T typed && control.Name == name)
            return typed;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
                if (Find<T>(child, name) is { } found)
                    return found;
        return null;
    }

    private sealed class Attachment : IDisposable
    {
        private readonly Panel _host;
        private readonly ColorPanelViewModel _model;
        private readonly StackPanel _root;

        private readonly ColorSquareControl _square;
        private readonly HueStripControl _strip;

        private readonly ColorSwatchButton _fgSwatch;
        private readonly ColorSwatchButton _bgSwatch;

        private readonly Slider _alphaSlider;
        private readonly NumberInput _rNum;
        private readonly NumberInput _gNum;
        private readonly NumberInput _bNum;
        private readonly NumberInput _hNum;
        private readonly NumberInput _sNum;
        private readonly NumberInput _lNum;
        private readonly TextBox _hexBox;
        private readonly ColorSwatchButton[] _recentSwatches;
        private readonly List<Tooltip> _tooltips = [];

        private readonly Action<double> _onRChanged;
        private readonly Action<double> _onGChanged;
        private readonly Action<double> _onBChanged;
        private readonly Action<double> _onHChanged;
        private readonly Action<double> _onSChanged;
        private readonly Action<double> _onLChanged;
        private readonly Action<double> _onAlphaChanged;
        private readonly Action _onFgClick;
        private readonly Action _onBgClick;
        private readonly Action[] _onRecentClicked;
        private readonly PropertyChangedEventHandler _onForegroundChanged;
        private readonly PropertyChangedEventHandler _onBackgroundChanged;
        private readonly PropertyChangedEventHandler _onActiveStateChanged;
        private readonly PropertyChangedEventHandler _onModelChanged;

        private ColorState? _active;
        private bool _disposed;

        public Attachment(Panel host, ColorPanelViewModel model)
        {
            _host = host;
            _model = model;

            // ── Controls, built before any delegate closes over them ──────────
            _fgSwatch = new ColorSwatchButton
            {
                Name = "foregroundWell",
                Width = EditorMetrics.ColorWell,
                Height = EditorMetrics.ColorWell,
            };
            _bgSwatch = new ColorSwatchButton { Name = "backgroundWell" };
            // Small icon buttons beside the wells (v0.32, §3.3): two words took a third of the column.
            var swapButton = new Button
            {
                Name = SwapButtonName,
                Icon = IconKind.ArrowLeftRight,
                Variant = ButtonVariant.Ghost,
                Size = ButtonSize.Sm,
                Command = new RelayCommand(_model.Swap),
            };
            var resetButton = new Button
            {
                Name = "reset",
                Icon = IconKind.RotateCcw,
                Variant = ButtonVariant.Ghost,
                Size = ButtonSize.Sm,
                Command = new RelayCommand(_model.ResetToDefaults),
            };
            _tooltips.Add(new Tooltip { Target = swapButton, Text = "Swap colors (X)" });
            _tooltips.Add(new Tooltip { Target = resetButton, Text = "Default colors (D)" });
            var wellsHost = new Panel { Width = EditorMetrics.ColorWells, Height = EditorMetrics.ColorWells };
            wellsHost.Add(_bgSwatch);
            wellsHost.Add(_fgSwatch);
            var wellsRow = new Inline { Gap = StackGap.Md };
            wellsRow.Add(wellsHost);
            wellsRow.Add(swapButton);
            wellsRow.Add(resetButton);

            _square = new ColorSquareControl { Width = EditorMetrics.ColorSquare, Height = EditorMetrics.ColorSquare };
            _strip = new HueStripControl { Width = EditorMetrics.HueStripWidth, Height = EditorMetrics.ColorSquare };
            var pickerRow = new Inline { Gap = StackGap.Sm };
            pickerRow.Add(_square);
            pickerRow.Add(_strip);

            _alphaSlider = new Slider
            {
                Name = AlphaSliderName,
                Min = 0,
                Max = 255,
                Step = 1,
            };
            var alphaRow = ControlRow.ForSlider("Alpha", _alphaSlider, ValueFormat.Plain);

            _rNum = NewByteField(RNumberName);
            _gNum = NewByteField(GNumberName);
            _bNum = NewByteField(BNumberName);
            var rgbRow = new Inline { Gap = StackGap.Sm };
            rgbRow.Add(LabeledField("R", _rNum));
            rgbRow.Add(LabeledField("G", _gNum));
            rgbRow.Add(LabeledField("B", _bNum));

            _hNum = NewField(HNumberName, 0, 360);
            _sNum = NewField(SNumberName, 0, 100);
            _lNum = NewField(LNumberName, 0, 100);
            var hslRow = new Inline { Gap = StackGap.Sm };
            hslRow.Add(LabeledField("H", _hNum));
            hslRow.Add(LabeledField("S", _sNum));
            hslRow.Add(LabeledField("L", _lNum));

            _hexBox = new TextBox { Name = HexBoxName, Width = EditorMetrics.HexFieldWidth };
            var hexGroup = LabeledField("Hex", _hexBox);

            _recentSwatches = new ColorSwatchButton[ColorPanelViewModel.RecentCapacity];
            var recentsRow = new Inline { Gap = StackGap.Xs };
            for (int i = 0; i < _recentSwatches.Length; i++)
            {
                var swatch = new ColorSwatchButton { Name = $"recent{i}", Diameter = EditorMetrics.RecentSwatch };
                _recentSwatches[i] = swatch;
                recentsRow.Add(swatch);
            }

            _root = new StackPanel { Gap = StackGap.Sm };
            _root.Add(wellsRow);
            _root.Add(pickerRow);
            _root.Add(alphaRow);
            _root.Add(rgbRow);
            _root.Add(hslRow);
            _root.Add(hexGroup);
            _root.Add(recentsRow);

            // ── Delegates, now safe to close over the controls above ──────────
            _onRChanged = v =>
            {
                var c = Active.Rgba;
                Active.SetFromRgb(ToByte(v), c.G, c.B, c.A);
            };
            _onGChanged = v =>
            {
                var c = Active.Rgba;
                Active.SetFromRgb(c.R, ToByte(v), c.B, c.A);
            };
            _onBChanged = v =>
            {
                var c = Active.Rgba;
                Active.SetFromRgb(c.R, c.G, ToByte(v), c.A);
            };
            _onHChanged = v =>
            {
                var (_, s, l) = Active.Hsl;
                Active.SetFromHsl(v, s, l);
            };
            _onSChanged = v =>
            {
                var (h, _, l) = Active.Hsl;
                Active.SetFromHsl(h, v / 100.0, l);
            };
            _onLChanged = v =>
            {
                var (h, s, _) = Active.Hsl;
                Active.SetFromHsl(h, s, v / 100.0);
            };
            _onAlphaChanged = v => Active.SetAlpha(ToByte(v));
            _onFgClick = () => _model.ActiveWell = ColorWell.Foreground;
            _onBgClick = () => _model.ActiveWell = ColorWell.Background;
            _onForegroundChanged = (_, _) => _fgSwatch.SwatchColor = _model.Foreground.ToColor();
            _onBackgroundChanged = (_, _) => _bgSwatch.SwatchColor = _model.Background.ToColor();
            // ColorState.RaiseAll fires H/S/V/A/Rgba/Hex/Hsl together for every mutation, no
            // matter which setter caused it — Rgba is always among them, so
            // reacting only to it runs exactly one refresh per model edit instead of one per name.
            _onActiveStateChanged = (_, e) =>
            {
                if (e.PropertyName == nameof(ColorState.Rgba))
                    RefreshAllFromActive();
            };
            _onModelChanged = OnModelPropertyChanged;

            _onRecentClicked = new Action[_recentSwatches.Length];
            for (int i = 0; i < _recentSwatches.Length; i++)
            {
                var index = i;
                _onRecentClicked[i] = () =>
                {
                    if (index < _model.Recent.Count)
                        _model.ApplySample(_model.Recent[index]);
                };
            }

            // ── Wiring ──────────────────────────────────────────────────────
            _fgSwatch.Click += _onFgClick;
            _bgSwatch.Click += _onBgClick;
            _alphaSlider.ValueChanged += _onAlphaChanged;
            _rNum.ValueChanged += _onRChanged;
            _gNum.ValueChanged += _onGChanged;
            _bNum.ValueChanged += _onBChanged;
            _hNum.ValueChanged += _onHChanged;
            _sNum.ValueChanged += _onSChanged;
            _lNum.ValueChanged += _onLChanged;
            _hexBox.Submitted += CommitHex;
            _hexBox.FocusLost += CommitHex;
            for (int i = 0; i < _recentSwatches.Length; i++)
                _recentSwatches[i].Click += _onRecentClicked[i];

            _model.PropertyChanged += _onModelChanged;
            _model.Foreground.PropertyChanged += _onForegroundChanged;
            _model.Background.PropertyChanged += _onBackgroundChanged;

            _host.Add(_root);
            RebindActive();
            RefreshRecents();
        }

        private ColorState Active => _active!;

        /// <summary>How many times <see cref="RefreshAllFromActive"/> has pushed model values into
        /// the controls — one per model mutation is correct; more means the active-state handler is
        /// reacting to more than one of the names <see cref="ColorState.RaiseAll"/> raises together.</summary>
        internal int RefreshCountForTest { get; private set; }

        internal void SetHexForTest(string hex)
        {
            _hexBox.Text = hex;
            CommitHex();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _model.PropertyChanged -= _onModelChanged;
            _model.Foreground.PropertyChanged -= _onForegroundChanged;
            _model.Background.PropertyChanged -= _onBackgroundChanged;
            _active!.PropertyChanged -= _onActiveStateChanged;

            DetachNumeric();
            _hexBox.Submitted -= CommitHex;
            _hexBox.FocusLost -= CommitHex;
            _fgSwatch.Click -= _onFgClick;
            _bgSwatch.Click -= _onBgClick;
            for (int i = 0; i < _recentSwatches.Length; i++)
                _recentSwatches[i].Click -= _onRecentClicked[i];

            // _square/_strip's own ColorState subscription is released by Panel.Remove's cascade
            // disposal (ContainerControl.Remove -> DisposeTree -> ColorSquareControl.OnDisposing),
            // the same cascade LayersPanelView/HistoryPanelView already rely on for their own child
            // control's internal resources — nothing further to do for them here.
            _host.Remove(_root);
        }

        private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ColorPanelViewModel.Active))
                RebindActive();
            else if (e.PropertyName == nameof(ColorPanelViewModel.Recent))
                RefreshRecents();
        }

        /// <summary>
        /// Called at construction and every time <see cref="ColorPanelViewModel.ActiveWell"/> flips —
        /// the well switch is the one place the <see cref="ColorState"/> instance every other control
        /// reads/writes actually changes identity, so the square/strip's <c>State</c> and this view's
        /// own subscription both have to move with it.
        /// </summary>
        private void RebindActive()
        {
            if (_active is not null)
                _active.PropertyChanged -= _onActiveStateChanged;
            _active = _model.Active;
            _active.PropertyChanged += _onActiveStateChanged;
            _square.State = _active;
            _strip.State = _active;
            _fgSwatch.Active = _model.ActiveWell == ColorWell.Foreground;
            _bgSwatch.Active = !_fgSwatch.Active;
            _fgSwatch.SwatchColor = _model.Foreground.ToColor();
            _bgSwatch.SwatchColor = _model.Background.ToColor();
            RefreshAllFromActive();
        }

        /// <summary>
        /// Pushes every field from <see cref="Active"/> into its control. RGB and HSL are both
        /// projections of the SAME model, so pushing a genuinely new HSL value (after an RGB edit,
        /// say) legitimately differs from what the H/S/L fields currently show and would otherwise
        /// fire their own <c>ValueChanged</c> straight back into <see cref="ColorState.SetFromHsl"/> —
        /// an unwanted second write that round-trips the colour through an extra HSL-&gt;RGB-&gt;HSV
        /// hop and risks drifting it by rounding error on every edit. Detaching the six numeric
        /// handlers around this push (never left detached: the <c>finally</c> always reattaches, even
        /// if a setter above throws) is what stops that — a value-equality guard alone can't, because
        /// the pushed value here is not a stale echo of what the control already holds, it is a real,
        /// different number the model just derived.
        /// </summary>
        private void RefreshAllFromActive()
        {
            RefreshCountForTest++;
            var state = Active;
            var rgba = state.Rgba;
            var (h, s, l) = state.Hsl;

            DetachNumeric();
            try
            {
                _rNum.Value = rgba.R;
                _gNum.Value = rgba.G;
                _bNum.Value = rgba.B;
                _hNum.Value = h;
                _sNum.Value = s * 100;
                _lNum.Value = l * 100;
                _alphaSlider.Value = state.A;
            }
            finally
            {
                AttachNumeric();
            }

            _hexBox.Text = state.Hex;
        }

        private void DetachNumeric()
        {
            _rNum.ValueChanged -= _onRChanged;
            _gNum.ValueChanged -= _onGChanged;
            _bNum.ValueChanged -= _onBChanged;
            _hNum.ValueChanged -= _onHChanged;
            _sNum.ValueChanged -= _onSChanged;
            _lNum.ValueChanged -= _onLChanged;
            _alphaSlider.ValueChanged -= _onAlphaChanged;
        }

        private void AttachNumeric()
        {
            _rNum.ValueChanged += _onRChanged;
            _gNum.ValueChanged += _onGChanged;
            _bNum.ValueChanged += _onBChanged;
            _hNum.ValueChanged += _onHChanged;
            _sNum.ValueChanged += _onSChanged;
            _lNum.ValueChanged += _onLChanged;
            _alphaSlider.ValueChanged += _onAlphaChanged;
        }

        private void RefreshRecents()
        {
            for (int i = 0; i < _recentSwatches.Length; i++)
            {
                var swatch = _recentSwatches[i];
                if (i < _model.Recent.Count)
                {
                    var c = _model.Recent[i];
                    swatch.SwatchColor = new Color(c.R, c.G, c.B, c.A);
                    swatch.Visible = true;
                }
                else
                {
                    swatch.Visible = false;
                }
            }
        }

        private void CommitHex()
        {
            if (!Active.SetFromHex(_hexBox.Text))
                _hexBox.Text = Active.Hex;
        }

        private static NumberInput NewByteField(string name) => NewField(name, 0, 255);

        private static NumberInput NewField(string name, double min, double max) =>
            new()
            {
                Name = name,
                Min = min,
                Max = max,
                Step1 = 1,
                // Stepperless and narrow, so three fields and their letters fit the column on one row.
                ShowStepper = false,
                Width = EditorMetrics.ChannelFieldWidth,
            };

        /// <summary>The label to the left of its field, on one row (v0.32, D72).</summary>
        private static Inline LabeledField(string label, Control control)
        {
            var group = new Inline { Gap = StackGap.Xs };
            group.Add(
                new Label
                {
                    Text = label,
                    FontSizeKind = FontSize.Sm,
                    TextColor = ThemeColor.Muted,
                }
            );
            group.Add(control);
            return group;
        }

        private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
    }
}
