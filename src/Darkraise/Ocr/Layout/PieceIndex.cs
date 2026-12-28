using Darkraise.Imaging.Primitives;

namespace Darkraise.Ocr.Layout;

/// <summary>Finds quickly which pieces are near a place.</summary>
internal sealed class PieceIndex
{
    private readonly Dictionary<(int, int), List<RectI>> _tiles = [];
    private readonly int _size;

    internal PieceIndex(IEnumerable<RectI> pieces, double letter)
    {
        _size = Math.Max((int)(4 * letter), 1);
        foreach (RectI piece in pieces)
        {
            foreach ((int, int) tile in TilesOf(piece))
            {
                if (!_tiles.TryGetValue(tile, out List<RectI>? own))
                    _tiles.Add(tile, own = []);
                own.Add(piece);
            }
        }
    }

    /// <summary>Counts the pieces that lie in a rectangle, up to a number that is enough.</summary>
    internal int CountIn(RectI other, int enough)
    {
        int count = 0;
        foreach ((int X, int Y) tile in TilesOf(other))
        {
            if (!_tiles.TryGetValue(tile, out List<RectI>? own))
                continue;
            foreach (RectI piece in own)
            {
                // A piece on several tiles counts on its first.
                if (RectI.Intersect(piece, other) == piece && (piece.X / _size, piece.Y / _size) == tile && ++count == enough)
                    return count;
            }
        }

        return count;
    }

    /// <summary>Whether one of the pieces shares something with a rectangle, and is one that counts.</summary>
    internal bool AnyIn(RectI other, Predicate<RectI>? counts = null)
    {
        foreach ((int, int) tile in TilesOf(other))
        {
            if (
                _tiles.TryGetValue(tile, out List<RectI>? own)
                && own.Exists(piece => !RectI.Intersect(piece, other).IsEmpty && counts?.Invoke(piece) is not false)
            )
                return true;
        }

        return false;
    }

    private IEnumerable<(int, int)> TilesOf(RectI piece)
    {
        for (int y = piece.Y / _size; y <= (piece.Bottom - 1) / _size; y++)
        {
            for (int x = piece.X / _size; x <= (piece.Right - 1) / _size; x++)
                yield return (x, y);
        }
    }
}
