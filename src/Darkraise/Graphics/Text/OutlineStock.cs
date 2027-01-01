namespace Darkraise.Graphics.Text;

/// <summary>What the outlines that some painters keep may hold together: past it all of them are let go and read afresh.</summary>
/// <param name="mostPoints">The most points.</param>
internal sealed class OutlineStock(long mostPoints)
{
    // What an outline costs beside its points, in points.
    private const int PointsPerOutline = 8;

    private readonly HashSet<OutlineCache> _caches = [];

    /// <summary>The points that are kept.</summary>
    internal long Points { get; private set; }

    /// <summary>Makes room for an outline that a cache is about to keep.</summary>
    internal void Take(OutlineCache cache, int points)
    {
        if (Points + points + PointsPerOutline > mostPoints)
        {
            foreach (OutlineCache kept in _caches)
                kept.Clear();
            _caches.Clear();
            Points = 0;
        }
        _caches.Add(cache);
        Points += points + PointsPerOutline;
    }
}
