namespace Darkraise.Games.DontStarve.Anim;

/// <summary>One quad of a frame: its position-space box and the page rectangle it samples, in whole page pixels.</summary>
internal readonly record struct BuildQuad(
    int Page,
    double Left,
    double Top,
    double Right,
    double Bottom,
    int PageX,
    int PageY,
    int PixelWidth,
    int PixelHeight
);

internal static class BuildQuadReader
{
    public static List<BuildQuad> Read(
        BuildFile build,
        BuildSymbolFrame frame,
        IReadOnlyList<(int Width, int Height)?> pageSizes,
        bool skipUnknownPages = false
    )
    {
        var vertices = build.Vertices;
        long start = Math.Min(frame.VertexStart, vertices.Count),
            end = Math.Min((long)frame.VertexStart + frame.VertexCount, vertices.Count);
        var quads = new List<BuildQuad>();
        for (long chunk = start; chunk < end; chunk += 6)
        {
            int first = (int)chunk,
                count = (int)Math.Min(6, end - chunk);
            if (count < 3)
                continue;
            int page = (int)vertices[first].W;
            if (page < 0 || page >= pageSizes.Count || pageSizes[page] is not { } size)
            {
                if (skipUnknownPages)
                    continue;
                throw new InvalidOperationException($"Atlas page {page} is not available.");
            }
            var (pw, ph) = size;
            double minX = double.MaxValue,
                minY = double.MaxValue,
                maxX = double.MinValue,
                maxY = double.MinValue,
                minU = double.MaxValue,
                minV = double.MaxValue,
                maxU = double.MinValue,
                maxV = double.MinValue;
            for (int i = first; i < first + count; i++)
            {
                var v = vertices[i];
                minX = Math.Min(minX, v.X);
                maxX = Math.Max(maxX, v.X);
                minY = Math.Min(minY, v.Y);
                maxY = Math.Max(maxY, v.Y);
                minU = Math.Min(minU, v.U);
                maxU = Math.Max(maxU, v.U);
                minV = Math.Min(minV, v.V);
                maxV = Math.Max(maxV, v.V);
            }
            quads.Add(
                new BuildQuad(
                    page,
                    minX,
                    minY,
                    maxX,
                    maxY,
                    Round(minU * pw),
                    Round((1 - maxV) * ph),
                    Round((maxU - minU) * pw),
                    Round((maxV - minV) * ph)
                )
            );
        }
        return quads;
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
