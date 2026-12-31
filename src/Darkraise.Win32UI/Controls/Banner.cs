namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Full-width status strip — mirrors the web template's <c>&lt;Banner&gt;</c>: a §3.4 subtle
/// tinted background and neutral text, ringed by a uniform 1px border in the variant colour by
/// default, or (via <see cref="BannerRounded.None"/>) a square docked strip with a single 1px
/// bottom hairline. Supports the shared <see cref="SemanticVariant"/> set and an optional
/// <see cref="Dismissible"/> close button.
/// </summary>
public class Banner : Panel
{
    /// <summary>Corner-radius scale, resolved from the theme radius axis.</summary>
    public enum BannerRounded
    {
        /// <summary>Square docked strip: no radius, single 1px bottom hairline only.</summary>
        None,
        Sm,
        Md,
        Lg,
        Full,
    }

    /// <summary>Where the icon, the message and the <see cref="Action"/> stand in the strip.</summary>
    public enum BannerArrangement
    {
        /// <summary>The three centered together, the action right after the message.</summary>
        Centered,

        /// <summary>
        /// Icon and message at the left edge, the action at the right one (left of the close button). The action keeps
        /// its measured width; the message takes the rest and, when it is too long, ends with an ellipsis and shows
        /// whole in a tooltip.
        /// </summary>
        Spread,
    }

    private const int CloseHit = 26;
    private const int CloseGlyph = 11;
    private const int IconGlyph = 16;

    // feedback.md Banner anatomy: "16px variant icon, SpacingSm gap, single-line message" and
    // "message text ..., SpacingMd gap, optional inline action".
    private static int IconTextGap => Tokens.SpacingSm;
    private static int ActionGap => Tokens.SpacingMd;
    private const int ActionVMargin = 4;
    private const int DefaultWidth = 320;

    private SemanticVariant _variant = SemanticVariant.Default;
    private BannerRounded _rounded = BannerRounded.Lg;
    private BannerArrangement _arrangement = BannerArrangement.Centered;
    private IconKind? _icon;
    private Control? _action;
    private int _actionWidth;
    private bool _dismissible;
    private bool _closeHover;

    // The strip's part that holds the icon and the message, while the last paint trimmed the message.
    private Rectangle? _trimmedMessageArea;
    private Point? _pointer;
    private UnfadedTooltip? _messageTooltip;
    private Padding _defaultPadding;

    public Banner()
    {
        BindTokens(t =>
        {
            if (Padding == _defaultPadding)
                Padding = _defaultPadding = new Padding(t.SpacingLg, t.SpacingSm);
        });
    }

    public SemanticVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            InvalidateBoxStyle();
            RequestHostLayout(); // a fixed glyph widens the group the action is placed after
        }
    }

    /// <summary>
    /// Corner-radius scale. Defaults to <see cref="BannerRounded.Lg"/> — a rounded ring — matching
    /// the web template; <see cref="BannerRounded.None"/> reproduces the original square-docked
    /// strip (bottom hairline only) for callers that dock the banner to the window chrome.
    /// </summary>
    public BannerRounded Rounded
    {
        get => _rounded;
        set
        {
            if (_rounded == value)
                return;
            _rounded = value;
            InvalidateBoxStyle();
            RequestHostLayout(); // the border inset moves the bounds the action is placed within
        }
    }

    /// <summary>Where the icon, the message and the <see cref="Action"/> stand. Default <see cref="BannerArrangement.Centered"/>.</summary>
    public BannerArrangement Arrangement
    {
        get => _arrangement;
        set
        {
            if (_arrangement == value)
                return;
            _arrangement = value;
            Invalidate();
            RequestHostLayout(); // the action moves and changes its width cap
        }
    }

    private string _text = "";

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Invalidate();
            RequestHostLayout(); // the action is placed after the text
            Announce(value);
        }
    }

    private protected override void OnVisibleChanged(bool isVisible)
    {
        if (isVisible)
            Announce(_text);
    }

    /// <summary>Optional leading icon rendered before the text, colour-matched to the variant.</summary>
    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            Invalidate();
            RequestHostLayout(); // the glyph is part of the group the action is placed after
        }
    }

    /// <summary>
    /// Optional trailing action control (e.g. a <see cref="Button"/>, or any custom control), placed by
    /// <see cref="Arrangement"/> and always before the close button when <see cref="Dismissible"/> is also set. Its
    /// clicks route through the normal input pipeline. Reassigning or clearing this disposes the previous control.
    /// Several buttons go in one <see cref="LayoutPrimitives.Inline"/> with <see cref="LayoutPrimitives.StackGap.Md"/>.
    /// </summary>
    public Control? Action
    {
        get => _action;
        set
        {
            if (ReferenceEquals(_action, value))
                return;
            if (_action is { } old)
            {
                _action = null;
                Remove(old);
            }
            _action = value;
            if (value is not null)
                Add(value);
            RequestHostLayout();
        }
    }

    /// <summary>Show a close (×) button on the right that hides the banner and raises <see cref="Dismissed"/>.</summary>
    public bool Dismissible
    {
        get => _dismissible;
        set
        {
            if (_dismissible == value)
                return;
            _dismissible = value;
            RequestHostLayout(); // the close button changes where the action is arranged
            Invalidate();
        }
    }

    public event System.Action? Dismissed;

    internal Tooltip? MessageTooltipForTest => _messageTooltip;

    /// <summary>
    /// Test seam: lets the tooltip of a trimmed message attach, and open, without a window. Without it the tooltip
    /// attaches only to a banner in a shown window (the <see cref="TreeView.RowTooltipWithoutWindowForTest"/> rule).
    /// </summary>
    internal bool MessageTooltipWithoutWindowForTest { get; set; }

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, border) = VariantColors();
        if (_rounded == BannerRounded.None)
            return new BoxStyle
            {
                Background = bg,
                BorderColor = border,
                // Square docked strip: no radius (default CornerRadius is already zero). A single 1px
                // BOTTOM hairline only — the strip meets the window chrome on the other three edges, so
                // BorderWidth (uniform) is unused once BorderThickness is set; it takes precedence.
                BorderThickness = new BorderThickness(0, 0, 0, 1),
            };

        return new BoxStyle
        {
            Background = bg,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(ResolveRadius()),
        };
    }

    [ThemeExempt(
        "BannerRounded.None is definitionally zero radius — 0 encodes the absence of rounding (same pattern "
            + "as Box's BoxRounded.None and Carousel's CarouselRounded.None); every other arm resolves a Radius* token"
    )]
    private float ResolveRadius() =>
        _rounded switch
        {
            BannerRounded.None => 0,
            BannerRounded.Sm => Tokens.RadiusSm,
            BannerRounded.Md => Tokens.RadiusMd,
            BannerRounded.Lg => Tokens.RadiusLg,
            BannerRounded.Full => ThemeTokens.RadiusPill,
            _ => Tokens.RadiusLg,
        };

    /// <summary>
    /// The mandatory leading glyph for semantic variants (same set as Alert), or the caller's explicit
    /// <see cref="Icon"/> override. Default/Accent carry no fixed glyph — only an explicit <see cref="Icon"/>
    /// shows for those, matching feedback.md's variants table.
    /// </summary>
    private IconKind? EffectiveIcon => _icon ?? _variant.FixedGlyph();

    private float GroupLeadWidth => EffectiveIcon is not null ? IconGlyph + IconTextGap : 0f;

    private float MeasuredTextWidth() =>
        string.IsNullOrEmpty(Text)
            ? 0f
            : System.MathF.Ceiling(ThemeRenderer.MeasureText(Text, Tokens.FontSizeSm, fontWeight: Tokens.FontWeightNormal).Width);

    // §3.4 subtle fill: variant Base @14% (α36), a single translucent BoxStyle.Background painted
    // straight source-over Surface1 by the renderer — algebraically Color.Lerp(Surface1, variant.Base,
    // 36/255f) (Task 3.3's equivalence). Border is the variant's own Base (the bottom hairline colour).
    // Default (no ColorSet) stays fully neutral: Surface1 fill, Border hairline.
    private (Color Background, Color Border) VariantColors() =>
        _variant.Colors(Tokens) is { } set ? (set.Base.WithAlpha(36), set.Base) : (Tokens.Surface1, Tokens.Border);

    // Rounded (default) draws a uniform 1px ring, so the CSS content-box the framework hands to
    // OnPaintContent (see ComputeContentArea) is inset by the border on every edge, not just by
    // Padding. LeftBound/RightBound are computed independently of that contentArea, because PerformLayout
    // needs them too, so they must add the same per-edge inset or centering drifts by the border width.
    // None's border is bottom-only, so Left/Right ceiling to 0 and this is a no-op for the docked strip.
    private BorderThickness BorderInset => CurrentBoxStyle.EffectiveBorderThickness;

    private int LeftBound => Padding.Left + (int)System.MathF.Ceiling(BorderInset.Left);

    // The right edge the icon, the message and the trailing action must clear: the close button's left
    // edge (minus a gap) when Dismissible, else the padded content edge.
    private int RightBound =>
        Dismissible ? Width - CloseHit - 8 - ActionGap : Width - Padding.Right - (int)System.MathF.Ceiling(BorderInset.Right);

    // MessageRight is where the icon and the message must end.
    private readonly record struct Placement(
        float IconX,
        float TextX,
        float TextWidth,
        float MessageRight,
        float ActionX,
        bool Trims
    );

    // The one formula the paint pass and PerformLayout share, so the painted icon and message and the hosted action agree.
    // It reads _actionWidth, which PerformLayout sets first.
    private Placement Place()
    {
        float left = LeftBound;
        float right = RightBound;
        float lead = GroupLeadWidth;
        float textW = MeasuredTextWidth();
        float actionTrail = _action is not null && _actionWidth > 0 ? ActionGap + _actionWidth : 0f;

        if (_arrangement == BannerArrangement.Spread)
        {
            float messageRight = right - actionTrail;
            float room = System.Math.Max(0f, messageRight - left - lead);
            return new Placement(
                left,
                left + lead,
                System.Math.Min(textW, room),
                messageRight,
                right - _actionWidth,
                textW > room
            );
        }

        // Icon + message + action centre as one unit within the space left of the close button (when Dismissible) rather
        // than the full strip, so the group never has to fight the close button for room.
        float groupW = lead + textW + actionTrail;
        float groupX = left + System.Math.Max(0f, (System.Math.Max(0f, right - left) - groupW) / 2f);
        float textX = groupX + lead;
        float drawnW = System.Math.Min(textW, System.Math.Max(0f, right - textX));
        return new Placement(groupX, textX, drawnW, right, textX + textW + ActionGap, Trims: false);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var place = Place();
        bool spread = _arrangement == BannerArrangement.Spread;

        // A Spread action that leaves no room for the icon or the message is the only thing in the row.
        if (EffectiveIcon is { } kind && (!spread || place.IconX + IconGlyph <= place.MessageRight))
        {
            var iconColor = _variant.Colors(Tokens) is { } set ? ThemeTokens.SubtleForegroundFor(set) : Tokens.ForegroundMuted;
            float iconY = contentArea.Y + (contentArea.Height - IconGlyph) / 2f;
            IconPainter.Stroke(ctx, kind, place.IconX, iconY, IconGlyph, iconColor);
        }

        if (!string.IsNullOrEmpty(Text) && (!spread || place.TextWidth > 0))
        {
            ctx.DrawText(
                Text,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                Tokens.Foreground,
                place.TextX,
                contentArea.Y,
                place.TextWidth,
                contentArea.Height,
                hAlign: 0,
                vAlign: 1,
                trim: place.Trims
            );
        }

        if (Dismissible)
            PaintClose(ctx, CloseRect(), Tokens.Foreground);

        _trimmedMessageArea = place.Trims ? new Rectangle(LeftBound, 0, (int)place.MessageRight - LeftBound, Height) : null;
        SyncMessageTooltip(); // a resize or a new text can trim the message under a resting pointer
    }

    private void PaintClose(IDrawingContext ctx, Rectangle r, Color glyph)
    {
        if (_closeHover)
            ctx.FillRoundedRect(r.X, r.Y, r.Width, r.Height, Tokens.RadiusSm, Tokens.SubtleHoverFill);
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        float g = CloseGlyph / 2f;
        ctx.DrawLine(cx - g, cy - g, cx + g, cy + g, glyph, 1.5f);
        ctx.DrawLine(cx - g, cy + g, cx + g, cy - g, glyph, 1.5f);
    }

    private Rectangle CloseRect() => new(Width - CloseHit - 8, (Height - CloseHit) / 2, CloseHit, CloseHit);

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        _pointer = Enabled ? new Point(x, y) : null; // a disabled control hears no leave
        SyncMessageTooltip();
        bool over = Dismissible && Contains(CloseRect(), x, y);
        Cursor = over ? CursorType.Hand : CursorType.Arrow;
        if (over != _closeHover)
        {
            _closeHover = over;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _pointer = null;
        SyncMessageTooltip();
        if (_closeHover)
        {
            _closeHover = false;
            Invalidate();
        }
    }

    protected override void OnDisabled()
    {
        base.OnDisabled();
        _pointer = null;
        SyncMessageTooltip();
    }

    protected override void OnDisposing()
    {
        base.OnDisposing();
        _messageTooltip?.Dispose();
        _messageTooltip = null;
    }

    /// <summary>
    /// Points the tooltip at the banner while the pointer is on a message the last paint trimmed, and detaches it
    /// otherwise. A new text attaches it again, since an open popup never reads its text again.
    /// </summary>
    private void SyncMessageTooltip()
    {
        bool hosted = MessageTooltipWithoutWindowForTest || (OwnerWindow ?? FindOwnerWindow()) is { Handle: not 0 };
        if (!hosted || _trimmedMessageArea is not { } area || _pointer is not { } p || !Contains(area, p.X, p.Y))
        {
            if (_messageTooltip is not null)
                _messageTooltip.Target = null;
            return;
        }

        _messageTooltip ??= new UnfadedTooltip { HwndFreeOpenForTest = MessageTooltipWithoutWindowForTest };
        if (ReferenceEquals(_messageTooltip.Target, this) && _messageTooltip.Text == Text)
            return;

        _messageTooltip.Target = null;
        _messageTooltip.Text = Text;
        _messageTooltip.Target = this;
        _messageTooltip.BeginHover(); // attached under the pointer: its MouseEntered has already passed
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Dismissible && Contains(CloseRect(), x, y))
        {
            _closeHover = false;
            Visible = false;
            Dismissed?.Invoke();
        }
    }

    // Only the hosted action needs arranging here; the icon, the message and the close glyph are painted.
    public override void PerformLayout()
    {
        _actionWidth = 0;
        if (_action is not { } action || Width <= 0 || Height <= 0)
            return;

        int rightBound = RightBound;
        int leftBound = LeftBound;
        // The action never overruns the safe zone (left padding, or the close button, on a narrow/dismissible banner).
        // Centered also caps it at half the row, so it never starves the message; Spread trims the message instead.
        int maxWidth = System.Math.Max(0, rightBound - leftBound);
        if (_arrangement == BannerArrangement.Centered)
            maxWidth = System.Math.Min(Width / 2, maxWidth);

        var sz = action.Measure(new Layout.Size(Width, Height));
        int aw = System.Math.Min(sz.Width, maxWidth);
        int ah = System.Math.Min(sz.Height, Height);
        _actionWidth = aw;

        int ax = (int)System.MathF.Round(Place().ActionX);
        ax = System.Math.Clamp(ax, leftBound, System.Math.Max(leftBound, rightBound - aw));
        int ay = (Height - ah) / 2;
        action.ArrangeOverride(new Rectangle(ax, ay, aw, ah));
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int width =
            HasExplicitWidth ? AuthoredWidth
            : available.Width < int.MaxValue / 2 ? available.Width
            : DefaultWidth;
        if (HasExplicitHeight)
            return new Layout.Size(width, AuthoredHeight);

        int height = Tokens.CellLg;
        if (_action is { } action)
        {
            int actionHeight = action.Measure(new Layout.Size(width, available.Height)).Height + 2 * ActionVMargin;
            height = System.Math.Max(height, actionHeight);
        }
        return new Layout.Size(width, height);
    }
}
