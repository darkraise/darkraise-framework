using Darkraise.Layout;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Smooth scrolling (CSSOM View): the page and each scroll container glide to where they are sent, a step at each update, so
// that a script's scroll events, observers and frames see the offsets that are painted.
public sealed partial class WebPage
{
    // How long a glide lasts goes by the square root of its distance, as in Chrome.
    private const double SecondsPerRoot = 1.0 / 60;
    private const double LongestGlide = 1.2;

    private readonly record struct Glide(
        (float X, float Y) From,
        (float X, float Y) To,
        (float X, float Y) Last,
        TimeSpan Start,
        TimeSpan Duration
    );

    private readonly Dictionary<HtmlElement, Glide> _glides = new(ReferenceEqualityComparer.Instance);
    private Glide? _pageGlide;

    private bool IsGliding => _pageGlide is not null || _glides.Count > 0;

    private bool IsSmooth(HtmlElement? element, ScrollBehavior behavior)
    {
        if (_prefersReducedMotion || behavior == ScrollBehavior.Instant)
            return false;
        return behavior == ScrollBehavior.Smooth
            || (element ?? _current?.Document.DocumentElement) is { } box
                && _current!.Styles.StyleOf(box)?.GetPropertyValue("scroll-behavior") == "smooth";
    }

    // Null for the page.
    private (float X, float Y) OffsetOf(DocumentLayout layout, HtmlElement? element) =>
        element is null ? (_scrollX, _scrollY)
        : layout.ScrollerOf(element) is { } box ? (box.ScrollX, box.ScrollY)
        : default;

    // Placing the boxes takes a walk over all of them: one of several scrolls leaves that to DocumentLayout.Moved.
    private void ScrollBox(DocumentLayout layout, HtmlElement? element, float x, float y, bool places = true)
    {
        if (element is null)
            ScrollPage(layout, x, y, places);
        else
            ScrollElement(layout, element, x, y, places);
    }

    private void ScrollBox(DocumentLayout layout, HtmlElement? element, float x, float y, ScrollBehavior behavior)
    {
        (float X, float Y) before = OffsetOf(layout, element);
        ScrollBox(layout, element, x, y);
        if (IsSmooth(element, behavior))
            GlideFrom(layout, element, before);
        else
            StopGlide(element);
    }

    // Takes a box that was just scrolled back to where it was, to go from there step by step.
    private void GlideFrom(DocumentLayout layout, HtmlElement? element, (float X, float Y) from)
    {
        (float X, float Y) to = OffsetOf(layout, element);
        if (to == from)
        {
            StopGlide(element);
            return;
        }
        ScrollBox(layout, element, from.X, from.Y);
        Glide? running =
            element is null ? _pageGlide
            : _glides.TryGetValue(element, out Glide found) ? found
            : null;
        // One sent to the same place again goes on.
        if (running is { } glide && glide.To == to && glide.Last == from)
            return;
        double distance = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        var duration = TimeSpan.FromSeconds(Math.Min(Math.Sqrt(distance) * SecondsPerRoot, LongestGlide));
        SetGlide(element, new Glide(from, to, OffsetOf(layout, element), _host.Now, duration));
    }

    private void SetGlide(HtmlElement? element, Glide glide)
    {
        if (element is null)
            _pageGlide = glide;
        else
            _glides[element] = glide;
    }

    private void StopGlide(HtmlElement? element)
    {
        if (element is null)
            _pageGlide = null;
        else
            _glides.Remove(element);
    }

    private void StopGlides()
    {
        _pageGlide = null;
        _glides.Clear();
    }

    private void AdvanceGlides()
    {
        if (!IsGliding || _layout is not { } layout)
            return;
        if (_pageGlide is { } page)
            Advance(layout, null, page);
        if (_glides.Count > 0)
            foreach ((HtmlElement element, Glide glide) in _glides.ToList())
                Advance(layout, element, glide);
        layout.Moved();
    }

    private void Advance(DocumentLayout layout, HtmlElement? element, Glide glide)
    {
        // The user, or a layout with less to scroll, moved it since: that is where it stays.
        if (OffsetOf(layout, element) != glide.Last)
        {
            StopGlide(element);
            return;
        }
        double part = (_host.Now - glide.Start) / glide.Duration;
        if (part >= 1)
        {
            ScrollBox(layout, element, glide.To.X, glide.To.Y, places: false);
            StopGlide(element);
            return;
        }
        float way = (float)Eased(part);
        ScrollBox(
            layout,
            element,
            glide.From.X + (glide.To.X - glide.From.X) * way,
            glide.From.Y + (glide.To.Y - glide.From.Y) * way,
            places: false
        );
        SetGlide(element, glide with { Last = OffsetOf(layout, element) });
    }

    // A quick start and a long end, near Chrome's: cubic-bezier(1/3, 0, 0, 1).
    private static double Eased(double part)
    {
        double low = 0;
        double high = 1;
        for (int i = 0; i < 24; i++)
        {
            double middle = (low + high) / 2;
            if (middle * (1 - middle) * (1 - middle) + middle * middle * middle < part)
                low = middle;
            else
                high = middle;
        }
        return low * low * (3 - 2 * low);
    }
}
