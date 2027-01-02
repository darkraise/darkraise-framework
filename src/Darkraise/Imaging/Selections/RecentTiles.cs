using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Selections;

/// <summary>The tiles a reader looked at last, at most <paramref name="capacity"/> of them; the others are disposed.</summary>
internal sealed class RecentTiles<TTile>(int capacity) : IDisposable
    where TTile : class, IDisposable
{
    private readonly Dictionary<TileIndex, (TTile Tile, long Used)> _tiles = new();
    private TileIndex _lastIndex;
    private TTile? _last;
    private long _clock;

    // A fill goes along whole rows of pixels: two rows of tiles let it turn back without reading a tile again.
    public static int CapacityFor(int tilesAcross) => Math.Clamp((2 * tilesAcross) + 2, 16, 512);

    public bool TryGet(TileIndex index, [NotNullWhen(true)] out TTile? tile)
    {
        if (_last is not null && _lastIndex == index)
        {
            tile = _last;
            return true;
        }
        if (!_tiles.TryGetValue(index, out var entry))
        {
            tile = null;
            return false;
        }
        _tiles[index] = (entry.Tile, ++_clock);
        (_lastIndex, _last) = (index, entry.Tile);
        tile = entry.Tile;
        return true;
    }

    public void Add(TileIndex index, TTile tile)
    {
        if (_tiles.Count == capacity)
        {
            var oldest = _tiles.MinBy(entry => entry.Value.Used);
            _tiles.Remove(oldest.Key);
            oldest.Value.Tile.Dispose();
        }
        _tiles.Add(index, (tile, ++_clock));
        (_lastIndex, _last) = (index, tile);
    }

    public void Dispose()
    {
        foreach (var (tile, _) in _tiles.Values)
            tile.Dispose();
        _tiles.Clear();
        _last = null;
    }
}
