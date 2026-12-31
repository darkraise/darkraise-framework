using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// Scroll anchoring (CSS Scroll Anchoring 1) for what arrives after a page was shown: when an image gets its size or a sheet
// its rules above what the user reads, the page scrolls by as much as that moved.
public sealed partial class WebPage
{
    // Something arrived since the last layout that moves what is around it.
    private bool _movesContent;

    // What the address or a link named last while files arrive, and where the page was scrolled to for it.
    private (HtmlElement Target, float X, float Y)? _fragmentAt;

    // The first element that begins in the view, or else the innermost one that reaches into it, and where it stands.
    private (HtmlElement Element, float Y)? FindAnchor(Load page)
    {
        bool moves = _movesContent;
        _movesContent = false;
        // As Chrome does until the page is there, unless something else scrolled it: it may be long enough only now.
        if (moves && _fragmentAt is var (target, x, y) && (x, y) == (_scrollX, _scrollY))
        {
            (_scrollTarget, _scrollTargetIsFragment) = (target, true);
            return null;
        }
        if (
            !moves
            || _layout is not { } layout
            || layout.ScrollY <= 0
            || _restoring is not null
            || _scrollTarget is not null
            || IsGliding
            || page.Document.DocumentElement is not { } root
        )
            return null;
        HtmlElement? anchor = null;
        for (HtmlElement? within = root; within is not null; )
        {
            HtmlElement? next = null;
            foreach (HtmlElement child in within.ChildNodes.OfType<HtmlElement>())
            {
                if (
                    layout.BorderBox(child) is not { } box
                    || box.Bottom <= 0
                    || box.Y >= layout.ViewportHeight
                    || box.Right <= 0
                    || box.X >= layout.ViewportWidth
                    || layout.BoxOf(child) is not { IsOutOfFlow: false, Position: not "sticky" }
                )
                    continue;
                if (box.Y >= 0)
                    return (child, box.Y);
                next = child;
                break;
            }
            within = next;
            anchor = next ?? anchor;
        }
        return anchor is not null && layout.BorderBox(anchor) is { } at ? (anchor, at.Y) : null;
    }

    private void KeepAnchor((HtmlElement Element, float Y)? anchor)
    {
        if (anchor is not var (element, before) || _layout is not { } layout || layout.BorderBox(element) is not { } box)
            return;
        float moved = box.Y - before;
        if (Math.Abs(moved) < 0.5f)
            return;
        layout.ScrollTo(null, _scrollX, _scrollY + moved);
        (_scrollX, _scrollY) = (layout.ScrollX, layout.ScrollY);
        _paintDirty = true;
    }
}
