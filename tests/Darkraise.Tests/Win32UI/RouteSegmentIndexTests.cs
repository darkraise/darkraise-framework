namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class RouteSegmentIndexTests
{
    [Fact]
    public void TallyMatchesBruteForceClassification()
    {
        var random = new Random(20260830);
        for (int trial = 0; trial < 200; trial++)
        {
            var index = new RouteSegmentIndex(128f);
            var previous = new List<(IReadOnlyList<GraphPoint> Points, bool Residual)>();
            for (int route = 0; route < 8; route++)
            {
                var points = RandomPolyline(random);
                bool residual = random.Next(2) == 0;
                previous.Add((points, residual));
                index.Add(points, residual);
            }

            var candidate = RandomPolyline(random);
            bool candidateResidual = random.Next(2) == 0;
            int disallowed = 0,
                crossings = 0,
                overlaps = 0;
            bool anyProperOrOverlap = false;
            foreach (var (points, residual) in previous)
            {
                foreach (var (_, _, kind) in GraphGeometry.PolylineIntersections(candidate, points))
                {
                    switch (kind)
                    {
                        case SegmentIntersectionKind.SharedEndpoint:
                            break;
                        case SegmentIntersectionKind.Proper:
                            crossings++;
                            anyProperOrOverlap = true;
                            if (!candidateResidual && !residual)
                                disallowed++;
                            break;
                        default:
                            overlaps++;
                            if (kind == SegmentIntersectionKind.CollinearOverlap)
                                anyProperOrOverlap = true;
                            break;
                    }
                }
            }

            Assert.Equal((disallowed, crossings, overlaps), index.Tally(candidate, candidateResidual));
            Assert.Equal(anyProperOrOverlap, index.AnyProperOrOverlap(candidate));
        }
    }

    private static IReadOnlyList<GraphPoint> RandomPolyline(Random random)
    {
        int count = 2 + random.Next(5);
        var points = new GraphPoint[count];
        for (int i = 0; i < count; i++)
            points[i] = new GraphPoint(random.Next(-400, 400), random.Next(-400, 400));
        return points;
    }
}
