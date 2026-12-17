// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComSampleAdaptiveOffset.cpp, source/Lib/TLibCommon/TComPicSym.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Filters;

// The neighbouring CTBs whose samples a CTB's edge offset may read, in the order of HM's offsetBlock arguments.
[Flags]
internal enum HevcSaoNeighbours : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Above = 4,
    Below = 8,
    AboveLeft = 16,
    AboveRight = 32,
    BelowLeft = 64,
    BelowRight = 128,
}

// Sample adaptive offset, 8.7.3, as HM's TComSampleAdaptiveOffset applies it: each CTB's offsets read the deblocked
// picture and write the picture; PCM samples under pcm_loop_filter_disabled_flag and bypass samples keep their
// deblocked values (HM's xPCMRestoration).
internal static class HevcSaoFilter
{
    // HM's SAO_TYPE_EO_0, _EO_90, _EO_135, _EO_45 (the edge classes 0 to 3 of sao_eo_class) and SAO_TYPE_BO.
    internal const int BandType = 4;

    // HM's offsetBlock over a width x height block at sourceOrigin and resultOrigin, both with the given stride. For an
    // edge type offsets holds the five classes from full valley to full peak (the middle one 0), for the band type the
    // 32 bands; edge samples whose neighbour lies in an unavailable CTB keep their values.
    internal static void OffsetBlock(
        int bitDepth,
        int type,
        ReadOnlySpan<int> offsets,
        ReadOnlySpan<ushort> source,
        int sourceOrigin,
        Span<ushort> result,
        int resultOrigin,
        int stride,
        int width,
        int height,
        HevcSaoNeighbours available
    )
    {
        int maximum = (1 << bitDepth) - 1;
        int src = sourceOrigin;
        int res = resultOrigin;
        int startX = (available & HevcSaoNeighbours.Left) != 0 ? 0 : 1;
        int endX = (available & HevcSaoNeighbours.Right) != 0 ? width : width - 1;
        switch (type)
        {
            case 0:
            {
                for (int y = 0; y < height; y++, src += stride, res += stride)
                {
                    int signLeft = Math.Sign(source[src + startX] - source[src + startX - 1]);
                    for (int x = startX; x < endX; x++)
                    {
                        int signRight = Math.Sign(source[src + x] - source[src + x + 1]);
                        result[res + x] = Clip(source[src + x] + offsets[signRight + signLeft + 2], maximum);
                        signLeft = -signRight;
                    }
                }

                break;
            }

            case 1:
            {
                Span<int> signUp = stackalloc int[width];
                bool above = (available & HevcSaoNeighbours.Above) != 0;
                int startY = above ? 0 : 1;
                int endY = (available & HevcSaoNeighbours.Below) != 0 ? height : height - 1;
                if (!above)
                {
                    src += stride;
                    res += stride;
                }

                for (int x = 0; x < width; x++)
                    signUp[x] = Math.Sign(source[src + x] - source[src - stride + x]);
                for (int y = startY; y < endY; y++, src += stride, res += stride)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int signDown = Math.Sign(source[src + x] - source[src + stride + x]);
                        result[res + x] = Clip(source[src + x] + offsets[signDown + signUp[x] + 2], maximum);
                        signUp[x] = -signDown;
                    }
                }

                break;
            }

            case 2:
            {
                Span<int> signUp = stackalloc int[width + 1];
                Span<int> signDown = stackalloc int[width + 1];
                for (int x = startX; x < endX + 1; x++)
                    signUp[x] = Math.Sign(source[src + stride + x] - source[src + x - 1]);

                int firstStart = (available & HevcSaoNeighbours.AboveLeft) != 0 ? 0 : 1;
                int firstEnd = (available & HevcSaoNeighbours.Above) != 0 ? endX : 1;
                for (int x = firstStart; x < firstEnd; x++)
                {
                    int edge = Math.Sign(source[src + x] - source[src - stride + x - 1]) - signUp[x + 1];
                    result[res + x] = Clip(source[src + x] + offsets[edge + 2], maximum);
                }

                src += stride;
                res += stride;
                for (int y = 1; y < height - 1; y++, src += stride, res += stride)
                {
                    for (int x = startX; x < endX; x++)
                    {
                        int sign = Math.Sign(source[src + x] - source[src + stride + x + 1]);
                        result[res + x] = Clip(source[src + x] + offsets[sign + signUp[x] + 2], maximum);
                        signDown[x + 1] = -sign;
                    }

                    signDown[startX] = Math.Sign(source[src + stride + startX] - source[src + startX - 1]);
                    Span<int> swap = signUp;
                    signUp = signDown;
                    signDown = swap;
                }

                int lastStart = (available & HevcSaoNeighbours.Below) != 0 ? startX : width - 1;
                int lastEnd = (available & HevcSaoNeighbours.BelowRight) != 0 ? width : width - 1;
                for (int x = lastStart; x < lastEnd; x++)
                {
                    int edge = Math.Sign(source[src + x] - source[src + stride + x + 1]) + signUp[x];
                    result[res + x] = Clip(source[src + x] + offsets[edge + 2], maximum);
                }

                break;
            }

            case 3:
            {
                // HM's signUpLine starts one entry into its buffer, so it reads and writes signUp[-1].
                Span<int> signUp = stackalloc int[width + 1];
                for (int x = startX - 1; x < endX; x++)
                    signUp[x + 1] = Math.Sign(source[src + stride + x] - source[src + x + 1]);

                int firstStart = (available & HevcSaoNeighbours.Above) != 0 ? startX : width - 1;
                int firstEnd = (available & HevcSaoNeighbours.AboveRight) != 0 ? width : width - 1;
                for (int x = firstStart; x < firstEnd; x++)
                {
                    int edge = Math.Sign(source[src + x] - source[src - stride + x + 1]) - signUp[x];
                    result[res + x] = Clip(source[src + x] + offsets[edge + 2], maximum);
                }

                src += stride;
                res += stride;
                for (int y = 1; y < height - 1; y++, src += stride, res += stride)
                {
                    for (int x = startX; x < endX; x++)
                    {
                        int sign = Math.Sign(source[src + x] - source[src + stride + x - 1]);
                        result[res + x] = Clip(source[src + x] + offsets[sign + signUp[x + 1] + 2], maximum);
                        signUp[x] = -sign;
                    }

                    signUp[endX] = Math.Sign(source[src + stride + endX - 1] - source[src + endX]);
                }

                int lastStart = (available & HevcSaoNeighbours.BelowLeft) != 0 ? 0 : 1;
                int lastEnd = (available & HevcSaoNeighbours.Below) != 0 ? endX : 1;
                for (int x = lastStart; x < lastEnd; x++)
                {
                    int edge = Math.Sign(source[src + x] - source[src + stride + x - 1]) + signUp[x + 1];
                    result[res + x] = Clip(source[src + x] + offsets[edge + 2], maximum);
                }

                break;
            }

            default:
            {
                int shift = bitDepth - 5;
                for (int y = 0; y < height; y++, src += stride, res += stride)
                {
                    for (int x = 0; x < width; x++)
                        result[res + x] = Clip(source[src + x] + offsets[source[src + x] >> shift], maximum);
                }

                break;
            }
        }
    }

    // The bytes Apply copies: the planes of one picture of the SPS's size, when the SPS enables SAO.
    internal static long CopyBytes(HevcSps sps) => sps.SaoEnabled ? HevcPicture.Bytes(sps) : 0;

    // The whole deblocked picture (HM's SAOProcess and PCMLFDisableProcess).
    internal static void Apply(HevcPicture picture, HevcPictureDecoder maps, CancellationToken cancellationToken)
    {
        HevcSaoParameters[] parameters = maps.Sao;
        int components = picture.ChromaFormatIdc == 0 ? 1 : 3;
        bool any = false;
        for (int i = 0; i < parameters.Length && !any; i++)
            any = i % 3 < components && parameters[i].Type != HevcSaoParameters.Off;
        if (!any)
            return;

        HevcSps sps = maps.Sps;
        var sources = new ushort[components][];
        for (int c = 0; c < components; c++)
        {
            ushort[] plane = picture.Plane(c);
            sources[c] = AllocationHook.Allocate<ushort>(plane.Length);
            plane.CopyTo(sources[c], 0);
        }

        Span<int> offsets = stackalloc int[32];
        int log2Ctb = sps.Log2CtbSize;
        for (int ctbY = 0; ctbY < sps.PicHeightInCtbs; ctbY++)
        {
            HeicCheckpoints.Check(HeicCheckpoint.FilterRow, ctbY, cancellationToken);
            for (int ctbX = 0; ctbX < sps.PicWidthInCtbs; ctbX++)
            {
                int ctb = (ctbY * sps.PicWidthInCtbs) + ctbX;
                HevcSaoNeighbours available = Neighbours(maps, ctbX, ctbY);
                int x0 = ctbX << log2Ctb;
                int y0 = ctbY << log2Ctb;
                int width = Math.Min(1 << log2Ctb, picture.Width - x0);
                int height = Math.Min(1 << log2Ctb, picture.Height - y0);
                for (int c = 0; c < components; c++)
                {
                    HevcSaoParameters p = parameters[(ctb * 3) + c];
                    if (p.Type == HevcSaoParameters.Off)
                        continue;
                    int shift = c == 0 ? 0 : 1;
                    int stride = c == 0 ? picture.Width : picture.ChromaWidth;
                    int origin = ((y0 >> shift) * stride) + (x0 >> shift);
                    int type = Offsets(p, offsets);
                    OffsetBlock(
                        c == 0 ? sps.BitDepthLuma : sps.BitDepthChroma,
                        type,
                        offsets,
                        sources[c],
                        origin,
                        picture.Plane(c),
                        origin,
                        stride,
                        width >> shift,
                        height >> shift,
                        available
                    );
                }
            }
        }

        bool pcmExempt = sps.PcmEnabled && sps.PcmLoopFilterDisabled;
        if (pcmExempt || maps.Pps.TransquantBypassEnabled)
            Restore(picture, maps, sources, pcmExempt);
    }

    // SaoOffsetVal in HM's layout (log2_sao_offset_scale is a range extension, 0 here); returns HM's type.
    private static int Offsets(HevcSaoParameters p, Span<int> offsets)
    {
        offsets.Clear();
        if (p.Type == HevcSaoParameters.Band)
        {
            offsets[p.BandPosition & 31] = p.Offset0;
            offsets[(p.BandPosition + 1) & 31] = p.Offset1;
            offsets[(p.BandPosition + 2) & 31] = p.Offset2;
            offsets[(p.BandPosition + 3) & 31] = p.Offset3;
            return BandType;
        }

        offsets[0] = p.Offset0;
        offsets[1] = p.Offset1;
        offsets[3] = p.Offset2;
        offsets[4] = p.Offset3;
        return p.EdgeClass;
    }

    // HM's deriveLoopFilterBoundaryAvailibility: a neighbour inside the picture is available when it is in the same
    // slice, or else when the later of the two slices in tile scan filters across its boundaries; and, unless the PPS
    // filters across tiles, when it is in the same tile.
    private static HevcSaoNeighbours Neighbours(HevcPictureDecoder maps, int ctbX, int ctbY)
    {
        int widthInCtbs = maps.Sps.PicWidthInCtbs;
        bool left = ctbX > 0;
        bool right = ctbX < widthInCtbs - 1;
        bool above = ctbY > 0;
        bool below = ctbY < maps.Sps.PicHeightInCtbs - 1;
        int ctb = (ctbY * widthInCtbs) + ctbX;
        var available = HevcSaoNeighbours.None;
        Add(left, -1, HevcSaoNeighbours.Left);
        Add(right, 1, HevcSaoNeighbours.Right);
        Add(above, -widthInCtbs, HevcSaoNeighbours.Above);
        Add(below, widthInCtbs, HevcSaoNeighbours.Below);
        Add(above && left, -widthInCtbs - 1, HevcSaoNeighbours.AboveLeft);
        Add(above && right, -widthInCtbs + 1, HevcSaoNeighbours.AboveRight);
        Add(below && left, widthInCtbs - 1, HevcSaoNeighbours.BelowLeft);
        Add(below && right, widthInCtbs + 1, HevcSaoNeighbours.BelowRight);
        return available;

        void Add(bool inside, int step, HevcSaoNeighbours neighbour)
        {
            if (!inside)
                return;
            ReadOnlySpan<int> slice = maps.CtbSlice;
            int other = ctb + step;
            if (!maps.Pps.LoopFilterAcrossTilesEnabled && maps.CtbTile[ctb] != maps.CtbTile[other])
                return;
            int later = slice[ctb] > slice[other] ? ctb : other;
            if (slice[ctb] == slice[other] || maps.CtbHeader[later].LoopFilterAcrossSlicesEnabled)
                available |= neighbour;
        }
    }

    private static void Restore(HevcPicture picture, HevcPictureDecoder maps, ushort[][] sources, bool pcmExempt)
    {
        ReadOnlySpan<byte> flags = maps.Flags;
        int unitsWide = maps.UnitsWide;
        for (int unit = 0; unit < flags.Length; unit++)
        {
            if (!HevcDeblocking.Exempt(flags[unit], pcmExempt))
                continue;
            int x = (unit % unitsWide) << 2;
            int y = (unit / unitsWide) << 2;
            for (int c = 0; c < sources.Length; c++)
            {
                int shift = c == 0 ? 0 : 1;
                int size = 4 >> shift;
                int stride = c == 0 ? picture.Width : picture.ChromaWidth;
                ushort[] plane = picture.Plane(c);
                for (int row = 0; row < size; row++)
                {
                    int start = (((y >> shift) + row) * stride) + (x >> shift);
                    sources[c].AsSpan(start, size).CopyTo(plane.AsSpan(start, size));
                }
            }
        }
    }

    private static ushort Clip(int value, int maximum) => (ushort)Math.Clamp(value, 0, maximum);
}
