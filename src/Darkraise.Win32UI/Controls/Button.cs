namespace Darkraise.Win32UI.Controls;

using System.Windows.Input;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class Button : Control, IFrameTickable
{
    public Button()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    // actions.md: "Space activates on key-up, Enter on key-down" — exactly the base contract.
    // Suppressed while IsBusy (modals.md: "both buttons ignore input" during a confirm in flight).
    protected override bool ActivatesOnEnter => !_isBusy;
    protected override bool ActivatesOnSpace => !_isBusy;

    private string _text = "";
    private (float W, float H) _textSize;
    private (string Text, float FontSize, string Family)? _measuredFor;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    private ButtonVariant _variant = ButtonVariant.Secondary;

    public ButtonVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            InvalidateBoxStyle(animate: false); // the variant selects the cached rest fill/border
        }
    }
    public ICommand? Command { get; set; }
    public object? CommandParameter { get; set; }

    private ButtonSize _size = ButtonSize.Md;

    /// <summary>
    /// The size ramp step (actions.md §Button "Variants &amp; sizes"). Default <see cref="ButtonSize.Md"/>
    /// reproduces the pre-ramp Button exactly. Drives height, horizontal padding, and label font size —
    /// resolved once in <see cref="SizeMetrics"/> and read by both <see cref="MeasureOverride"/> and
    /// <see cref="OnPaintContent"/> so the two never disagree (the DWrite measure-vs-paint rule).
    /// </summary>
    public ButtonSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Whether the button fills the cross axis of a stretching parent (a vertical
    /// <see cref="Layout.StackLayout"/> under <see cref="Layout.StackAlign.Stretch"/>). Default
    /// <c>false</c>, so a button shrink-wraps to its own measured content and start-aligns beside
    /// stretching siblings. Set <c>true</c> to make it span the full cross extent instead. Wired to
    /// the <see cref="Control.StretchesCrossAxis"/> layout seam; an explicit <see cref="Control.Width"/>
    /// wins regardless.
    /// </summary>
    public bool FullWidth { get; set; }

    /// <summary>
    /// A caption wider than the button ends with an ellipsis inside it instead of running past both edges.
    /// Defaults to false.
    /// </summary>
    public bool TrimText { get; set; }

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    /// <inheritdoc />
    protected internal override bool StretchesCrossAxis => FullWidth;

    /// <summary>
    /// Per-size (height, horizontal padding, label font size) — the ONE lookup <see cref="MeasureOverride"/>
    /// and <see cref="OnPaintContent"/> both read, so measure and paint can never resolve different font
    /// sizes for the same <see cref="Size"/>.
    /// </summary>
    private (int Height, int PadX, float FontSize) SizeMetrics() =>
        Size switch
        {
            ButtonSize.Sm => (Tokens.CellSm, Tokens.ButtonPaddingXSm, Tokens.FontSizeSmall),
            ButtonSize.Lg => (Tokens.CellLg, Tokens.ButtonPaddingXLg, Tokens.FontSizeEmphasis),
            _ => (Tokens.Cell, Tokens.ButtonPaddingX, Tokens.FontSizeBody),
        };

    public enum IconPlacement
    {
        Leading,
        Trailing,

        /// <summary>Icon centred above the label, both centred in the button. For tile-shaped
        /// buttons in a grid, where a leading icon would push the label out of a narrow cell.</summary>
        Above,
    }

    private IconKind? _icon;
    private IconPlacement _iconPosition = IconPlacement.Leading;
    private float _iconSize = 16f;
    private CustomIconPainter? _customIcon;

    /// <summary>Optional icon rendered inside the button, beside the text.</summary>
    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            Invalidate();
            RequestHostLayout(); // the icon contributes to the measured width (and icon-only squares)
        }
    }

    /// <summary>Whether the icon sits before (Leading), after (Trailing) or above (Above) the text.</summary>
    public IconPlacement IconPosition
    {
        get => _iconPosition;
        set
        {
            if (_iconPosition == value)
                return;
            _iconPosition = value;
            Invalidate();
        }
    }

    /// <summary>Icon edge length in pixels.</summary>
    public float IconSize
    {
        get => _iconSize;
        set
        {
            if (_iconSize == value)
                return;
            _iconSize = value;
            Invalidate();
            RequestHostLayout(); // measured width reserves the icon edge length
        }
    }

    private Color? _iconColor;

    /// <summary>
    /// Paints the glyph in this colour instead of the button's foreground. Null (the default) keeps
    /// the variant's own foreground, so nothing changes for a button that does not ask.
    /// <para>Applies to <see cref="CustomIcon"/> and <see cref="Icon"/> alike — a caller colouring a
    /// glyph means the glyph, whichever of the two is drawing it — and never to the label, which
    /// stays on the variant's contrast ladder. The counterpart of <c>Icon.ColorOverride</c> for chrome
    /// that carries its subject's own hue: a class, a status, a swatch.</para>
    /// </summary>
    public Color? IconColor
    {
        get => _iconColor;
        set
        {
            if (_iconColor == value)
                return;
            _iconColor = value;
            Invalidate();
        }
    }

    private ThemeColor? _textColor;

    /// <summary>
    /// Paints the label in this theme colour instead of the variant's foreground, resolved at paint so it
    /// follows theme and accent changes. Null (the default) keeps the variant's own foreground.
    /// <para>Meant for variants that rest transparent (Ghost, Outline), such as a count that reads as a
    /// link; on a filled variant it can leave the label off the fill's contrast ladder. The icon keeps the
    /// variant's foreground; <see cref="IconColor"/> colours it.</para>
    /// </summary>
    public ThemeColor? TextColor
    {
        get => _textColor;
        set
        {
            if (_textColor == value)
                return;
            _textColor = value;
            Invalidate();
        }
    }

    /// <summary>Paints the icon slot in place of <see cref="Icon"/>; wins over it when both are set.</summary>
    public CustomIconPainter? CustomIcon
    {
        get => _customIcon;
        set
        {
            if (ReferenceEquals(_customIcon, value))
                return;
            _customIcon = value;
            Invalidate();
            RequestHostLayout(); // takes the icon's place in the measured width (and icon-only squares)
        }
    }

    private bool _showsChevron;

    /// <summary>
    /// Draws a small ▾ that says the button opens a menu: right of the icon when the icon sits above the
    /// label or the button is icon-only, otherwise at the end of the row, after the label. It takes the
    /// icon's colour and has no hit area of its own: a click anywhere on the button is the button's.
    /// It widens the measured button by its own width, so an icon-only button with it is no longer square.
    /// Default false.
    /// </summary>
    public bool ShowsChevron
    {
        get => _showsChevron;
        set
        {
            if (_showsChevron == value)
                return;
            _showsChevron = value;
            Invalidate();
            RequestHostLayout(); // the chevron widens the measured button
        }
    }

    private int? _labelFontWeight;

    /// <summary>
    /// The label's font weight. Null (the default) keeps the bold label buttons always had; 400 gives a
    /// regular one. Paint and measure both use it, so a regular label measures as narrow as it paints.
    /// </summary>
    public int? LabelFontWeight
    {
        get => _labelFontWeight;
        set
        {
            if (_labelFontWeight == value)
                return;
            _labelFontWeight = value;
            _measuredFor = null; // the cached label size was measured at the old weight
            Invalidate();
            RequestHostLayout(); // the weight changes the measured label width
        }
    }

    private bool HasIcon => _customIcon is not null || Icon.HasValue;

    /// <summary>The weight paint and measure both hand the renderer: <see cref="LabelFontWeight"/>, else bold.</summary>
    private int LabelWeight => _labelFontWeight ?? Tokens.FontWeightBold;

    // The ▾ is a filled triangle this wide and half as tall.
    private const float ChevronWidth = 8f;

    /// <summary>The width the ▾ adds to its row: its gap from what precedes it plus its own width; 0 without it.</summary>
    private float ChevronAdvance => _showsChevron ? Tokens.SpacingXs + ChevronWidth : 0f;

    private static void PaintChevron(IDrawingContext ctx, float x, float centreY, Color color)
    {
        float height = ChevronWidth / 2f;
        float top = MathF.Round(centreY - (height / 2f));
        using var path = ctx.CreatePath();
        path.MoveTo(x, top);
        path.LineTo(x + ChevronWidth, top);
        path.LineTo(x + (ChevronWidth / 2f), top + height);
        path.CloseFigure();
        ctx.FillPath(path, color);
    }

    private bool IsIconOnly => HasIcon && string.IsNullOrEmpty(Text);

    private bool _isBusy;
    private readonly BusySpinner _busySpinner = new();

    /// <summary>
    /// modals.md's Confirm-button busy state (AlertDialog): paints a 16px on-color spinner in place
    /// of the label — <see cref="Text"/> stays set so <see cref="MeasureOverride"/> keeps resolving
    /// the SAME width it always did (the "pre-measured, held" width falls out of not touching Text
    /// at all, rather than needing a separate pin) — and makes the button ignore its own clicks and
    /// Enter/Space activation. <see cref="Control.Enabled"/> is left untouched so the button does
    /// NOT dim to <see cref="Theming.ThemeTokens.DisabledOpacity"/> — busy is a distinct state from
    /// disabled.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            if (value)
                BusySpinner.Start(this);
            else
                BusySpinner.Stop(this);
            Invalidate();
        }
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        // Visual-node controls have no HWND to trigger registration earlier — lazily register the
        // first time OwnerWindow/FrameScheduler become available, mirroring Spinner's own hook.
        if (_isBusy)
            BusySpinner.Start(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        TickHold(deltaMs);
        _busySpinner.OnFrameTick(deltaMs);
        Invalidate();
    }

    protected override void OnDisposing()
    {
        BusySpinner.Stop(this);
        EndHold();
        base.OnDisposing();
    }

    /// <summary>
    /// Custom color set override. When set, uses these colors instead of theme tokens
    /// for the button background/foreground. Useful for showing specific colors (e.g., accent previews).
    /// </summary>
    private Theming.ColorSet? _customColors;
    public Theming.ColorSet? CustomColors
    {
        get => _customColors;
        set
        {
            _customColors = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    private ButtonGroupPosition _groupPosition = ButtonGroupPosition.None;

    /// <summary>
    /// Set by the owning <see cref="ButtonGroup"/> to this segment's place in the fused row (Task
    /// 7.1, A-17) — maps to the per-corner radius in <see cref="ComputeBoxStyle"/> and the
    /// border-pin / z-order-bump behavior in <see cref="GetColors"/> / <see cref="UpdateGroupZOrder"/>.
    /// A standalone Button never leaves <see cref="ButtonGroupPosition.None"/>.
    /// </summary>
    internal ButtonGroupPosition GroupPosition
    {
        get => _groupPosition;
        set
        {
            if (_groupPosition == value)
                return;
            _groupPosition = value;
            if (value == ButtonGroupPosition.None)
                PaintOnTop = false; // leaving the group drops the z-order bump too
            InvalidateBoxStyle(animate: false);
        }
    }

    private bool _holdsPressed;

    /// <summary>
    /// Paints the pressed fill without a pointer press, for a trigger whose menu is open: a split
    /// button's chevron holds its pressed fill while the menu shows.
    /// </summary>
    internal bool HoldsPressed
    {
        get => _holdsPressed;
        set
        {
            if (_holdsPressed == value)
                return;
            _holdsPressed = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    private bool PaintsPressed => IsPressed || _holdsPressed;

    /// <summary>A disabled Primary button under <see cref="DisabledPrimaryLook.Neutral"/>. Custom colours are the
    /// caller's own fill, not the accent, so they keep the dim.</summary>
    internal override bool PaintsOwnDisabledLook =>
        !Enabled
        && Variant == ButtonVariant.Primary
        && CustomColors is null
        && Tokens.DisabledPrimaryLook == DisabledPrimaryLook.Neutral;

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, _, border) = GetColors();
        // Buttons sit flat — no shadow ever (design-system.md §1.2: hairlines define structure,
        // shadows are reserved for things that float). Fill + hairline border are the only depth
        // cue. Radius follows RadiusButton (so Pill ramps up to 9999 for a true capsule shape) —
        // squashed to outer-corners-only when this segment is grouped (actions.md §ButtonGroup
        // Anatomy #3). Height comes from the fixed cell-size token that MeasureOverride consumes.
        return new BoxStyle
        {
            Background = bg.A > 0 ? bg : null,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = GroupRadius(),
            FocusRing = IsFocusVisible ? ResolveFocusRing() : null,
        };
    }

    /// <summary>
    /// A solid-fill semantic verb button rings in its own <see cref="Theming.ColorSet.Base"/> instead
    /// of the default accent (modals.md's AlertDialog confirm button — the invalid-state halo rule
    /// generalized: danger context turns the halo red/amber). Every other variant keeps the
    /// framework-default accent ring.
    /// </summary>
    private FocusRing ResolveFocusRing() =>
        Variant switch
        {
            ButtonVariant.Destructive => FocusRing.ForColorSet(Tokens, Tokens.Destructive) with { InnerColor = null },
            ButtonVariant.Warning => FocusRing.ForColorSet(Tokens, Tokens.Warning) with { InnerColor = null },
            _ when RingFill is not null => FocusRing.Default(Tokens) with { InnerColor = null },
            _ => FocusRing.Default(Tokens),
        };

    // A Primary, Destructive or Warning fill is its own ring colour, so the flush ring would vanish into it and leave
    // only the faint halo; these take the on-colour inner ring instead.
    private ColorSet? RingFill =>
        CustomColors is not null || PaintsOwnDisabledLook
            ? null
            : Variant switch
            {
                ButtonVariant.Primary => Tokens.Primary,
                ButtonVariant.Destructive => Tokens.Destructive,
                ButtonVariant.Warning => Tokens.Warning,
                _ => null,
            };

    // selection.md: on a Primary (or Destructive or Warning) fill the ring takes the label's on-colour one pixel inside the edge, framed by the fill
    // on both sides, as the checked CheckBox does; the halo still comes from BoxStyle.FocusRing.
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        if (!IsFocusVisible || RingFill is not { } fill)
            return;
        var r = GroupRadius();
        var inner = new CornerRadius(
            Math.Max(0, r.TopLeft - 1),
            Math.Max(0, r.TopRight - 1),
            Math.Max(0, r.BottomRight - 1),
            Math.Max(0, r.BottomLeft - 1)
        );
        ctx.DrawRoundedRect(1, 1, Width - 2, Height - 2, inner, fill.Foreground, 1f);
    }

    [ThemeExempt(
        "the zeros square a grouped button's shared inner corners (First/Last round their outer caps only) — "
            + "butt-joint geometry; the rounded value is already Tokens.RadiusButton"
    )]
    private CornerRadius GroupRadius()
    {
        float r = Tokens.RadiusButton;
        return GroupPosition switch
        {
            ButtonGroupPosition.First => new CornerRadius(r, 0, 0, r), // left corners only
            // Instance member Control.CornerRadius (int?) shadows the Graphics.CornerRadius type
            // name here, so Zero needs the full namespace to resolve to the type's static member.
            ButtonGroupPosition.Middle => Graphics.CornerRadius.Zero,
            ButtonGroupPosition.Last => new CornerRadius(0, r, r, 0), // right corners only
            _ => new CornerRadius(r), // None, Sole
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var (_, fg, _) = GetColors();

        if (_isBusy)
        {
            // 16px spinner centered in the content area, in the button's own resolved
            // foreground ("on-color") — the shared BusySpinner driver, same arc as Spinner.
            _busySpinner.Paint(ctx, contentArea, fg);
            return;
        }

        bool hasText = !string.IsNullOrEmpty(Text);
        bool hasIcon = HasIcon;
        if (!hasText && !hasIcon)
            return;

        var (_, padX, fontSize) = SizeMetrics();
        // Measure and draw go through the renderer with the one LabelWeight, as MeasureOverride does, so the
        // weight drawn is the weight measured, or the cached width undershoots and the glyph tail clips.
        int weight = LabelWeight;
        bool stacked = IconPosition == IconPlacement.Above && hasIcon && hasText;
        float chevronAdvance = ChevronAdvance;

        float tw = 0f,
            th = 0f;
        if (hasText)
        {
            // Cache text measurement to avoid per-frame COM allocations. Keyed on (Text, fontSize)
            // so every vector that changes the resolved font — Size, live density/theme token
            // rewrites — invalidates structurally; a Text-only key painted stale metrics after
            // ThemeManager.SetDensity because nothing else clears this cache. The family is in the
            // key for the same reason: ThemeManager.SetFontFamily changes neither Text nor fontSize.
            string family = Tokens.FontFamily;
            if (_measuredFor != (Text, fontSize, family))
            {
                _textSize = ThemeRenderer.MeasureText(ctx, Text, fontSize, weight, contentArea.Width);
                _measuredFor = (Text, fontSize, family);
            }
            (tw, th) = _textSize;
            if (TrimText)
            {
                // The padding lives only in the measured width, so a button narrower than its label
                // keeps it here, or the trimmed label would run from edge to edge. That padding runs from the
                // button's edge, so the border, which narrows the content area, lies inside it.
                float room =
                    contentArea.Width
                    + (CurrentBoxStyle.BorderWidth * 2)
                    - (padX * 2)
                    - (!stacked && hasIcon ? IconSize + Tokens.SpacingSm : 0f)
                    - (stacked ? 0f : chevronAdvance);
                tw = MathF.Min(tw, MathF.Max(0f, room));
            }
        }

        float iconX,
            iconY,
            textX,
            textY,
            chevronX,
            chevronY;
        if (stacked)
        {
            // One centred column: icon row (the icon and any ▾ right of it), gap, label. Both rows are
            // centred on the button's own axis rather than on each other, so a wide label and a narrow
            // glyph still share a centre line.
            float stackH = IconSize + Tokens.SpacingSm + th;
            float stackTop = contentArea.Y + ((contentArea.Height - stackH) / 2f);
            iconX = contentArea.X + ((contentArea.Width - IconSize - chevronAdvance) / 2f);
            iconY = stackTop;
            textX = contentArea.X + MathF.Floor((contentArea.Width - tw) / 2f);
            textY = stackTop + IconSize + Tokens.SpacingSm;
            chevronX = iconX + IconSize + chevronAdvance - ChevronWidth;
            chevronY = iconY + (IconSize / 2f);
        }
        else
        {
            // Lay out icon + text (+ ▾ at the end) as a single centred group so the icon reads as part
            // of the button rather than sitting beside it.
            float iconW = hasIcon ? IconSize : 0f;
            float gap = hasIcon && hasText ? Tokens.SpacingSm : 0f;
            float groupW = iconW + gap + tw + chevronAdvance;
            float startX = contentArea.X + (contentArea.Width - groupW) / 2f;
            iconX = IconPosition == IconPlacement.Leading ? startX : startX + tw + gap;
            textX = IconPosition == IconPlacement.Leading ? startX + iconW + gap : startX;
            iconY = contentArea.Y + (contentArea.Height - IconSize) / 2f;
            textY = contentArea.Y + MathF.Floor((contentArea.Height - th) / 2f);
            chevronX = startX + groupW - ChevronWidth;
            chevronY = contentArea.Y + (contentArea.Height / 2f);
        }

        // The label keeps the button's own foreground; only the glyph (and the ▾ beside it) takes the
        // override, so a coloured icon never drags the text off the variant's contrast ladder with it.
        // The neutral disabled look has no dim to mute an override with, so it takes none.
        bool ownDisabledLook = PaintsOwnDisabledLook;
        var iconFg = ownDisabledLook ? fg : _iconColor ?? fg;
        if (hasIcon)
        {
            if (_customIcon is { } custom)
                custom(ctx, iconX, iconY, IconSize, iconFg);
            else if (Icon is { } icon)
                IconPainter.Stroke(ctx, icon, iconX, iconY, IconSize, iconFg);
        }
        if (_showsChevron)
            PaintChevron(ctx, chevronX, chevronY, iconFg);
        if (hasText)
        {
            var textFg = _textColor is { } textColor && !ownDisabledLook ? ResolveColor(textColor) : fg;
            ThemeRenderer.DrawText(ctx, Text, textFg, textX, textY, tw + 1, th + 1, fontSize, weight, trim: TrimText);
        }
    }

    private (Color bg, Color fg, Color? border) GetColors()
    {
        // Custom color override (e.g., for accent/surface preview buttons)
        if (CustomColors is { } custom)
        {
            return (
                PaintsPressed ? custom.Pressed
                : IsHovered ? custom.Hover
                : custom.Base,
                custom.Foreground,
                (Color?)Tokens.Border
            );
        }

        // Ahead of the hover and pressed fills: a button disabled mid-press keeps IsPressed until the release.
        if (PaintsOwnDisabledLook)
            return (Tokens.Surface2, Tokens.ForegroundMuted, Tokens.BorderHover);

        var (bg, fg, border) = Variant switch
        {
            ButtonVariant.Primary => (
                PaintsPressed ? Tokens.Primary.Pressed
                : IsHovered ? Tokens.Primary.Hover
                : Tokens.Primary.Base,
                Tokens.Primary.Foreground,
                null
            ),
            ButtonVariant.Destructive => (
                PaintsPressed ? Tokens.Destructive.Pressed
                : IsHovered ? Tokens.Destructive.Hover
                : Tokens.Destructive.Base,
                Tokens.Destructive.Foreground,
                null
            ),
            ButtonVariant.Warning => (
                PaintsPressed ? Tokens.Warning.Pressed
                : IsHovered ? Tokens.Warning.Hover
                : Tokens.Warning.Base,
                Tokens.Warning.Foreground,
                null
            ),
            // Ghost rests label-first: a text label is Foreground; only an icon-only glyph rests
            // muted and rises on hover (actions.md Ghost rest row).
            // Hover/press washes are host-relative (§3.1/§6): one visible step above whatever
            // surface actually hosts the button — Surface1 on the page, Surface3 on overlays,
            // BorderHover as the top-of-ladder press fill — resolved via HostSurface.
            ButtonVariant.Ghost => (
                PaintsPressed ? Tokens.PressStepFor(HostSurface)
                : IsHovered ? Tokens.HoverStepFor(HostSurface)
                : Color.Transparent,
                IsIconOnly && !IsHovered ? Tokens.ForegroundMuted : Tokens.Foreground,
                null
            ),
            // Outline matches the web template: a primary-tinted 60% alpha
            // border that signals the variant's brand tone without filling the
            // surface. Hover saturates the border (90%) and adds a subtle host-relative wash.
            ButtonVariant.Outline => (
                PaintsPressed ? Tokens.PressStepFor(HostSurface)
                : IsHovered ? Tokens.HoverStepFor(HostSurface)
                : Color.Transparent,
                Tokens.Foreground,
                (Color?)(IsHovered ? Tokens.Primary.Base.WithAlpha(230) : Tokens.Primary.Base.WithAlpha(153))
            ),
            // Secondary (default) — rests on the SurfaceRaised role fill with a Border that lifts
            // to BorderHover on hover/press (actions.md Secondary row); the state steps clear the
            // Raised-family rest fill as well as the host.
            _ => (
                PaintsPressed ? Tokens.PressStepFor(HostSurface, SurfaceLevel.Raised)
                : IsHovered ? Tokens.HoverStepFor(HostSurface, SurfaceLevel.Raised)
                : Tokens.SurfaceRaised,
                Tokens.Foreground,
                (Color?)(PaintsPressed || IsHovered ? Tokens.BorderHover : Tokens.Border)
            ),
        };

        // actions.md §ButtonGroup States: "the divider itself never recolors". Outline is the only
        // variant whose border otherwise shifts with hover — pin it to the rest color so the shared
        // -1px-overlap divider (mechanism decision 2) never splits into two colors mid-hover.
        // Disabled drops further to BorderSubtle instead (§ButtonGroup States, per-segment disabled).
        // Focus-visible is exempt by construction: it lives in FocusRing, not BorderColor.
        if (GroupPosition != ButtonGroupPosition.None && RestBorder(Variant) is { } restBorder)
            border = Enabled ? restBorder : Tokens.BorderSubtle;

        return (bg, fg, border);
    }

    /// <summary>The variant's border color with hover/press folded back to rest — used only to pin a
    /// grouped segment's divider (see <see cref="GetColors"/>). Null for variants with no border at
    /// rest (Primary/Destructive/Warning/Ghost); of those, the solid-fill three get a painted seam
    /// instead (see <see cref="GroupSeamColor"/>) and Ghost stays undivided.</summary>
    private static Color? RestBorder(ButtonVariant variant) =>
        variant switch
        {
            ButtonVariant.Outline => Tokens.Primary.Base.WithAlpha(153),
            ButtonVariant.Secondary => Tokens.Border,
            _ => null,
        };

    [ThemeExempt(
        "derived divider alpha on a variant fill — no token exists for on-fill hairlines. A fixed low-alpha "
            + "neutral would be visible too, but it fixes the polarity; deriving from the fill's own on-color "
            + "keeps the seam contrast-matched to whatever that fill resolves to per theme and accent preset"
    )]
    private const byte GroupSeamAlpha = 64;

    /// <summary>
    /// The hairline color this segment contributes to a fused <see cref="ButtonGroup"/> seam, or
    /// <c>null</c> when it needs none. Non-null exactly for the solid-fill, border-free variants —
    /// <see cref="RestBorder"/> already hands Outline/Secondary a real border for the -1px overlap to
    /// collapse into the shared divider, Ghost has no fill for a hairline to sit on, and a
    /// <see cref="CustomColors"/> segment borrows <c>Tokens.Border</c> in <see cref="GetColors"/> for
    /// the same reason Outline does. A neutral disabled Primary (<see cref="PaintsOwnDisabledLook"/>) has a
    /// border too, which is its divider at full strength. Derived from the variant's own on-color
    /// (<see cref="Theming.ColorSet.Foreground"/>), which the palette resolves to the maximum-contrast
    /// pole for that fill — near-white over dark fills, near-black over light ones — so the seam reads
    /// on all three variants under every theme and accent preset without its own token.
    /// </summary>
    internal Color? GroupSeamColor =>
        CustomColors is not null || PaintsOwnDisabledLook
            ? null
            : Variant switch
            {
                ButtonVariant.Primary => Tokens.Primary.Foreground.WithAlpha(GroupSeamAlpha),
                ButtonVariant.Destructive => Tokens.Destructive.Foreground.WithAlpha(GroupSeamAlpha),
                ButtonVariant.Warning => Tokens.Warning.Foreground.WithAlpha(GroupSeamAlpha),
                _ => null,
            };

    protected internal override void OnClick()
    {
        // Belt-and-suspenders alongside the ActivatesOnEnter/ActivatesOnSpace guards above: also
        // swallows a mouse click, which reaches OnClick via InputRouter.HandleMouseUp regardless of
        // those two flags.
        if (_isBusy)
            return;
        if (_wasHeld)
        {
            _wasHeld = false;
            return;
        }
        base.OnClick();
        if (Command?.CanExecute(CommandParameter) == true)
            Command.Execute(CommandParameter);
    }

    internal override Automation.Providers.ControlElementProvider CreateAutomationProvider() =>
        new Automation.Providers.ButtonElementProvider(this);

    /// <summary>Activates the button as a click would: raises <see cref="Control.Click"/> and runs its command. A
    /// disabled or busy button ignores it, as it ignores the pointer and the keyboard.</summary>
    public void PerformClick()
    {
        if (!Enabled)
            return;
        OnClick();
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
        UpdateGroupZOrder();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        EndHold();
        _wasHeld = false;
        InvalidateBoxStyle();
        UpdateGroupZOrder();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        BeginHold(button);
        InvalidateBoxStyle();
        UpdateGroupZOrder();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        EndHold();
        if (button == MouseButton.Right && Enabled && !_isBusy && x >= 0 && x < Width && y >= 0 && y < Height)
            ContextMenu?.ShowAtPointer(this);
        InvalidateBoxStyle();
        UpdateGroupZOrder();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
        UpdateGroupZOrder();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
        UpdateGroupZOrder();
    }

    protected internal override void OnThemeChanged()
    {
        // Tokens.FontFamily and the resolved font size both move with the theme; the cached paint
        // metrics were taken under the old ones.
        _measuredFor = null;
        base.OnThemeChanged();
    }

    /// <summary>
    /// actions.md §ButtonGroup States: "the focused segment draws its own ring + halo and must
    /// render above its neighbors" — extended to hover/pressed too (mechanism decision 4) since an
    /// Outline segment's higher fill would otherwise clip against a neighbor's later paint pass at
    /// the shared -1px seam. Rides the SAME hover/press/focus transitions that already call
    /// <see cref="Control.InvalidateBoxStyle(bool, StateChangeKind)"/> above instead of adding a new invalidation path. A no-op for
    /// a standalone Button (<see cref="ButtonGroupPosition.None"/>), so it never touches
    /// <see cref="Control.PaintOnTop"/> outside a group.
    /// </summary>
    private void UpdateGroupZOrder()
    {
        if (GroupPosition != ButtonGroupPosition.None)
            PaintOnTop = IsHovered || IsPressed || IsFocusVisible;
    }

    public override Size MeasureOverride(Size available)
    {
        // Authored size, never the arranged Width/Height — those are overwritten by ArrangeOverride,
        // so reading them would freeze the button at whatever size it was first laid out to and no
        // later Text change could ever resize it.
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);
        var (sizeHeight, padX, labelFontSize) = SizeMetrics();
        var h = HasExplicitHeight ? AuthoredHeight : sizeHeight;
        // A ▾ widens whichever row it sits on: the icon row when stacked or icon-only, else the one row.
        float chevron = ChevronAdvance;
        // Icon-only buttons are square at the control height (the web
        // template's size="icon"), widened only by a ▾; the text padding would otherwise widen a
        // 16px glyph into a 40x32 pill. Exempt from the min-text-width clamp below.
        if (IsIconOnly)
            return new Size(HasExplicitWidth ? AuthoredWidth : h + (int)MathF.Ceiling(chevron), h);
        if (IconPosition == IconPlacement.Above && HasIcon && !string.IsNullOrEmpty(Text))
        {
            // Stacked: the two boxes no longer share a row, so width is the wider of them and height
            // grows by the icon plus the gap. Height is computed rather than taken from SizeMetrics,
            // which describes a single-row button.
            var stackedText = ThemeRenderer.MeasureText(Text, labelFontSize, LabelWeight);
            int stackedW = (int)MathF.Ceiling(Math.Max(stackedText.Width, IconSize + chevron)) + (padX * 2);
            int stackedH = (int)MathF.Ceiling(IconSize + Tokens.SpacingSm + stackedText.Height) + (Tokens.SpacingSm * 2);
            return new Size(HasExplicitWidth ? AuthoredWidth : stackedW, HasExplicitHeight ? AuthoredHeight : stackedH);
        }
        float labelW = string.IsNullOrEmpty(Text) ? 0f : ThemeRenderer.MeasureText(Text, labelFontSize, LabelWeight).Width;
        // A label that trims must not miss the fraction of a pixel another one may draw past its measure.
        int textW = (int)(TrimText ? MathF.Ceiling(labelW) : labelW);
        int iconW = HasIcon ? (int)MathF.Ceiling(IconSize) : 0;
        int gap = HasIcon && !string.IsNullOrEmpty(Text) ? Tokens.SpacingSm : 0;
        int contentW = textW + iconW + gap + (int)MathF.Ceiling(chevron) + padX * 2;
        // actions.md anatomy: "minimum text-button width 2 × Cell (64px)" — anchored to the md
        // Cell token at every size (not per-size), applied after content measurement. Explicit
        // Width (the early-return above) always wins over this clamp.
        if (!string.IsNullOrEmpty(Text))
            contentW = Math.Max(contentW, Tokens.Cell * 2);
        var w = HasExplicitWidth ? AuthoredWidth : contentW;
        return new Size(w, h);
    }
}
