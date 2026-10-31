using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// The FR-UI-01 zoom ladder: 10%-3200% in geometric steps of roughly x1.25-x1.5 through the canonical
/// 25/50/100/200/400/800/1600/3200 stops (doc 12 §Canvas view math).
/// </summary>
public static class ZoomLadder
{
    // A scale that arrives one ulp off a rung must still be treated as being ON that rung, or Step
    // would hand back the rung it was given and the zoom would appear to stall.
    private const double Epsilon = 1e-9;

    public const double MinScale = 0.10;
    public const double MaxScale = 32.0;

    public static ImmutableArray<double> AllStops { get; } =
    [0.10, 0.125, 0.1667, 0.25, 0.3333, 0.50, 0.6667, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0, 6.0, 8.0, 12.0, 16.0, 24.0, 32.0];

    /// <summary>
    /// <paramref name="direction"/> rungs, signed: a whole rung COUNT, not merely a sign, so a wheel
    /// event carrying several notches moves several rungs. Each rung is taken strictly directionally
    /// rather than nearest-then-index: a nearest-based step from 0.12 rounds to 0.125 first and then
    /// steps to 0.1667, silently skipping the rung the user was heading for — which is why the walk is
    /// rung by rung rather than an index arithmetic shortcut. Saturates at the rails.
    ///
    /// A count of zero means no movement, and returns <paramref name="scale"/> untouched. It must not
    /// snap to the nearest rung: the wheel reducer calls in with whatever whole rungs a high-resolution
    /// event earned, and a sub-notch event earns none, so snapping would move a view the user did not
    /// ask to move. That leaves nothing needing a nearest-rung lookup, so the former Nearest helper —
    /// which had no caller but this one branch — is gone rather than left behind unreachable.
    /// </summary>
    public static double Step(double scale, int direction)
    {
        var current = scale;
        // Counted down from zero rather than up to Math.Abs(direction), because Math.Abs(int.MinValue)
        // throws; the saturation break bounds the loop long before the count is exhausted.
        for (var remaining = direction; remaining > 0; remaining--)
        {
            var next = UpOne(current);
            if (next == current)
                break;
            current = next;
        }
        for (var remaining = direction; remaining < 0; remaining++)
        {
            var next = DownOne(current);
            if (next == current)
                break;
            current = next;
        }
        return current;
    }

    private static double UpOne(double scale)
    {
        foreach (var stop in AllStops)
            if (stop > scale + Epsilon)
                return stop;
        return AllStops[^1];
    }

    private static double DownOne(double scale)
    {
        for (var i = AllStops.Length - 1; i >= 0; i--)
            if (AllStops[i] < scale - Epsilon)
                return AllStops[i];
        return AllStops[0];
    }

    /// <summary>Physical pixels left clear on every side of a fitted picture (v0.32, D77).</summary>
    public const int FitMarginPx = 12;

    /// <summary>
    /// Ctrl+0 and a document's first display: the exact scale at which the whole document fits inside
    /// <paramref name="viewport"/> less <see cref="FitMarginPx"/> on every side. Exact, not floored to a
    /// rung (v0.32, D77): flooring dropped the view a whole rung on a resize. The margin keeps the
    /// picture's edges off the canvas clip, where the marching ants lost half their stroke. The ladder
    /// still governs zoom steps, and <see cref="Step"/> steps from an off-ladder scale.
    /// </summary>
    public static double Fit(SizeI document, SizeI viewport)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(document.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(document.Height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewport.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewport.Height);

        double w = Math.Max(1, viewport.Width - 2 * FitMarginPx);
        double h = Math.Max(1, viewport.Height - 2 * FitMarginPx);
        double raw = Math.Min(w / document.Width, h / document.Height);
        return Math.Clamp(raw, MinScale, MaxScale);
    }

    /// <summary>
    /// The view origin, in document pixels, that centres <paramref name="document"/> at
    /// <paramref name="scale"/> in <paramref name="viewport"/>: screen = (document - origin) x scale.
    /// </summary>
    public static PointD CenteredOrigin(SizeI document, SizeI viewport, double scale) =>
        new((document.Width - viewport.Width / scale) / 2.0, (document.Height - viewport.Height / scale) / 2.0);

    /// <summary>
    /// The view that fits <paramref name="rect"/> in <paramref name="viewport"/> as <see cref="Fit"/> fits a
    /// document (same margin, same clamp) with the rectangle's centre at the viewport's centre.
    /// </summary>
    public static CanvasViewState ViewFor(RectI rect, SizeI viewport)
    {
        double scale = Fit(new SizeI(rect.Width, rect.Height), viewport);
        double centreX = rect.X + rect.Width / 2.0;
        double centreY = rect.Y + rect.Height / 2.0;
        return new CanvasViewState(
            scale,
            new PointD(centreX - viewport.Width / 2.0 / scale, centreY - viewport.Height / 2.0 / scale)
        );
    }
}
