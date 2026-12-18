using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Win32UI.Controls.Web;

// Overlay scrollbars take no layout space, so the page's viewport equals Chrome's (D15). Sizes are in device-independent
// pixels and divided by the zoom, so a bar looks the same at every zoom; positions are CSS pixels of the display list.
internal static class OverlayScrollbar
{
    internal const float Thickness = 6;
    internal const float HoverThickness = 10;
    internal const float Inset = 2;
    internal const float MinimumThumb = 24;

    // The strip along a scrollport's edge where the pointer shows and grabs its bar.
    internal static DisplayRect Strip(DisplayRect port, bool vertical, float zoom)
    {
        float width = (HoverThickness + 2 * Inset) / zoom;
        return vertical
            ? new DisplayRect(port.Right - width, port.Y, Math.Min(width, port.Width), port.Height)
            : new DisplayRect(port.X, port.Bottom - width, port.Width, Math.Min(width, port.Height));
    }

    // The thumb of one axis, or null when nothing scrolls on it. The vertical bar stops short of the horizontal one's
    // strip when both show.
    internal static DisplayRect? Thumb(
        DisplayRect port,
        float scroll,
        float scrollSize,
        bool vertical,
        bool otherAxisScrolls,
        float zoom,
        bool hovered
    )
    {
        float portLength = vertical ? port.Height : port.Width;
        if (scrollSize <= portLength + 0.5f || portLength <= 0)
            return null;
        float inset = Inset / zoom;
        float thickness = (hovered ? HoverThickness : Thickness) / zoom;
        float reserve = otherAxisScrolls ? (HoverThickness + 2 * Inset) / zoom : 0;
        float track = portLength - 2 * inset - reserve;
        if (track <= 0)
            return null;
        float length = Math.Clamp(track * portLength / scrollSize, Math.Min(MinimumThumb / zoom, track), track);
        float fraction = Math.Clamp(scroll / (scrollSize - portLength), 0, 1);
        float along = inset + (track - length) * fraction;
        return vertical
            ? new DisplayRect(port.Right - inset - thickness, port.Y + along, thickness, length)
            : new DisplayRect(port.X + along, port.Bottom - inset - thickness, length, thickness);
    }
}

// When each scrollbar shows: while its box scrolls and for a second after, always while the pointer is over its strip,
// and always when forced (a capture state). The page's bars are keyed by null.
internal sealed class WebScrollbars
{
    internal static readonly TimeSpan Linger = TimeSpan.FromSeconds(1);

    private static readonly object Page = new();

    private readonly Dictionary<object, TimeSpan> _shownUntil = new(ReferenceEqualityComparer.Instance);
    private object? _hovered;

    internal bool ForceVisible { get; set; }

    internal void Scrolled(HtmlElement? container, TimeSpan now) => _shownUntil[container ?? Page] = now + Linger;

    // The box whose strip the pointer is over: a scroll container, or null with page true for the page's own bars.
    internal void PointerOver(HtmlElement? container, bool page) => _hovered = container ?? (page ? Page : null);

    internal bool IsHovered(HtmlElement? container) => _hovered is not null && ReferenceEquals(_hovered, container ?? Page);

    internal bool IsVisible(HtmlElement? container, TimeSpan now) =>
        ForceVisible || IsHovered(container) || (_shownUntil.TryGetValue(container ?? Page, out TimeSpan until) && now < until);

    // When a bar shown by scrolling hides next, so the host can repaint then; null when none will.
    internal TimeSpan? NextChangeAt(TimeSpan now)
    {
        TimeSpan? next = null;
        foreach (TimeSpan until in _shownUntil.Values)
            if (until > now && (next is null || until < next))
                next = until;
        return next;
    }
}
