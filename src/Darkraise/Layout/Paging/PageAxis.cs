using System.Numerics;
using Darkraise.Css;
using Darkraise.Layout.Painting;

namespace Darkraise.Layout.Paging;

/// <summary>
/// Which way the pages of a document follow each other on its sheet. Their ends are places along that way, which begin at the
/// top of the sheet for horizontal lines, at its right edge for vertical-rl and at its left one for vertical-lr.
/// </summary>
/// <param name="Mode">The writing mode of the document.</param>
/// <param name="Width">How wide the sheet of the first page is: pages of vertical-rl go on to places left of 0.</param>
internal readonly record struct PageAxis(WritingMode Mode, float Width)
{
    /// <summary>Whether the pages lie beside each other, since their lines are vertical.</summary>
    internal bool IsVertical => Mode != WritingMode.Horizontal;

    internal float PlaceOf(Vector2 point) =>
        Mode switch
        {
            WritingMode.VerticalRl => Width - point.X,
            WritingMode.VerticalLr => point.X,
            _ => point.Y,
        };

    /// <summary>The places a rectangle of the sheet reaches from and to.</summary>
    internal (float From, float To) SpanOf(DisplayRect rect) =>
        Mode switch
        {
            WritingMode.VerticalRl => (Width - rect.Right, Width - rect.X),
            WritingMode.VerticalLr => (rect.X, rect.Right),
            _ => (rect.Y, rect.Bottom),
        };

    /// <summary>The rectangle between two places.</summary>
    /// <param name="from">Where it begins.</param>
    /// <param name="to">Where it ends.</param>
    /// <param name="start">Where it begins along the lines: an x for horizontal ones, a y for vertical ones.</param>
    /// <param name="length">How long it is along the lines.</param>
    internal DisplayRect RectOf(float from, float to, float start, float length) =>
        Mode switch
        {
            WritingMode.VerticalRl => new DisplayRect(Width - to, start, to - from, length),
            WritingMode.VerticalLr => new DisplayRect(from, start, to - from, length),
            _ => new DisplayRect(start, from, length, to - from),
        };
}
