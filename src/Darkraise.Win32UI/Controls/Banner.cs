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
    private IconKind? _icon;
    private Control? _action;
    private int _actionWidth;
    private bool _dismissible;
    private bool _closeHover;

    public Banner()
    {
        Padding = new Padding(Tokens.SpacingLg, Tokens.SpacingSm);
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
        }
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
    /// Optional trailing action control (e.g. a <see cref="Button"/>, or any custom control), rendered at
    /// the right edge — before the close button when <see cref="Dismissible"/> is also set. Its clicks route
    /// through the normal input pipeline. Reassigning or clearing this disposes the previous control.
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
    // Padding. RightBound/PerformLayout recompute their own left/right bounds independently of that
    // contentArea, so they must add the same per-edge inset or centering drifts by the border width.
    // None's border is bottom-only, so Left/Right ceiling to 0 and this is a no-op for the docked strip.
    private BorderThickness BorderInset => CurrentBoxStyle.EffectiveBorderThickness;

    // The right edge the centered group (and the trailing action) must clear: the close button's left
    // edge (minus a gap) when Dismissible, else the padded content edge.
    private int RightBound =>
        Dismissible ? Width - CloseHit - 8 - ActionGap : Width - Padding.Right - (int)System.MathF.Ceiling(BorderInset.Right);

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var icon = EffectiveIcon;
        float lead = GroupLeadWidth;
        float textW = MeasuredTextWidth();
        float actionTrail = _action is not null && _actionWidth > 0 ? ActionGap + _actionWidth : 0f;
        float groupW = lead + textW + actionTrail;

        // Icon + message + action centre as one unit within the space left of the close button (when
        // Dismissible) rather than the full strip — so the group never has to fight the close button
        // for room, and both this paint pass and PerformLayout's action placement agree on RightBound.
        float rightBound = RightBound;
        float safeWidth = System.Math.Max(0f, rightBound - contentArea.X);
        float groupX = contentArea.X + System.Math.Max(0f, (safeWidth - groupW) / 2f);

        if (icon is { } kind)
        {
            var iconColor = _variant.Colors(Tokens) is { } set ? ThemeTokens.SubtleForegroundFor(set) : Tokens.ForegroundMuted;
            float iconY = contentArea.Y + (contentArea.Height - IconGlyph) / 2f;
            IconPainter.Stroke(ctx, kind, groupX, iconY, IconGlyph, iconColor);
        }

        if (!string.IsNullOrEmpty(Text))
        {
            float textX = groupX + lead;
            float drawnW = System.Math.Min(textW, System.Math.Max(0f, rightBound - textX));
            ctx.DrawText(
                Text,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                Tokens.Foreground,
                textX,
                contentArea.Y,
                drawnW,
                contentArea.Height,
                hAlign: 0,
                vAlign: 1
            );
        }

        if (Dismissible)
            PaintClose(ctx, CloseRect(), Tokens.Foreground);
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
        if (_closeHover)
        {
            _closeHover = false;
            Invalidate();
        }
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

    // Position the trailing action (if any) as the last member of the centered icon+message+action
    // group (design-system.md Banner anatomy). The self-painted icon/text/close glyph are laid out in
    // OnPaintContent using the identical RightBound/GroupLeadWidth/MeasuredTextWidth formulas; only the
    // hosted action control needs arranging here.
    public override void PerformLayout()
    {
        _actionWidth = 0;
        if (_action is not { } action || Width <= 0 || Height <= 0)
            return;

        int rightBound = RightBound;
        int leftBound = Padding.Left + (int)System.MathF.Ceiling(BorderInset.Left);
        // Cap the width so the action never starves the text (half the row) nor overruns the safe zone
        // (left padding, or the close button, on a narrow/dismissible banner).
        int maxWidth = System.Math.Min(Width / 2, System.Math.Max(0, rightBound - leftBound));

        var sz = action.Measure(new Layout.Size(Width, Height));
        int aw = System.Math.Min(sz.Width, maxWidth);
        int ah = System.Math.Min(sz.Height, Height);
        _actionWidth = aw;

        float lead = GroupLeadWidth;
        float textW = MeasuredTextWidth();
        float groupW = lead + textW + (aw > 0 ? ActionGap + aw : 0);
        float safeWidth = System.Math.Max(0f, rightBound - leftBound);
        float groupX = leftBound + System.Math.Max(0f, (safeWidth - groupW) / 2f);

        int ax = (int)System.MathF.Round(groupX + lead + textW + ActionGap);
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
