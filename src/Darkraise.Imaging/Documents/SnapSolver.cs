using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

public readonly record struct SnapTargets(bool Guides, bool Grid, bool CanvasEdges)
{
    public static SnapTargets All => new(true, true, true);
    public static SnapTargets None => new(false, false, false);
}

public readonly record struct SnapResult(PointD Point, bool SnappedX, bool SnappedY);

public static class SnapSolver
{
    public static SnapResult Snap(
        PointD point,
        double toleranceDocumentPx,
        SizeI canvasSize,
        ImmutableArray<Guide> guides,
        int gridSpacingDocumentPx,
        SnapTargets targets
    )
    {
        var (x, snappedX) = SnapAxis(
            point.X,
            toleranceDocumentPx,
            CandidatesX(point.X, canvasSize, guides, gridSpacingDocumentPx, targets)
        );
        var (y, snappedY) = SnapAxis(
            point.Y,
            toleranceDocumentPx,
            CandidatesY(point.Y, canvasSize, guides, gridSpacingDocumentPx, targets)
        );
        return new SnapResult(new PointD(x, y), snappedX, snappedY);
    }

    private static (double Value, bool Snapped) SnapAxis(
        double value,
        double tolerance,
        IEnumerable<double> candidates
    )
    {
        var best = value;
        var bestDistance = double.PositiveInfinity;
        var snapped = false;
        foreach (var candidate in candidates)
        {
            var distance = Math.Abs(candidate - value);
            if (distance <= tolerance && distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
                snapped = true;
            }
        }
        return (best, snapped);
    }

    private static IEnumerable<double> CandidatesX(
        double value,
        SizeI canvasSize,
        ImmutableArray<Guide> guides,
        int gridSpacing,
        SnapTargets targets
    )
    {
        if (targets.Guides)
        {
            foreach (var guide in guides)
                if (guide.Orientation == GuideOrientation.Vertical)
                    yield return guide.Position;
        }
        if (targets.CanvasEdges)
        {
            yield return 0;
            yield return canvasSize.Width;
        }
        if (targets.Grid && gridSpacing > 0)
            yield return Math.Round(value / gridSpacing) * gridSpacing;
    }

    private static IEnumerable<double> CandidatesY(
        double value,
        SizeI canvasSize,
        ImmutableArray<Guide> guides,
        int gridSpacing,
        SnapTargets targets
    )
    {
        if (targets.Guides)
        {
            foreach (var guide in guides)
                if (guide.Orientation == GuideOrientation.Horizontal)
                    yield return guide.Position;
        }
        if (targets.CanvasEdges)
        {
            yield return 0;
            yield return canvasSize.Height;
        }
        if (targets.Grid && gridSpacing > 0)
            yield return Math.Round(value / gridSpacing) * gridSpacing;
    }
}
