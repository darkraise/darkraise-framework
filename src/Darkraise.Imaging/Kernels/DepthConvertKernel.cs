using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Kernels;

// Hands its delta to recordDelta for the calling command's deferred ownership handoff.
internal static class DepthConvert
{
    public static TileSurface Convert(
        TileSurface src,
        ColorDepth target,
        TileStore store,
        Action<TileDeltaSet> recordDelta
    )
    {
        var fmt = DepthMath.ToTileFormat(target, TileChannels.Bgra);
        var dst = TileSurface.CreateUniform(src.Size, fmt, 0ul, store);
        using var writer = new SurfaceWriter(dst, store);
        for (int ty = 0; ty < src.TilesY; ty++)
        for (int tx = 0; tx < src.TilesX; tx++)
        {
            var idx = new TileIndex(tx, ty);
            using var lease = src.ReadTile(idx);
            var d = writer.GetTileSpan(idx);
            var s = lease.Pixels;
            if (target == ColorDepth.Bpc16) // 8 → 16 : v*257
            {
                var d16 = MemoryMarshal.Cast<byte, ushort>(d);
                for (int i = 0; i < s.Length; i++)
                    d16[i] = DepthMath.Expand8To16(s[i]);
            }
            else // 16 → 8 : round-nearest
            {
                var s16 = MemoryMarshal.Cast<byte, ushort>(s);
                for (int i = 0; i < s16.Length; i++)
                    d[i] = DepthMath.Reduce16To8(s16[i]);
            }
        }
        var result = writer.Complete(out var delta);
        // The converted surface is adopted by a revision created later in this same command, so its
        // newly-written After tiles ride that command's deferred ownership handoff. Record the delta
        // so Document.FinalizeDeltas releases the writer refs after the publish decision; the
        // fresh-surface Before pre-images are all uniform.
        recordDelta(delta);
        return result;
    }
}
