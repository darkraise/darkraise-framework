using System.Numerics;
using Darkraise.Css.Values;

namespace Darkraise.Layout.Painting;

/// <summary>
/// The area of a <c>polygon()</c> or <c>path()</c>: closed outlines of straight lines, a curve cut finely enough to stay smooth
/// where a page is magnified.
/// </summary>
public sealed class DisplayShape
{
    // What a path adds past it is left out.
    internal const int MaxPoints = 100_000;

    private const float CurveScale = 4;

    private readonly SvgOutline _outline = new(MaxPoints) { Scale = CurveScale };
    private readonly Vector2 _origin;

    private DisplayShape(DisplayRect box, bool isEvenOdd) => (_origin, IsEvenOdd) = (new Vector2(box.X, box.Y), isEvenOdd);

    /// <summary>The rectangle around the shape.</summary>
    public DisplayRect Bounds { get; private set; }

    /// <summary>Whether an area that outlines enclose twice is outside (<c>evenodd</c>), not inside as it is otherwise.</summary>
    public bool IsEvenOdd { get; }

    /// <summary>The corners of each outline, whose last one is joined with the first.</summary>
    public IReadOnlyList<IReadOnlyList<Vector2>> Outlines { get; private set; } = [];

    internal int PointCount => _outline.PointCount;

    internal static DisplayShape Of(CssFunctionValue value, in CssLengthContext lengths, DisplayRect box)
    {
        IReadOnlyList<CssValue> arguments = value.Arguments;
        bool isEvenOdd = arguments[0] is CssKeyword;
        var shape = new DisplayShape(box, isEvenOdd);
        if (arguments[^1] is CssString path)
        {
            lengths.Meter?.Step(path.Text.Length);
            shape._outline.Path(path.Text);
        }
        else
        {
            lengths.Meter?.Step(arguments.Count);
            for (int i = isEvenOdd ? 1 : 0; i < arguments.Count; i++)
            {
                IReadOnlyList<CssValue> corner = ((CssValueList)arguments[i]).Items;
                var at = new Vector2(
                    (float)((CssNumeric)corner[0]).Resolve(lengths, box.Width),
                    (float)((CssNumeric)corner[1]).Resolve(lengths, box.Height)
                );
                if (i == (isEvenOdd ? 1 : 0))
                    shape._outline.MoveTo(at);
                else
                    shape._outline.LineTo(at);
            }
            shape._outline.Close();
        }
        shape.Measure();
        return shape;
    }

    private void Measure()
    {
        var outlines = new List<IReadOnlyList<Vector2>>();
        var from = new Vector2(float.PositiveInfinity);
        var to = new Vector2(float.NegativeInfinity);
        for (int i = 0; i < _outline.Mark.Line; i++)
        {
            // Points that are no numbers are left out, which can be all of a line.
            if (_outline.LineOf(i) is not { IsEmpty: false } line)
                continue;
            Vector2[] points = line.ToArray();
            for (int k = 0; k < points.Length; k++)
            {
                points[k] += _origin;
                from = Vector2.Min(from, points[k]);
                to = Vector2.Max(to, points[k]);
            }
            outlines.Add(points);
        }
        Outlines = outlines;
        Bounds =
            from.X <= to.X
                ? new DisplayRect(from.X, from.Y, to.X - from.X, to.Y - from.Y)
                : new DisplayRect(_origin.X, _origin.Y, 0, 0);
    }

    internal bool Contains(float x, float y) =>
        Bounds.Contains(x, y) && _outline.Fills(default, _outline.Mark, IsEvenOdd, new Vector2(x, y) - _origin);
}
