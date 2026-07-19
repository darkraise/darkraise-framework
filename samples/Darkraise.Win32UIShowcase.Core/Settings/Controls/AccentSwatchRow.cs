namespace Darkraise.Win32UIShowcase.Settings.Controls;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Accent swatch row (spec §8.4 — no framework swatch-row control exists): five fixed accent
/// circles plus a custom swatch that opens a <see cref="Popover"/> hosting a
/// <see cref="ColorPicker"/>. Selection ring = 2px gap + 2px <c>Tokens.Primary</c> ring; the
/// row repaints on <see cref="ThemeManager.TokensChanged"/> so ring and shade track the live
/// theme (unsubscribed on dispose).
/// </summary>
public sealed class AccentSwatchRow : Panel
{
    private static readonly (AccentChoice Choice, AccentPreset Preset)[] Presets =
    [
        (AccentChoice.Teal, AccentPreset.Teal),
        (AccentChoice.Blue, AccentPreset.Blue),
        (AccentChoice.Violet, AccentPreset.Violet),
        (AccentChoice.Indigo, AccentPreset.Indigo),
        (AccentChoice.Cyan, AccentPreset.Cyan),
    ];

    private readonly List<Swatch> _swatches = [];
    private readonly Swatch _customSwatch;
    private readonly ColorPicker _picker;
    private readonly Popover _popover;
    private AccentChoice _selected = AccentChoice.Teal;
    private Color _customColor;

    public AccentSwatchRow()
    {
        Layout = new Darkraise.Win32UI.Layout.StackLayout(Orientation.Horizontal, 8) { Align = StackAlign.Center };

        foreach (var (choice, preset) in Presets)
        {
            var swatch = new Swatch(this, choice, preset);
            swatch.Click += () => SelectionRequested?.Invoke(swatch.Choice);
            _swatches.Add(swatch);
            Add(swatch);
        }

        _customSwatch = new Swatch(this, AccentChoice.Custom, preset: null);
        _swatches.Add(_customSwatch);
        Add(_customSwatch);

        _picker = new ColorPicker
        {
            Embedded = true,
            ShowTrigger = false,
            Value = new Color(225, 29, 72),
        };
        var apply = View.Button("Apply").Variant(ButtonVariant.Primary).Size(ButtonSize.Sm).Build();
        var body = View.VStack(_picker, apply).Gap(StackGap.Sm).Align(StackAlign.End).Build();

        // BottomEnd: the custom swatch is the row's right-most slot, so the popover must
        // open leftward — BottomStart hangs it past the window's right edge (observed live).
        _popover = new Popover
        {
            Target = _customSwatch,
            Content = body,
            Placement = PopoverPlacement.BottomEnd,
            AttachTriggerEvents = false,
        };
        apply.Click += () =>
        {
            _popover.IsOpen = false;
            CustomColorApplied?.Invoke(_picker.Value);
        };
        _customSwatch.Click += () =>
        {
            _picker.Value = _customColor;
            _popover.Toggle();
        };

        ThemeManager.TokensChanged += OnTokensChanged;
    }

    /// <summary>Raised when a preset circle is activated; the host writes it to the ViewModel.</summary>
    public event Action<AccentChoice>? SelectionRequested;

    /// <summary>Raised when the popover's Apply commits a picked color.</summary>
    public event Action<Color>? CustomColorApplied;

    public AccentChoice Selected
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;
            _selected = value;
            Invalidate();
        }
    }

    /// <summary>The color painted in the custom swatch once one has been applied.</summary>
    public Color CustomColor
    {
        get => _customColor;
        set
        {
            if (_customColor == value)
                return;
            _customColor = value;
            Invalidate();
        }
    }

    internal IReadOnlyList<Control> SwatchesForTests => _swatches;

    /// <summary>How many times the TokensChanged hook has fired — lets tests prove the
    /// unsubscribe in <see cref="OnDisposing"/> actually detaches it (a disposed control's
    /// Invalidate no-ops, so a leak is otherwise unobservable).</summary>
    internal int TokensChangedRepaintsForTests { get; private set; }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    private void OnTokensChanged()
    {
        TokensChangedRepaintsForTests++;
        Invalidate();
    }

    protected override void OnDisposing()
    {
        ThemeManager.TokensChanged -= OnTokensChanged;
        // The popover is not a tree child — release it (and the hosted picker) explicitly.
        _popover.Dispose();
        base.OnDisposing();
    }

    /// <summary>
    /// One circle. 30px square hosting a 22px disc so the selection ring (2px gap + 2px
    /// Primary) fits inside the bounds; the custom slot paints a dotted outline + plus glyph
    /// until a color is applied. Panel-based so the circular focus ring rides the box
    /// pipeline (a raw Control never applies its ComputeBoxStyle).
    /// </summary>
    private sealed class Swatch : Panel
    {
        private const int Slot = 30;
        private const float Disc = 22f;

        private readonly AccentSwatchRow _owner;
        private readonly AccentPreset? _preset;

        public Swatch(AccentSwatchRow owner, AccentChoice choice, AccentPreset? preset)
        {
            _owner = owner;
            _preset = preset;
            Choice = choice;
            Focusable = true;
            Cursor = CursorType.Hand;
        }

        public AccentChoice Choice { get; }

        protected override bool ActivatesOnEnter => true;
        protected override bool ActivatesOnSpace => true;

        protected override BoxStyle ComputeBoxStyle() =>
            new() { Radius = new CornerRadius(Slot / 2f), FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

        public override Size MeasureOverride(Size available) => new(Slot, Slot);

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            float cx = Width / 2f;
            float cy = Height / 2f;
            bool selected = _owner._selected == Choice;
            bool isCustom = _preset is null;

            // The custom slot reads as an affordance (dotted outline + plus) until it is the
            // active accent — only then does it paint the applied color as a disc.
            if (isCustom && !selected)
            {
                PaintDottedOutline(ctx, cx, cy);
                PaintPlus(ctx, cx, cy);
            }
            else
            {
                var fill = isCustom
                    ? _owner._customColor
                    : Darkraise.Win32UI.Theming.AccentColor.GetBaseColor(_preset!.Value, ThemeManager.Theme);
                if (IsHovered && !selected)
                    fill = ColorHelper.ShiftLightness(fill, 0.10f);
                ctx.FillEllipse(cx - Disc / 2f, cy - Disc / 2f, Disc, Disc, fill);
            }

            if (selected)
            {
                // 2px gap between disc edge and a 2px Primary ring.
                const float ringR = Disc / 2f + 3f;
                ctx.DrawEllipse(cx - ringR, cy - ringR, ringR * 2, ringR * 2, Tokens.Primary.Base, 2f);
            }
        }

        private void PaintDottedOutline(IDrawingContext ctx, float cx, float cy)
        {
            const float r = Disc / 2f;
            const int dots = 12;
            for (int i = 0; i < dots; i++)
            {
                double angle = Math.Tau * i / dots;
                float dx = cx + r * (float)Math.Cos(angle);
                float dy = cy + r * (float)Math.Sin(angle);
                ctx.FillEllipse(dx - 0.9f, dy - 0.9f, 1.8f, 1.8f, Tokens.ForegroundMuted);
            }
        }

        private void PaintPlus(IDrawingContext ctx, float cx, float cy)
        {
            var ink = Tokens.ForegroundMuted;
            ctx.DrawLine(cx - 4f, cy, cx + 4f, cy, ink, 1.4f);
            ctx.DrawLine(cx, cy - 4f, cx, cy + 4f, ink, 1.4f);
        }

        protected override void OnMouseEnter()
        {
            base.OnMouseEnter();
            Invalidate();
        }

        protected override void OnMouseLeave()
        {
            base.OnMouseLeave();
            Invalidate();
        }
    }
}
