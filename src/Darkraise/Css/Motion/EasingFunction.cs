using Darkraise.Css.Values;

namespace Darkraise.Css.Motion;

/// <summary>Timing functions (CSS Easing 2): how far along the values of an animation are at a part of its time.</summary>
internal static class EasingFunction
{
    // Below what a colour or a pixel shows, at any size a page has.
    private const double Precision = 1e-9;

    // Before is whether the time is still before what it eases, or after it on the way back: a step at its start is yet to
    // come then (CSS Easing 2 §2.3.1).
    internal static double Ease(CssValue? easing, double x, bool before = false) =>
        easing switch
        {
            CssKeyword { Name: "linear" } => x,
            CssKeyword { Name: "ease-in" } => Bezier(0.42, 0, 1, 1, x),
            CssKeyword { Name: "ease-out" } => Bezier(0, 0, 0.58, 1, x),
            CssKeyword { Name: "ease-in-out" } => Bezier(0.42, 0, 0.58, 1, x),
            CssKeyword { Name: "step-start" } => Steps(1, "start", x, before),
            CssKeyword { Name: "step-end" } => Steps(1, "end", x, before),
            CssFunctionValue { Name: "cubic-bezier", Arguments: var a } => Bezier(
                Number(a[0]),
                Number(a[1]),
                Number(a[2]),
                Number(a[3]),
                x
            ),
            CssFunctionValue { Name: "steps", Arguments: var a } => Steps(
                Number(a[0]),
                a.Count > 1 && a[1] is CssKeyword position ? position.Name : "end",
                x,
                before
            ),
            CssFunctionValue { Name: "linear", Arguments: var points } => Linear(points, x),
            _ => Bezier(0.25, 0.1, 0.25, 1, x),
        };

    private static double Number(CssValue value) => ((CssNumeric)value).Resolve(default, 0);

    private static double Bezier(double x1, double y1, double x2, double y2, double x)
    {
        if (x is <= 0 or >= 1)
            return Math.Clamp(x, 0, 1);
        double low = 0;
        double high = 1;
        double t = x;
        for (int i = 0; i < 64; i++)
        {
            double error = At(x1, x2, t) - x;
            if (Math.Abs(error) < Precision)
                break;
            if (error < 0)
                low = t;
            else
                high = t;
            double slope = Slope(x1, x2, t);
            double next = slope > 1e-6 ? t - error / slope : double.NaN;
            t = next > low && next < high ? next : (low + high) / 2;
        }
        return At(y1, y2, t);
    }

    private static double At(double p1, double p2, double t) =>
        ((1 - 3 * p2 + 3 * p1) * t + (3 * p2 - 6 * p1)) * t * t + 3 * p1 * t;

    private static double Slope(double p1, double p2, double t) =>
        (3 * (1 - 3 * p2 + 3 * p1) * t + 2 * (3 * p2 - 6 * p1)) * t + 3 * p1;

    private static double Steps(double count, string position, double x, bool before)
    {
        double step = Math.Floor(x * count + Precision);
        if (position is "start" or "jump-start" or "jump-both")
            step++;
        if (before && x * count % 1 == 0)
            step--;
        double jumps = position switch
        {
            "jump-none" => count - 1,
            "jump-both" => count + 1,
            _ => count,
        };
        return Math.Clamp(step, 0, jumps) / jumps;
    }

    // The points stand in the order of their places, which the grammar gave them all.
    private static double Linear(IReadOnlyList<CssValue> points, double x)
    {
        double at = x * 100;
        int low = 0;
        int high = points.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (Point(middle).At <= at)
                low = middle;
            else
                high = middle - 1;
        }
        low = Math.Min(low, points.Count - 2);
        (double from, double start) = Point(low);
        (double to, double end) = Point(low + 1);
        return end <= start ? to : from + (to - from) * (at - start) / (end - start);

        (double Output, double At) Point(int i)
        {
            IReadOnlyList<CssValue> parts = ((CssValueList)points[i]).Items;
            return (Number(parts[0]), ((CssNumericLiteral)parts[1]).Value);
        }
    }
}
