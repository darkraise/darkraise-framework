namespace Darkraise.Win32UI.Controls;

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
    }

    private int _unreadCount;

    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (_unreadCount == value)
                return;
            _unreadCount = value;
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new() { Radius = new CornerRadius(9999), Background = IsHovered ? Tokens.Surface2 : Color.Transparent };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        int cx = contentArea.X + contentArea.Width / 2;
        int cy = contentArea.Y + contentArea.Height / 2;
        const float iconSize = 20f;
        IconPainter.Stroke(ctx, IconKind.Bell, cx - iconSize / 2f, cy - iconSize / 2f, iconSize, Tokens.Foreground);

        if (UnreadCount > 0)
        {
            string txt = UnreadCount > 99 ? "99+" : UnreadCount.ToString();
            // Badge at top-right
            int badgeSize = txt.Length > 1 ? 18 : 14;
            int bx = cx + 6;
            int by = cy - 12;
            ctx.FillRoundedRect(bx, by, badgeSize, 14, 9999, Tokens.Destructive.Base);
            ctx.DrawText(
                txt,
                Tokens.FontFamily,
                9f,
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
        new(HasExplicitWidth ? Width : 36, HasExplicitHeight ? Height : 36);

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // Fixed bell glyph centred in its box; cap to the natural 36x36 (or explicit size)
        // so a stretching parent can't spread it into a wide hover pill.
        int w = HasExplicitWidth ? Width : 36;
        int h = HasExplicitHeight ? Height : 36;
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
}
