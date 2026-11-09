using System.Security.Cryptography;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Testing;

// A SHA-256 over every tile Develop renders for a level, row-major, straight from the provider the document
// installed, so a change that moves one byte of the picture moves the hash.
public static class DevelopRenderProbe
{
    private const int S = TileFormat.TileSize;

    public static string DigestLevel(Document document, int level)
    {
        using var pin = document.PinForComposite();
        var revision = pin.Revision;
        if (revision.Develop is null || document.Compositor.Provider is not DevelopCompositeProvider provider)
            throw new InvalidOperationException("The document is not in Develop.");
        int tilesX = TilesFor(CoarseLevel.CeilShift(revision.CanvasSize.Width, level)),
            tilesY = TilesFor(CoarseLevel.CeilShift(revision.CanvasSize.Height, level));
        var dst = new byte[revision.Format.BytesPerTile];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            if (!provider.TryRenderLevelTile(revision, level, new TileIndex(tx, ty), dst))
                throw new InvalidOperationException($"Develop declined level {level} tile ({tx}, {ty}).");
            hash.AppendData(dst);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static string DigestBaseLayer(Document document)
    {
        using var pin = document.PinForComposite();
        var surface = ((RasterLayer)pin.Revision.Root.Children[0]).Surface;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            hash.AppendData(lease.Pixels);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static int TilesFor(int pixels) => (pixels + S - 1) / S;
}
