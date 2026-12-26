namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Pill-shaped status indicator. Mirrors the web template's <c>&lt;Badge&gt;</c>
/// with four semantic variants (<c>Default</c>, <c>Secondary</c>,
/// <c>Destructive</c>, <c>Outline</c>) plus 17 fixed-accent variants
/// (<c>Red</c>..<c>Rose</c>) that are independent of the active primary —
/// e.g. a green badge stays green even when the app's accent is Blue.
/// <para>
/// Overlay mode: assigning <see cref="Child"/> wraps a control and paints the
/// pill (or a status dot, see <see cref="Dot"/>) straddling the child's edge at
/// <see cref="Position"/>, like MUI's <c>badgeContent</c>. The overlay is
/// paint-only (never hit-testable; the child stays fully interactive) and adds
/// no layout footprint by default — an ancestor that clips its children will
/// trim the straddling half, and clicks on that half pass through to whatever
/// is underneath. Paint order is handled for you: the overhang composites in
/// the renderer's overlay layer, above the bodies of the siblings it sits
/// among, so a neighbour in a tight row does not cover it. That layer runs at
/// the nearest ancestor that clips, transforms or fades its children, and
/// stops inside any ancestor whose subtree holds a visible window-level
/// overlay (a dialog, drawer, sheet or toast, which the overhang must never
/// cross). Set <see cref="ReserveOverlaySpace"/> when the overhang must not
/// sit ON the neighbour at all and the row should space around it instead.
/// Replacing or clearing <see cref="Child"/> disposes the removed control.
/// </para>
/// </summary>
public class Badge : ContainerControl
{
    public enum BadgeVariant
    {
        Default,
        Secondary,
        Destructive,
        Outline,

        // Fixed accent palette — 17 hues that stay constant regardless of
        // ThemeManager.Accent. Maps to AccentPalette via BadgeVariantToAccent.
        Red,
        Orange,
        Amber,
        Yellow,
        Lime,
        Green,
        Emerald,
        Teal,
        Cyan,
        Sky,
        Blue,
        Indigo,
        Violet,
        Purple,
        Fuchsia,
        Pink,
        Rose,
    }

    public enum BadgeSize
    {
        Sm,
        Md,
        Lg,
    }

    public enum BadgePosition
    {
        TopLeft,
        Top,
        TopRight,
        Right,
        BottomRight,
        Bottom,
        BottomLeft,
        Left,
    }

    private string _text = "";
    private BadgeVariant _variant = BadgeVariant.Default;
    private BadgeSize _size = BadgeSize.Md;
    private BadgePosition _position = BadgePosition.TopRight;
    private int _offsetX;
    private int _offsetY;
    private bool _dot;
    private bool _badgeVisible = true;
    private bool _reserveOverlaySpace;
    private IconKind? _icon;
    private Button.IconPlacement _iconPosition = Button.IconPlacement.Leading;
    private float? _iconSize;

    [ThemeExempt(
        "spec'd sub-token value — status.md Badge anatomy: icon 'with a 6px gap to the text'; Button's "
            + "Tokens.SpacingSm gap deliberately does not apply to the compact pill"
    )]
    private const int IconTextGap = 6;

    public Badge()
    {
        UsesBoxModel = true;
        // An unreserved overlay still bleeds outside the wrapper's own bounds, so it must
        // win z-order against later siblings in a tight row — footprint is opt-in, paint
        // priority is not.
        PaintOnTop = true;
    }

    // PaintOnTop raises the WHOLE wrapper — the wrapped child's opaque body included — so a row of
    // badges puts every body in the same layer as every pill, and the later badge's button covers the
    // earlier badge's pill. Only the straddling decoration needs to outrank a neighbour's body, so it
    // is hoisted into the renderer's overlay layer instead. Inline pills paint nothing here.
    internal override bool PaintsOverlayDecoration => Child is not null;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Invalidate();
            // Inline measure tracks the text width (height is font-driven); the
            // overlay measure tracks the child, so no relayout is needed there.
            if (Child is null && !HasExplicitWidth)
                RequestHostLayout();
        }
    }

    public BadgeVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            // Background/border live in the cached box style — a bare repaint
            // would leave the stale pill behind the fresh text color.
            InvalidateBoxStyle(animate: false);
        }
    }

    public BadgeSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            Invalidate();
            if (Child is null && !(HasExplicitWidth && HasExplicitHeight))
                RequestHostLayout();
        }
    }

    /// <summary>Wrapped control for overlay mode. Setting replaces (and disposes) any previous child.</summary>
    public Control? Child
    {
        get => Children.Count > 0 ? Children[0] : null;
        set
        {
            if (ReferenceEquals(Child, value))
                return;
            while (Children.Count > 0)
                Remove(Children[0]);
            if (value is not null)
                Add(value);
            // Mode flip: the box style branches on Child (pill vs plain) and the
            // measured size flips between text metrics and the child's size.
            InvalidateBoxStyle(animate: false);
            RequestHostLayout();
        }
    }

    /// <summary>Anchor for the overlay pill/dot. Corners sit on the child's corner; Top/Right/Bottom/Left on the edge midpoint.</summary>
    public BadgePosition Position
    {
        get => _position;
        set
        {
            if (_position == value)
                return;
            _position = value;
            Invalidate();
        }
    }

    public int OffsetX
    {
        get => _offsetX;
        set
        {
            if (_offsetX == value)
                return;
            _offsetX = value;
            Invalidate();
        }
    }

    public int OffsetY
    {
        get => _offsetY;
        set
        {
            if (_offsetY == value)
                return;
            _offsetY = value;
            Invalidate();
        }
    }

    /// <summary>Overlay mode: render a filled status dot instead of the pill, regardless of <see cref="Text"/>. Ignored inline.</summary>
    public bool Dot
    {
        get => _dot;
        set
        {
            if (_dot == value)
                return;
            _dot = value;
            Invalidate();
        }
    }

    /// <summary>Overlay mode: force-hide the overlay while the child still renders. Ignored inline (use <see cref="Control.Visible"/>).</summary>
    public bool BadgeVisible
    {
        get => _badgeVisible;
        set
        {
            if (_badgeVisible == value)
                return;
            _badgeVisible = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Overlay mode: grow the wrapper's measured footprint to reserve room for the overhanging
    /// pill/dot instead of letting it bleed past the wrapped child. Off by default — the classic
    /// zero-footprint overlay contract. This is a LAYOUT knob, not a z-order one: the renderer's overlay
    /// layer already paints the overhang above the bodies of the siblings it sits among — running at the
    /// nearest ancestor that clips, transforms or fades its children, and stopping inside any ancestor
    /// whose subtree holds a visible window-level overlay. Turn it on when the overhang must not overlap
    /// the neighbour at all and the row should space around the pill instead. Ignored inline.
    /// </summary>
    public bool ReserveOverlaySpace
    {
        get => _reserveOverlaySpace;
        set
        {
            if (_reserveOverlaySpace == value)
                return;
            _reserveOverlaySpace = value;
            Invalidate();
            if (Child is not null)
                RequestHostLayout();
        }
    }

    /// <summary>Optional glyph painted alongside the text (inline pills only). Null keeps the text-only pill.</summary>
    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            Invalidate();
            // Presence changes both the width and the pill height, so relayout unless both axes are pinned.
            if (Child is null && !(HasExplicitWidth && HasExplicitHeight))
                RequestHostLayout();
        }
    }

    /// <summary>Whether <see cref="Icon"/> sits before (Leading) or after (Trailing) the text. Defaults to Leading.</summary>
    public Button.IconPlacement IconPosition
    {
        get => _iconPosition;
        set
        {
            if (_iconPosition == value)
                return;
            _iconPosition = value;
            Invalidate(); // reorder only — no size change
        }
    }

    /// <summary>Glyph size in pixels; null tracks the badge size (Sm 12 / Md 14 / Lg 16).</summary>
    public float? IconSize
    {
        get => _iconSize;
        set
        {
            if (_iconSize == value)
                return;
            _iconSize = value;
            Invalidate();
            if (Child is null && !(HasExplicitWidth && HasExplicitHeight))
                RequestHostLayout();
        }
    }

    private float EffectiveIconSize => _iconSize ?? IconSizeFor(Size);

    [ThemeExempt(
        "spec'd size-scaled icon trio — status.md Badge anatomy: 'Optional icon: size-scaled — Sm 12px / Md 14px / "
            + "Lg 16px, overridable via IconSize'; no icon-size token exists and §8's 16px in-control size only covers Lg"
    )]
    private static float IconSizeFor(BadgeSize size) =>
        size switch
        {
            BadgeSize.Sm => 12f,
            BadgeSize.Lg => 16f,
            _ => 14f,
        };

    protected override BoxStyle ComputeBoxStyle()
    {
        // Overlay mode: chrome-free wrapper. No background/radius (nothing may
        // paint behind the child, and rounding + child clip would capsule-clip
        // it); ClipChildren=false because the struct defaults it to true, which
        // would clip the child's own drop shadow at the Badge box.
        if (Child is not null)
            return new BoxStyle { ClipChildren = false };

        var (bg, _, border) = GetColors();
        // Pill shape — radius = half the badge height, capped at the pill sentinel for full
        // capsule on any reasonable height.
        return new BoxStyle
        {
            Background = bg.A > 0 ? bg : null,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = new CornerRadius(ThemeTokens.RadiusPill),
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (Child is not null)
            return;
        bool hasText = !string.IsNullOrEmpty(Text);
        bool hasIcon = Icon.HasValue;
        if (!hasText && !hasIcon)
            return;

        var (_, fg, _) = GetColors();
        var fontSize = FontSizeFor(Size);
        float iconSize = EffectiveIconSize;

        float tw = 0f,
            th = 0f;
        if (hasText)
            (tw, th) = ThemeRenderer.MeasureText(ctx, Text, fontSize, fontWeight: Tokens.FontWeightBold);

        // Lay out icon + text as one centred group (mirrors Button.OnPaintContent).
        float iconW = hasIcon ? iconSize : 0f;
        float gap = hasIcon && hasText ? IconTextGap : 0f;
        // A pill arranged narrower than its content ends the text with an ellipsis, half its padding kept on each side.
        float room = MathF.Max(0f, contentArea.Width - PaddingFor(Size).X - iconW - gap);
        bool trim = tw > room;
        if (trim)
            tw = room;
        float groupW = iconW + gap + tw;
        float startX = contentArea.X + (contentArea.Width - groupW) / 2f;
        float iconX = IconPosition == Button.IconPlacement.Leading ? startX : startX + tw + gap;
        float textX = IconPosition == Button.IconPlacement.Leading ? startX + iconW + gap : startX;

        if (Icon is { } icon)
        {
            float iconY = contentArea.Y + (contentArea.Height - iconSize) / 2f;
            IconPainter.Stroke(ctx, icon, iconX, iconY, iconSize, fg);
        }
        if (hasText)
        {
            float textY = contentArea.Y + (contentArea.Height - th) / 2f;
            // SemiBold matches font-semibold in the web spec.
            ctx.DrawText(
                Text,
                Tokens.FontFamily,
                fontSize,
                fontStyle: 1,
                fg,
                textX,
                textY,
                tw + 1,
                th + 1,
                hAlign: 0,
                vAlign: 0,
                trim: trim
            );
        }
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        if (Child is not { } child || !BadgeVisible)
            return;
        if (!Dot && string.IsNullOrEmpty(Text))
            return;

        var (w, h) = OverlaySize();
        // Anchors derive from the child's arranged rect — never this control's
        // bounds (a parent may arrange the Badge larger than the child) and never
        // contentArea (inset by Padding/border).
        var (ax, ay) = AnchorPoint(child);
        float x = ax - w / 2f + OffsetX;
        float y = ay - h / 2f + OffsetY;

        var (bg, fg, border) = GetColors();
        // Separating ring in the surrounding background so the overlay reads on
        // a same-color child (default Primary badge on a Primary button/avatar).
        const float ring = 2f;
        var ringColor = GetInheritedBackground();
        if (Dot)
        {
            if (bg.A > 0)
            {
                ctx.FillEllipse(x - ring, y - ring, w + ring * 2, h + ring * 2, ringColor);
                ctx.FillEllipse(x, y, w, h, bg);
            }
            if (border is { } dotBorder)
                ctx.DrawEllipse(x, y, w, h, dotBorder, 1f);
            return;
        }

        float radius = h / 2f; // capsule
        if (bg.A > 0)
        {
            ctx.FillRoundedRect(x - ring, y - ring, w + ring * 2, h + ring * 2, radius + ring, ringColor);
            ctx.FillRoundedRect(x, y, w, h, radius, bg);
        }
        if (border is { } pillBorder)
            ctx.DrawRoundedRect(x, y, w, h, radius, pillBorder, 1f);
        ctx.DrawText(Text, Tokens.FontFamily, FontSizeFor(Size), fontStyle: 1, fg, x, y, w, h, hAlign: 1, vAlign: 1);
    }

    [ThemeExempt("controller pre-ruled (8.2a canon): the Badge overlay dot 8/10/12 size trio is intrinsic design geometry")]
    private static float DotDiameterFor(BadgeSize size) =>
        size switch
        {
            BadgeSize.Sm => 8f,
            BadgeSize.Lg => 12f,
            _ => 10f,
        };

    // Ctx-less on purpose: MeasureOverride (overhang reservation) has no IDrawingContext, and
    // OnPaintForeground (the actual paint) shares this same call — one size source so
    // reservation and paint can never disagree on the overlay's footprint.
    private (float W, float H) OverlaySize()
    {
        if (Dot)
        {
            float d = DotDiameterFor(Size);
            return (d, d);
        }

        var fontSize = FontSizeFor(Size);
        var (padX, padY) = PaddingFor(Size);
        // The bold convention split applies (measure weight>=600, draw fontStyle bit).
        var (tw, th) = ThemeRenderer.MeasureText(Text, fontSize, fontWeight: Tokens.FontWeightBold);
        float h = MathF.Ceiling(th) + padY * 2;
        // Half the inline horizontal padding (padX total = padX/2 per side): the
        // inline values suit standalone pills and would defeat the circle rule.
        // Min-width = height keeps single digits circular (the NotificationBell /
        // MUI count-badge shape).
        float w = MathF.Ceiling(tw) + padX;
        return (Math.Max(w, h), h);
    }

    /// <summary>
    /// Per-side overhang reserved for the overlay when <see cref="ReserveOverlaySpace"/> is on —
    /// zero on every side otherwise (the default, zero-footprint behavior). Reserved only on the
    /// sides <see cref="Position"/>'s anchor actually touches, sized from the SAME <see cref="OverlaySize"/>
    /// paint uses, plus the 2px separating ring and the absolute offset (a conservative reservation
    /// that never clips regardless of offset direction).
    /// </summary>
    private (int Left, int Top, int Right, int Bottom) OverlayOverhang()
    {
        if (!ReserveOverlaySpace || Child is null)
            return (0, 0, 0, 0);
        if (!Dot && string.IsNullOrEmpty(Text))
            return (0, 0, 0, 0);

        var (w, h) = OverlaySize();
        const float ring = 2f;
        int horizontal = (int)MathF.Ceiling(w / 2f + ring + MathF.Abs(OffsetX));
        int vertical = (int)MathF.Ceiling(h / 2f + ring + MathF.Abs(OffsetY));

        return Position switch
        {
            BadgePosition.TopLeft => (horizontal, vertical, 0, 0),
            BadgePosition.Top => (0, vertical, 0, 0),
            BadgePosition.TopRight => (0, vertical, horizontal, 0),
            BadgePosition.Right => (0, 0, horizontal, 0),
            BadgePosition.BottomRight => (0, 0, horizontal, vertical),
            BadgePosition.Bottom => (0, 0, 0, vertical),
            BadgePosition.BottomLeft => (horizontal, 0, 0, vertical),
            BadgePosition.Left => (horizontal, 0, 0, 0),
            _ => (0, vertical, horizontal, 0),
        };
    }

    private (float X, float Y) AnchorPoint(Control child)
    {
        float l = child.X;
        float t = child.Y;
        float r = child.X + child.Width;
        float b = child.Y + child.Height;
        float cx = l + child.Width / 2f;
        float cy = t + child.Height / 2f;
        return Position switch
        {
            BadgePosition.TopLeft => (l, t),
            BadgePosition.Top => (cx, t),
            BadgePosition.TopRight => (r, t),
            BadgePosition.Right => (r, cy),
            BadgePosition.BottomRight => (r, b),
            BadgePosition.Bottom => (cx, b),
            BadgePosition.BottomLeft => (l, b),
            BadgePosition.Left => (l, cy),
            _ => (r, t),
        };
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (Child is { } child)
        {
            // Per-axis resolution (the Animate pattern) — a partial explicit size
            // keeps the other axis tracking the child.
            var desired = child.Measure(available);
            var (left, top, right, bottom) = OverlayOverhang();
            return new Layout.Size(
                HasExplicitWidth ? AuthoredWidth : desired.Width + left + right,
                HasExplicitHeight ? AuthoredHeight : desired.Height + top + bottom
            );
        }

        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(AuthoredWidth, AuthoredHeight);

        var fontSize = FontSizeFor(Size);
        var (padX, padY) = PaddingFor(Size);

        bool hasText = !string.IsNullOrEmpty(Text);
        bool hasIcon = Icon.HasValue;
        if (!hasText && !hasIcon)
            return new Layout.Size(padX * 2, (int)fontSize + padY * 2);

        float iconSize = EffectiveIconSize;
        float tw = 0f,
            th = 0f;
        if (hasText)
            (tw, th) = ThemeRenderer.MeasureText(Text, fontSize, fontWeight: Tokens.FontWeightBold);

        float iconW = hasIcon ? iconSize : 0f;
        float gap = hasIcon && hasText ? IconTextGap : 0f;
        float contentW = iconW + gap + tw;
        float contentH = System.Math.Max(hasText ? th : 0f, hasIcon ? iconSize : 0f);

        return new Layout.Size(
            HasExplicitWidth ? AuthoredWidth : (int)System.Math.Ceiling(contentW) + padX * 2,
            HasExplicitHeight ? AuthoredHeight : (int)System.Math.Ceiling(contentH) + padY * 2
        );
    }

    // Arrange the wrapped child at its own desired size, offset by the reserved
    // left/top overhang (zero unless ReserveOverlaySpace is on). ContainerControl's
    // default layout fills children to the wrapper bounds, which detaches the anchor
    // from the visible child when a stretching parent inflates the Badge (the
    // Animate.PerformLayout precedent). AnchorPoint reads the child's arranged rect,
    // so shifting the child here moves the overlay's anchor with it automatically.
    public override void PerformLayout()
    {
        if (Child is not { } child)
            return;
        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;
        }
        else if (Handle == IntPtr.Zero)
        {
            return;
        }

        var (left, top, _, _) = OverlayOverhang();
        var desired = child.Measure(new Layout.Size(Width, Height));
        child.ArrangeOverride(new Layout.Rectangle(left, top, desired.Width, desired.Height));
    }

    // Cap to the measured (or explicit) size so a stretching parent can't spread
    // the wrapper into empty hit-test area — the NotificationBell/Avatar self-cap.
    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        if (Child is null)
        {
            base.ArrangeOverride(bounds);
            return;
        }

        var desired = Measure(new Layout.Size(bounds.Width, bounds.Height));
        base.ArrangeOverride(
            new Layout.Rectangle(
                bounds.X,
                bounds.Y,
                Math.Min(bounds.Width, desired.Width),
                Math.Min(bounds.Height, desired.Height)
            )
        );
    }

    private (Color bg, Color fg, Color? border) GetColors() =>
        Variant switch
        {
            BadgeVariant.Default => (Tokens.Primary.Base, Tokens.Primary.Foreground, null),
            // Surface3, not Surface2 — Surface2 == SurfaceOverlay in dark, so the pill vanishes inside popovers/menus.
            BadgeVariant.Secondary => (Tokens.Surface3, Tokens.Foreground, null),
            BadgeVariant.Destructive => (Tokens.Destructive.Base, Tokens.Destructive.Foreground, null),
            BadgeVariant.Outline => (Color.Transparent, Tokens.Foreground, Tokens.Border),
            _ => AccentBadgeColors(Variant),
        };

    private static (Color bg, Color fg, Color? border) AccentBadgeColors(BadgeVariant variant)
    {
        var accent = VariantToAccent(variant);
        var bg = AccentPalette.Shade(accent, 500);
        // §3.4 on-color-foreground rule: light text on mid/dark hues, dark text
        // on the luminous ones (amber/yellow/lime) — never authored hues.
        var fg = ColorHelper.GetContrastForeground(bg);
        return (bg, fg, null);
    }

    private static AccentPreset VariantToAccent(BadgeVariant v) =>
        v switch
        {
            BadgeVariant.Red => AccentPreset.Red,
            BadgeVariant.Orange => AccentPreset.Orange,
            BadgeVariant.Amber => AccentPreset.Amber,
            BadgeVariant.Yellow => AccentPreset.Yellow,
            BadgeVariant.Lime => AccentPreset.Lime,
            BadgeVariant.Green => AccentPreset.Green,
            BadgeVariant.Emerald => AccentPreset.Emerald,
            BadgeVariant.Teal => AccentPreset.Teal,
            BadgeVariant.Cyan => AccentPreset.Cyan,
            BadgeVariant.Sky => AccentPreset.Sky,
            BadgeVariant.Blue => AccentPreset.Blue,
            BadgeVariant.Indigo => AccentPreset.Indigo,
            BadgeVariant.Violet => AccentPreset.Violet,
            BadgeVariant.Purple => AccentPreset.Purple,
            BadgeVariant.Fuchsia => AccentPreset.Fuchsia,
            BadgeVariant.Pink => AccentPreset.Pink,
            BadgeVariant.Rose => AccentPreset.Rose,
            _ => AccentPreset.Blue,
        };

    private static float FontSizeFor(BadgeSize size) =>
        size switch
        {
            BadgeSize.Sm => Tokens.FontSizeCaption,
            BadgeSize.Md => Tokens.FontSizeSmall,
            BadgeSize.Lg => Tokens.FontSizeEmphasis,
            _ => Tokens.FontSizeSmall,
        };

    private static (int X, int Y) PaddingFor(BadgeSize size) =>
        size switch
        {
            BadgeSize.Sm => (8, 0),
            BadgeSize.Md => (10, 2),
            BadgeSize.Lg => (12, 4),
            _ => (10, 2),
        };
}
