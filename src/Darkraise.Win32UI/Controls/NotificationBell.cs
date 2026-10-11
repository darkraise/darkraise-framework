namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Header notification icon with an unread-count badge — mirrors the
/// web template's <c>&lt;NotificationBell&gt;</c>. Clicking opens a
/// <see cref="Popover"/> with the notification list.
/// </summary>
public class NotificationBell : Control
{
    public NotificationBell()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
        Focusable = true;
        // status.md §8: icon-only buttons require a tooltip naming the result.
        _tooltip = new Tooltip { Target = this, Text = "Notifications" };
    }

    // SF-21/§10: the bell was a silent tab stop — Enter/Space now fire OnClick.
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    private readonly Tooltip _tooltip;
    internal Tooltip TooltipForTest => _tooltip;
    private int _unreadCount;

    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (_unreadCount == value)
                return;
            _unreadCount = value;
            _tooltip.Text = value > 0 ? $"Notifications ({value} unread)" : "Notifications";
            Invalidate();
        }
    }

    // SF-21 (status.md): a 32x32 Cell square at RadiusMd — "the bell is not special enough for a
    // circle" — with host-relative hover/pressed steps and the §6 keyboard ring.
    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Radius = new CornerRadius(Tokens.RadiusMd),
            Background =
                IsPressed ? Tokens.PressStepFor(HostSurface)
                : IsHovered ? Tokens.HoverStepFor(HostSurface)
                : Color.Transparent,
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        int cx = contentArea.X + contentArea.Width / 2;
        int cy = contentArea.Y + contentArea.Height / 2;
        const float iconSize = 20f;
        IconPainter.Stroke(ctx, IconKind.Bell, cx - iconSize / 2f, cy - iconSize / 2f, iconSize, Tokens.Foreground);

        if (UnreadCount > 0)
        {
            string txt = UnreadCount > 99 ? "99+" : UnreadCount.ToString(CultureInfo.CurrentCulture);
            // Badge at top-right
            int badgeSize = txt.Length > 1 ? 18 : 14;
            int bx = cx + 6;
            int by = cy - 12;
            ctx.FillRoundedRect(bx, by, badgeSize, 14, ThemeTokens.RadiusPill, Tokens.Destructive.Base);
            ctx.DrawText(
                txt,
                Tokens.FontFamily,
                Tokens.FontSizeCaption,
                fontStyle: 1,
                Tokens.Destructive.Foreground,
                bx,
                by,
                badgeSize,
                14,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? AuthoredWidth : Tokens.Cell, HasExplicitHeight ? AuthoredHeight : Tokens.Cell);

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // Fixed bell glyph centred in its box; cap to the natural Cell square (or explicit size)
        // so a stretching parent can't spread it into a wide hover pill.
        int w = HasExplicitWidth ? Width : Tokens.Cell;
        int h = HasExplicitHeight ? Height : Tokens.Cell;
        base.ArrangeOverride(new Layout.Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, w), Math.Min(bounds.Height, h)));
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected override void OnDisposing()
    {
        _tooltip.Dispose();
        base.OnDisposing();
    }
}
