// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dec/frame_dec.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Codecs.WebP;

// libwebp's single-threaded frame reconstruction (mt_method 0, one cache row, no dithering, no cropping):
// ReconstructRow predicts each macroblock in the BPS scratch block and adds its residuals, FinishRow filters the row in
// the cache and emits it with the filter delay, holding back the bottom kFilterExtraRows rows (and half as many chroma
// rows) until the next row has filtered across them; the last row is emitted whole.
internal sealed class Vp8Frame
{
    private const int Bps = Vp8Dsp.Bps;
    private const int YOff = Bps * 1 + 8;
    private const int UOff = YOff + Bps * 16 + Bps;
    private const int VOff = UOff + 16;
    private const int YuvSize = Bps * 17 + Bps * 9;

    internal static readonly int[] FilterExtraRows = [0, 2, 8];

    private static readonly int[] Scan =
    [
        0 + 0 * Bps,
        4 + 0 * Bps,
        8 + 0 * Bps,
        12 + 0 * Bps,
        0 + 4 * Bps,
        4 + 4 * Bps,
        8 + 4 * Bps,
        12 + 4 * Bps,
        0 + 8 * Bps,
        4 + 8 * Bps,
        8 + 8 * Bps,
        12 + 8 * Bps,
        0 + 12 * Bps,
        4 + 12 * Bps,
        8 + 12 * Bps,
        12 + 12 * Bps,
    ];

    // VP8FInfo: f_limit 0 means no filtering.
    private readonly record struct FilterInfo(int Limit, int InnerLevel, bool Inner, int HevThreshold);

    private readonly Vp8FrameHeader _header;
    private readonly int _mbWidth;
    private readonly int _mbHeight;
    private readonly int _extraRows;
    private readonly byte[] _yuv = new byte[YuvSize];

    // dec->yuv_t: the bottom row of each macroblock of the row above.
    private readonly byte[] _topY;
    private readonly byte[] _topU;
    private readonly byte[] _topV;

    // The row caches: _extraRows luma rows (half as many chroma rows) held back from the row above, then one
    // macroblock row.
    private readonly byte[] _cacheY;
    private readonly byte[] _cacheU;
    private readonly byte[] _cacheV;
    private readonly int _yStride;
    private readonly int _uvStride;

    // dec->fstrengths[segment][is_i4x4], flattened.
    private readonly FilterInfo[] _strengths = new FilterInfo[8];

    internal Vp8Frame(Vp8FrameHeader header)
    {
        _header = header;
        _mbWidth = header.MacroblockWidth;
        _mbHeight = header.MacroblockHeight;
        _extraRows = FilterExtraRows[header.FilterType];
        _topY = new byte[16 * _mbWidth];
        _topU = new byte[8 * _mbWidth];
        _topV = new byte[8 * _mbWidth];
        _yStride = 16 * _mbWidth;
        _uvStride = 8 * _mbWidth;
        _cacheY = new byte[(_extraRows + 16) * _yStride];
        _cacheU = new byte[(_extraRows / 2 + 8) * _uvStride];
        _cacheV = new byte[(_extraRows / 2 + 8) * _uvStride];
        PrecomputeFilterStrengths();
    }

    // The luma rows emitted so far (io->mb_y + io->mb_h of the last put).
    internal int RowsEmitted { get; private set; }

    private void PrecomputeFilterStrengths()
    {
        if (_header.FilterType == 0)
            return;
        for (int s = 0; s < 4; ++s)
        {
            int baseLevel;
            if (_header.UseSegment)
            {
                baseLevel = _header.SegmentFilterStrengths[s];
                if (!_header.AbsoluteDelta)
                    baseLevel += _header.FilterLevel;
            }
            else
            {
                baseLevel = _header.FilterLevel;
            }
            for (int i4x4 = 0; i4x4 <= 1; ++i4x4)
            {
                int level = baseLevel;
                if (_header.UseLfDelta)
                {
                    level += _header.RefLfDeltas[0];
                    if (i4x4 != 0)
                        level += _header.ModeLfDeltas[0];
                }
                level = Math.Clamp(level, 0, 63);
                if (level > 0)
                {
                    int innerLevel = level;
                    if (_header.Sharpness > 0)
                    {
                        innerLevel >>= _header.Sharpness > 4 ? 2 : 1;
                        if (innerLevel > 9 - _header.Sharpness)
                            innerLevel = 9 - _header.Sharpness;
                    }
                    if (innerLevel < 1)
                        innerLevel = 1;
                    _strengths[2 * s + i4x4] = new FilterInfo(
                        2 * level + innerLevel,
                        innerLevel,
                        i4x4 != 0,
                        level >= 40 ? 2
                            : level >= 15 ? 1
                            : 0
                    );
                }
                else
                {
                    _strengths[2 * s + i4x4] = new FilterInfo(0, 0, i4x4 != 0, 0);
                }
            }
        }
    }

    // VP8ProcessRow with mt_method 0: reconstruct the row just parsed, filter it and emit its finished rows into planes
    // that begin with luma row firstRow.
    internal void ProcessRow(
        int mbY,
        Vp8Decoder decoder,
        Span<byte> y,
        int yStride,
        Span<byte> u,
        Span<byte> v,
        int uvStride,
        int firstRow = 0
    )
    {
        ReconstructRow(mbY, decoder);
        FinishRow(mbY, decoder, y, yStride, u, v, uvStride, firstRow);
    }

    private static int CheckMode(int mbX, int mbY, int mode) =>
        mode != Vp8Decoder.DcPred ? mode
        : mbX == 0 ? (mbY == 0 ? 6 : 5)
        : (mbY == 0 ? 4 : 0);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ReconstructRow(int mbY, Vp8Decoder decoder)
    {
        Span<byte> yuv = _yuv;

        for (int j = 0; j < 16; ++j)
            yuv[YOff + j * Bps - 1] = 129;
        for (int j = 0; j < 8; ++j)
        {
            yuv[UOff + j * Bps - 1] = 129;
            yuv[VOff + j * Bps - 1] = 129;
        }

        if (mbY > 0)
        {
            yuv[YOff - 1 - Bps] = yuv[UOff - 1 - Bps] = yuv[VOff - 1 - Bps] = 129;
        }
        else
        {
            // Done once at block (0,0); it stays valid for the whole top row.
            yuv.Slice(YOff - Bps - 1, 16 + 4 + 1).Fill(127);
            yuv.Slice(UOff - Bps - 1, 8 + 1).Fill(127);
            yuv.Slice(VOff - Bps - 1, 8 + 1).Fill(127);
        }

        for (int mbX = 0; mbX < _mbWidth; ++mbX)
        {
            ref readonly Vp8Macroblock block = ref decoder.Macroblocks[mbX];
            ReadOnlySpan<byte> modes = decoder.Modes.AsSpan(16 * mbX, 16);
            ReadOnlySpan<short> coeffs = decoder.Coefficients.AsSpan(
                Vp8Decoder.CoefficientsPerMacroblock * mbX,
                Vp8Decoder.CoefficientsPerMacroblock
            );

            // Rotate in the left samples of the previous block, four at a time as libwebp does.
            if (mbX > 0)
            {
                CopyBlock<uint>(yuv[(YOff - Bps + 12)..], yuv[(YOff - Bps - 4)..], Bps, 17);
                CopyBlock<uint>(yuv[(UOff - Bps + 4)..], yuv[(UOff - Bps - 4)..], Bps, 9);
                CopyBlock<uint>(yuv[(VOff - Bps + 4)..], yuv[(VOff - Bps - 4)..], Bps, 9);
            }

            uint bits = block.NonZeroY;
            if (mbY > 0)
            {
                _topY.AsSpan(16 * mbX, 16).CopyTo(yuv[(YOff - Bps)..]);
                _topU.AsSpan(8 * mbX, 8).CopyTo(yuv[(UOff - Bps)..]);
                _topV.AsSpan(8 * mbX, 8).CopyTo(yuv[(VOff - Bps)..]);
            }

            if (block.IsI4x4)
            {
                int topRight = YOff - Bps + 16;
                if (mbY > 0)
                {
                    if (mbX >= _mbWidth - 1)
                        yuv.Slice(topRight, 4).Fill(_topY[16 * mbX + 15]);
                    else
                        _topY.AsSpan(16 * (mbX + 1), 4).CopyTo(yuv[topRight..]);
                }
                // Replicate the top-right pixels below.
                for (int k = 1; k <= 3; ++k)
                    yuv.Slice(topRight, 4).CopyTo(yuv[(topRight + 4 * k * Bps)..]);

                for (int n = 0; n < 16; ++n, bits <<= 2)
                {
                    int dst = YOff + Scan[n];
                    Vp8Dsp.PredLuma4(modes[n], yuv, dst);
                    DoTransform(bits, coeffs.Slice(n * 16, 16), yuv, dst);
                }
            }
            else
            {
                Vp8Dsp.PredLuma16(CheckMode(mbX, mbY, modes[0]), yuv, YOff);
                if (bits != 0)
                    for (int n = 0; n < 16; ++n, bits <<= 2)
                        DoTransform(bits, coeffs.Slice(n * 16, 16), yuv, YOff + Scan[n]);
            }

            uint bitsUv = block.NonZeroUv;
            int uvMode = CheckMode(mbX, mbY, block.UvMode);
            Vp8Dsp.PredChroma8(uvMode, yuv, UOff);
            Vp8Dsp.PredChroma8(uvMode, yuv, VOff);
            DoUvTransform(bitsUv >> 0, coeffs.Slice(16 * 16, 64), yuv, UOff);
            DoUvTransform(bitsUv >> 8, coeffs.Slice(20 * 16, 64), yuv, VOff);

            // Stash away the bottom samples for the next row.
            if (mbY < _mbHeight - 1)
            {
                yuv.Slice(YOff + 15 * Bps, 16).CopyTo(_topY.AsSpan(16 * mbX));
                yuv.Slice(UOff + 7 * Bps, 8).CopyTo(_topU.AsSpan(8 * mbX));
                yuv.Slice(VOff + 7 * Bps, 8).CopyTo(_topV.AsSpan(8 * mbX));
            }

            int yOut = _extraRows * _yStride + 16 * mbX;
            int uvOut = _extraRows / 2 * _uvStride + 8 * mbX;
            CopyBlock<UInt128>(yuv[YOff..], _cacheY.AsSpan(yOut), _yStride, 16);
            CopyBlock<ulong>(yuv[UOff..], _cacheU.AsSpan(uvOut), _uvStride, 8);
            CopyBlock<ulong>(yuv[VOff..], _cacheV.AsSpan(uvOut), _uvStride, 8);
        }
    }

    // Rows of Bps bytes to rows of stride bytes, a T from each.
    private static void CopyBlock<T>(ReadOnlySpan<byte> source, Span<byte> target, int stride, int rows)
        where T : unmanaged
    {
        int size = Unsafe.SizeOf<T>();
        ref byte from = ref MemoryMarshal.GetReference(source[..((rows - 1) * Bps + size)]);
        ref byte to = ref MemoryMarshal.GetReference(target[..((rows - 1) * stride + size)]);
        for (int j = 0; j < rows; j++)
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref to, j * stride), Unsafe.ReadUnaligned<T>(ref Unsafe.Add(ref from, j * Bps)));
    }

    private static void DoTransform(uint bits, ReadOnlySpan<short> src, Span<byte> buffer, int dst)
    {
        switch (bits >> 30)
        {
            case 3:
                Vp8Dsp.TransformTwo(src, buffer, dst, false);
                break;
            case 2:
                Vp8Dsp.TransformAc3(src, buffer, dst);
                break;
            case 1:
                Vp8Dsp.TransformDc(src, buffer, dst);
                break;
        }
    }

    private static void DoUvTransform(uint bits, ReadOnlySpan<short> src, Span<byte> buffer, int dst)
    {
        if ((bits & 0xff) != 0)
        {
            // Any non-zero AC coefficient: the full transform (libwebp does not use the AC3 variant for chroma).
            if ((bits & 0xaa) != 0)
                Vp8Dsp.TransformUv(src, buffer, dst);
            else
                Vp8Dsp.TransformDcUv(src, buffer, dst);
        }
    }

    // DoFilter for one macroblock of the row in the cache; its filter info is VP8DecodeMB's (the segment's and mode's
    // strength, inner edges on unless the macroblock is skipped with no coefficient).
    private void DoFilter(int mbX, int mbY, in Vp8Macroblock block)
    {
        FilterInfo info = _strengths[2 * block.Segment + (block.IsI4x4 ? 1 : 0)];
        bool inner = info.Inner || !block.Skip;
        int limit = info.Limit;
        if (limit == 0)
            return;
        int ilevel = info.InnerLevel;
        int yDst = _extraRows * _yStride + mbX * 16;
        if (_header.FilterType == 1)
        {
            if (mbX > 0)
                Vp8Dsp.SimpleHFilter16(_cacheY, yDst, _yStride, limit + 4);
            if (inner)
                Vp8Dsp.SimpleHFilter16i(_cacheY, yDst, _yStride, limit);
            if (mbY > 0)
                Vp8Dsp.SimpleVFilter16(_cacheY, yDst, _yStride, limit + 4);
            if (inner)
                Vp8Dsp.SimpleVFilter16i(_cacheY, yDst, _yStride, limit);
        }
        else
        {
            int uvDst = _extraRows / 2 * _uvStride + mbX * 8;
            int hev = info.HevThreshold;
            if (mbX > 0)
            {
                Vp8Dsp.HFilter16(_cacheY, yDst, _yStride, limit + 4, ilevel, hev);
                Vp8Dsp.HFilter8(_cacheU, uvDst, _uvStride, limit + 4, ilevel, hev);
                Vp8Dsp.HFilter8(_cacheV, uvDst, _uvStride, limit + 4, ilevel, hev);
            }
            if (inner)
            {
                Vp8Dsp.HFilter16i(_cacheY, yDst, _yStride, limit, ilevel, hev);
                Vp8Dsp.HFilter8i(_cacheU, uvDst, _uvStride, limit, ilevel, hev);
                Vp8Dsp.HFilter8i(_cacheV, uvDst, _uvStride, limit, ilevel, hev);
            }
            if (mbY > 0)
            {
                Vp8Dsp.VFilter16(_cacheY, yDst, _yStride, limit + 4, ilevel, hev);
                Vp8Dsp.VFilter8(_cacheU, uvDst, _uvStride, limit + 4, ilevel, hev);
                Vp8Dsp.VFilter8(_cacheV, uvDst, _uvStride, limit + 4, ilevel, hev);
            }
            if (inner)
            {
                Vp8Dsp.VFilter16i(_cacheY, yDst, _yStride, limit, ilevel, hev);
                Vp8Dsp.VFilter8i(_cacheU, uvDst, _uvStride, limit, ilevel, hev);
                Vp8Dsp.VFilter8i(_cacheV, uvDst, _uvStride, limit, ilevel, hev);
            }
        }
    }

    // FinishRow: filter, emit rows [yStart, yEnd) as EmitYUV copies them, then rotate the held-back rows to the top of
    // the cache.
    private void FinishRow(
        int mbY,
        Vp8Decoder decoder,
        Span<byte> y,
        int yStride,
        Span<byte> u,
        Span<byte> v,
        int uvStride,
        int planeRow
    )
    {
        int ySize = _extraRows * _yStride;
        int uvSize = _extraRows / 2 * _uvStride;
        bool firstRow = mbY == 0;
        bool lastRow = mbY >= _mbHeight - 1;

        if (_header.FilterType > 0)
            for (int mbX = 0; mbX < _mbWidth; ++mbX)
                DoFilter(mbX, mbY, decoder.Macroblocks[mbX]);

        int yStart = 16 * mbY;
        int yEnd = 16 * (mbY + 1);
        int ySource = 0;
        int uvSource = 0;
        if (!firstRow)
        {
            yStart -= _extraRows;
        }
        else
        {
            ySource = ySize;
            uvSource = uvSize;
        }
        if (!lastRow)
            yEnd -= _extraRows;
        int height = _header.Height;
        if (yEnd > height)
            yEnd = height;

        if (yStart < yEnd)
        {
            int width = _header.Width;
            int uvWidth = (width + 1) / 2;
            int rows = yEnd - yStart;
            for (int j = 0; j < rows; ++j)
                _cacheY.AsSpan(ySource + j * _yStride, width).CopyTo(y[((yStart - planeRow + j) * yStride)..]);
            int uvStart = (yStart - planeRow) >> 1;
            int uvRows = (rows + 1) / 2;
            for (int j = 0; j < uvRows; ++j)
            {
                _cacheU.AsSpan(uvSource + j * _uvStride, uvWidth).CopyTo(u[((uvStart + j) * uvStride)..]);
                _cacheV.AsSpan(uvSource + j * _uvStride, uvWidth).CopyTo(v[((uvStart + j) * uvStride)..]);
            }
            RowsEmitted = yEnd;
        }

        if (!lastRow)
        {
            _cacheY.AsSpan(16 * _yStride, ySize).CopyTo(_cacheY);
            _cacheU.AsSpan(8 * _uvStride, uvSize).CopyTo(_cacheU);
            _cacheV.AsSpan(8 * _uvStride, uvSize).CopyTo(_cacheV);
        }
    }
}
