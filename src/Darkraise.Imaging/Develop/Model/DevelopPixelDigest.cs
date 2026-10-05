using System.Security.Cryptography;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// A content identity for a develop base-layer surface, used where an object reference cannot reach:
/// across a save and reopen (see <see cref="DevelopState.CommittedPixelsHash"/>).
/// </summary>
internal static class DevelopPixelDigest
{
    /// <summary>
    /// Hashes every tile's full buffer in row-major order. Whole tile buffers rather than the surface's
    /// visible rectangle, because that is exactly what the .dfp stores and rebuilds -- an edge tile's
    /// padding included -- so the value computed here at commit time is reproducible from the reopened
    /// surface byte for byte. SHA-256 is not a security boundary here (a warning is what rides on it),
    /// but a collision would silence a data-loss warning, so a wide digest is the cheap side to err on.
    /// </summary>
    internal static string OfSurface(TileSurface surface)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            hash.AppendData(lease.Pixels);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
