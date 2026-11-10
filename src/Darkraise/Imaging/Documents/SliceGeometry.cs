using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

public static class SliceGeometry
{
    /// <summary>Disjoint, non-empty rectangles that together cover <paramref name="rect"/> minus the union of <paramref name="holes"/>, ordered top to bottom then left to right.</summary>
    public static IReadOnlyList<RectI> Subtract(RectI rect, IEnumerable<RectI> holes)
    {
        var pieces = new List<RectI>();
        if (rect.IsEmpty)
            return pieces;
        pieces.Add(rect);

        foreach (var hole in holes)
        {
            if (hole.IsEmpty)
                continue;
            var next = new List<RectI>(pieces.Count + 3);
            foreach (var piece in pieces)
            {
                var cut = RectI.Intersect(piece, hole);
                if (cut.IsEmpty)
                {
                    next.Add(piece);
                    continue;
                }
                AddIfPositive(next, new RectI(piece.X, piece.Y, piece.Width, cut.Y - piece.Y));
                AddIfPositive(next, new RectI(piece.X, cut.Bottom, piece.Width, piece.Bottom - cut.Bottom));
                AddIfPositive(next, new RectI(piece.X, cut.Y, cut.X - piece.X, cut.Height));
                AddIfPositive(next, new RectI(cut.Right, cut.Y, piece.Right - cut.Right, cut.Height));
            }
            pieces = next;
        }

        pieces.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        return pieces;
    }

    private static void AddIfPositive(List<RectI> into, RectI r)
    {
        if (!r.IsEmpty)
            into.Add(r);
    }
}
