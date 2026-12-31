using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Intra;

// The prediction of a block from the reconstructed samples beside it, 8.4.4.2, for the decoder and the encoder of video. An
// instance serves one picture size and one thread.
internal sealed class HevcIntraBlocks(HevcPictureMaps maps)
{
    private readonly ushort[] _line = new ushort[HevcIntraReferences.Length(32)];
    private readonly ushort[] _filtered = new ushort[HevcIntraReferences.Length(32)];
    private readonly bool[] _available = new bool[HevcIntraReferences.Length(32)];

    // The region of the blocks whose samples may be used, 6.4.1.
    internal int Region { get; set; }

    // The prediction of the block at (xTb, yTb), in the component's samples.
    internal void Predict(int cIdx, int xTb, int yTb, int log2Size, int mode, Span<ushort> target, int stride)
    {
        int length = HevcIntraReferences.Length(1 << log2Size);
        int bitDepth = cIdx == 0 ? maps.Sps.BitDepthLuma : maps.Sps.BitDepthChroma;
        Span<ushort> line = _line.AsSpan(0, length);
        Load(cIdx, xTb, yTb, log2Size, line);
        ReadOnlySpan<ushort> references = line;
        if (cIdx == 0 && HevcIntraReferences.ShouldFilter(mode, log2Size, luma: true))
        {
            bool strong =
                maps.Sps.StrongIntraSmoothingEnabled && HevcIntraReferences.UseStrongSmoothing(line, log2Size, bitDepth);
            Span<ushort> filtered = _filtered.AsSpan(0, length);
            HevcIntraReferences.Filter(line, filtered, log2Size, strong);
            references = filtered;
        }

        HevcIntraPredictor.Predict(references, target, stride, log2Size, mode, cIdx == 0, bitDepth);
    }

    // The reference line from the reconstructed neighbours, substituted, in HevcIntraReferences' layout. Whether a sample is
    // available is the same for all of a 4x4 unit.
    internal void Load(int cIdx, int xTb, int yTb, int log2Size, Span<ushort> line)
    {
        HevcPicture picture = maps.Picture;
        int size = 1 << log2Size;
        int corner = 2 * size;
        ushort[] plane = picture.Plane(cIdx);
        int width = cIdx == 0 ? picture.Width : picture.ChromaWidth;
        int height = cIdx == 0 ? picture.Height : picture.ChromaHeight;
        int scale = cIdx == 0 ? 0 : 1;
        int step = 4 >> scale;
        Span<bool> available = _available.AsSpan(0, line.Length);

        for (int down = 0; down < corner; down += step)
        {
            bool isThere = xTb > 0 && yTb + down < height && IsReference((xTb - 1) << scale, (yTb + down) << scale);
            Span<ushort> samples = line.Slice(corner - down - step, step);
            available.Slice(corner - down - step, step).Fill(isThere);
            int at = ((yTb + down) * width) + xTb - 1;
            for (int i = 0; i < step; i++)
                samples[step - 1 - i] = isThere ? plane[at + (i * width)] : (ushort)0;
        }

        bool hasCorner = xTb > 0 && yTb > 0 && IsReference((xTb - 1) << scale, (yTb - 1) << scale);
        available[corner] = hasCorner;
        line[corner] = hasCorner ? plane[((yTb - 1) * width) + xTb - 1] : (ushort)0;

        for (int across = 0; across < corner; across += step)
        {
            bool isThere = yTb > 0 && xTb + across < width && IsReference((xTb + across) << scale, (yTb - 1) << scale);
            Span<ushort> samples = line.Slice(corner + 1 + across, step);
            available.Slice(corner + 1 + across, step).Fill(isThere);
            if (isThere)
                plane.AsSpan(((yTb - 1) * width) + xTb + across, step).CopyTo(samples);
            else
                samples.Clear();
        }

        HevcIntraReferences.Substitute(line, available, cIdx == 0 ? maps.Sps.BitDepthLuma : maps.Sps.BitDepthChroma);
    }

    // 6.4.1 for a neighbour the current block reads samples of: in the current slice and tile, and already reconstructed. A
    // slice and a tile each take consecutive CTBs in tile scan, so the CTBs of one slice in one tile are a run that no other
    // region shares, numbered from 1 as they start. Under constrained_intra_pred_flag intra blocks do not read samples of
    // inter ones.
    private bool IsReference(int x, int y)
    {
        int unit = ((y >> 2) * maps.UnitsWide) + (x >> 2);
        return maps.Reconstructed[unit] == Region
            && (!maps.Pps.ConstrainedIntraPred || maps.Picture.Motion is not { } motion || !motion.Units[unit].IsInter);
    }
}
