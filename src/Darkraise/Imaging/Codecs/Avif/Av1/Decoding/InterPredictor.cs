// Origin: https://code.videolan.org/videolan/dav1d/-/tree/1.5.1 src/recon_tmpl.c, src/mc_tmpl.c
// Version: dav1d 1.5.1, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// The prediction of a block from other frames (dav1d_recon_b_inter): moved, scaled or warped, overlapped with its
// neighbours' motion, of two frames or of one and the block's surroundings.
internal sealed class InterPredictor
{
    private const int MaxSide = 128;

    // The rows and columns the filter needs before a sample, and altogether.
    private const int Before = 3;
    private const int Around = 7;

    // A block of a reference of twice the size, with what the filter needs around it.
    private const int EdgeStride = 2 * MaxSide + 64;

    // PREP_BIAS: what is taken from the numbers of a prediction to be mixed, which fit into 16 bits that way.
    private const int Bias = 8192;

    // Positions in a scaled reference: 10 bits behind the point.
    private const int StepBits = 10;

    private readonly FrameHeader _header;
    private readonly FrameReferences _references;
    private readonly ModeInfoReader _modeInfo;
    private readonly Av1Plane[] _planes;
    private readonly Func<BlockInfo, int, IntraBlock> _geometry;
    private readonly int _subX;
    private readonly int _subY;
    private readonly int _bitDepth;
    private readonly int _between;
    private readonly Rounding _sample;
    private readonly ushort[] _edge = new ushort[EdgeStride * (2 * MaxSide + 16)];
    private readonly short[] _middle = new short[MaxSide * (2 * MaxSide + 16)];
    private readonly short[][] _raw = [new short[MaxSide * MaxSide], new short[MaxSide * MaxSide]];
    private readonly byte[] _mask = new byte[MaxSide * MaxSide];
    private readonly ushort[] _other = new ushort[MaxSide * MaxSide];

    internal InterPredictor(
        SequenceHeader sequence,
        FrameHeader header,
        FrameReferences references,
        ModeInfoReader modeInfo,
        Av1Plane[] planes,
        Func<BlockInfo, int, IntraBlock> geometry
    )
    {
        _header = header;
        _references = references;
        _modeInfo = modeInfo;
        _planes = planes;
        _geometry = geometry;
        _subX = sequence.SubsamplingX;
        _subY = sequence.SubsamplingY;
        _bitDepth = sequence.BitDepth;
        _between = sequence.BitDepth == 12 ? 2 : 4;
        _sample = new Rounding(0, 0, 0, (1 << sequence.BitDepth) - 1);
    }

    internal void Predict(BlockInfo block)
    {
        int planes = block.ChromaReference ? _planes.Length : 1;
        for (int p = 0; p < planes; p++)
        {
            if (block.IsCompound)
                PredictCompound(block, p);
            else
                PredictSingle(block, p);
        }
    }

    private void PredictSingle(BlockInfo block, int plane)
    {
        int sx = plane == 0 ? 0 : _subX;
        int sy = plane == 0 ? 0 : _subY;
        BlockSize size = block.Mode.Size;
        int bw = BlockSizes.MiWidth(size);
        int bh = BlockSizes.MiHeight(size);
        Av1Plane target = _planes[plane];
        int stride = target.Width;
        int r = block.MiRow;
        int c = block.MiCol;
        if (PredictParts(block, plane, sx, sy, bw, bh))
            return;

        int x = (c & (bw == 1 ? ~sx : ~0)) * 4 >> sx;
        int y = (r & (bh == 1 ? ~sy : ~0)) * 4 >> sy;
        int width = Math.Max(bw * 4 >> sx, 4);
        int height = Math.Max(bh * 4 >> sy, 4);
        Span<ushort> to = target.Samples.AsSpan(y * stride + x);
        WarpModel? warp = block.Motion == MotionMode.Warped ? block.Warp : GlobalWarp(block, block.Ref0, InterMode.Global);
        if (warp is { IsShear: true } && Math.Min(width, height) >= 8)
        {
            Warp(warp, block.Ref0 - 1, plane, x, y, width, height, MemoryMarshal.Cast<ushort, short>(to), stride, isRaw: false);
        }
        else
        {
            Move(block, plane, x, y, width, height, to, stride);
            if (block.Motion == MotionMode.Overlapped)
                Overlap(block, plane, sx, sy, bw, bh);
        }

        if (block.IsInterIntra)
            MixIntra(block, plane, sx, sy, to, y * stride + x, stride, width, height);
    }

    // The samples of a color plane that belong to several small blocks: each part moves as its own block, where all of
    // them come from other frames.
    private bool PredictParts(BlockInfo block, int plane, int sx, int sy, int bw, int bh)
    {
        bool isNarrow = bw == 1 && sx != 0;
        bool isLow = bh == 1 && sy != 0;
        if (!isNarrow && !isLow)
            return false;
        int r = block.MiRow;
        int c = block.MiCol;
        BlockInfo? left = isNarrow ? _modeInfo.Block(r, c - 1) : block;
        BlockInfo? above = isLow ? _modeInfo.Block(r - 1, c) : block;
        BlockInfo? corner = isNarrow && isLow ? _modeInfo.Block(r - 1, c - 1) : block;
        if (left is not { Ref0: > 0 } || above is not { Ref0: > 0 } || corner is not { Ref0: > 0 })
            return false;

        Av1Plane target = _planes[plane];
        int width = bw * 4 >> sx;
        int height = bh * 4 >> sy;
        if (isNarrow && isLow)
            Part(corner, c - 1, r - 1);
        if (isNarrow)
            Part(left, c - 1, r);
        if (isLow)
            Part(above, c, r - 1);
        Part(block, c, r);
        return true;

        void Part(BlockInfo from, int col, int row)
        {
            int x = col * 4 >> sx;
            int y = row * 4 >> sy;
            Move(from, plane, x, y, width, height, target.Samples.AsSpan(y * target.Width + x), target.Width);
        }
    }

    private void Move(BlockInfo from, int plane, int x, int y, int width, int height, Span<ushort> to, int stride) =>
        Move(
            from.Ref0 - 1,
            from.Mv0,
            from.FilterX,
            from.FilterY,
            plane,
            x,
            y,
            width,
            height,
            MemoryMarshal.Cast<ushort, short>(to),
            stride,
            isRaw: false
        );

    // gmv_warp_allowed: the model a block in a global mode is warped by, if any.
    private WarpModel? GlobalWarp(BlockInfo block, int reference, InterMode mode)
    {
        if (block.InterMode != mode || _header.ForceIntegerMv)
            return null;
        WarpModel model = _header.GlobalMotion[reference - 1];
        return model.Type > WarpType.Translation && !_references.Frames[reference - 1].IsScaled(_header) ? model : null;
    }

    private void PredictCompound(BlockInfo block, int plane)
    {
        int sx = plane == 0 ? 0 : _subX;
        int sy = plane == 0 ? 0 : _subY;
        BlockSize size = block.Mode.Size;
        int width = BlockSizes.Width(size) >> sx;
        int height = BlockSizes.Height(size) >> sy;
        int x = block.MiCol * 4 >> sx;
        int y = block.MiRow * 4 >> sy;
        for (int i = 0; i < 2; i++)
        {
            int reference = i == 0 ? block.Ref0 : block.Ref1;
            WarpModel? warp = GlobalWarp(block, reference, InterMode.GlobalGlobal);
            if (warp is { IsShear: true } && Math.Min(width, height) >= 8)
            {
                Warp(warp, reference - 1, plane, x, y, width, height, _raw[i], width, isRaw: true);
                continue;
            }

            Move(
                reference - 1,
                i == 0 ? block.Mv0 : block.Mv1,
                block.FilterX,
                block.FilterY,
                plane,
                x,
                y,
                width,
                height,
                _raw[i],
                width,
                isRaw: true
            );
        }

        Av1Plane target = _planes[plane];
        Span<short> to = MemoryMarshal.Cast<ushort, short>(target.Samples.AsSpan(y * target.Width + x));
        if (block.Compound is CompoundType.Average or CompoundType.Distance)
        {
            int share = block.Compound == CompoundType.Average ? 8 : _references.DistanceShare(block.Ref0 - 1, block.Ref1 - 1);
            Mix(_raw[0], _raw[1], to, share);
            return;
        }

        bool isTurned = block.Compound == CompoundType.Wedge ? block.WedgeSign : block.IsMaskInverse;
        short[] first = _raw[isTurned ? 1 : 0];
        short[] second = _raw[isTurned ? 0 : 1];
        ReadOnlySpan<byte> mask;
        if (block.Compound == CompoundType.Wedge)
        {
            mask = InterMasks.Wedge(
                BlockSizes.Width(size),
                BlockSizes.Height(size),
                sx + sy,
                plane > 0 && isTurned,
                block.WedgeIndex
            );
        }
        else
        {
            // The mask of the brightness serves the colors too.
            if (plane == 0)
                MotionSimd.Difference(first, second, _mask.AsSpan(0, width * height), _bitDepth + _between - 4);
            else if (plane == 1 && sx + sy > 0)
                HalveMask(width, height, sy, isTurned ? 1 : 0);
            mask = _mask.AsSpan(0, width * height);
        }

        MotionSimd.Mask(
            first,
            second,
            mask,
            to,
            target.Width,
            width,
            height,
            _sample with
            {
                Round = (32 << _between) + Bias * 64,
                Shift = _between + 6,
            }
        );

        void Mix(short[] first, short[] second, Span<short> to, int share) =>
            MotionSimd.Mix(
                first,
                second,
                to,
                target.Width,
                width,
                height,
                share,
                16,
                _sample with
                {
                    Round = (8 << _between) + Bias * 16,
                    Shift = _between + 4,
                }
            );
    }

    // The mask of the differences for colors with fewer samples; width and height are theirs.
    private void HalveMask(int width, int height, int down, int rounding)
    {
        int stride = 2 * width;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> upper = _mask.AsSpan((y << down) * stride, stride);
            ReadOnlySpan<byte> lower = _mask.AsSpan(((y << down) + down) * stride, stride);
            Span<byte> row = _mask.AsSpan(y * width, width);
            for (int x = 0; x < row.Length; x++)
            {
                int sum = upper[2 * x] + upper[2 * x + 1];
                row[x] = (byte)(
                    down == 0 ? (sum + 1 - rounding) >> 1 : (sum + lower[2 * x] + lower[2 * x + 1] + 2 - rounding) >> 2
                );
            }
        }
    }

    // obmc: at its upper and left edge a block takes on what its neighbours' motion would give there.
    private void Overlap(BlockInfo block, int plane, int sx, int sy, int bw, int bh)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        Av1Plane target = _planes[plane];
        int stride = target.Width;
        int x = c * 4 >> sx;
        int y = r * 4 >> sy;
        Span<byte> weights = stackalloc byte[MaxSide];
        if (_modeInfo.Up(r) && (plane == 0 || (bw * 4 >> sx) + (bh * 4 >> sy) >= 16))
        {
            int high = Math.Min(bh, 16) >> 1;
            int end = Math.Min(bw, _header.MiCols - c);
            int most = Math.Min(Math.ILogB(bw), 4);
            for (int at = 0, i = 0; at < end && i < most; )
            {
                BlockInfo neighbour = _modeInfo.Block(r - 1, c + at + 1)!;
                int step = Math.Clamp(BlockSizes.MiWidth(neighbour.Mode.Size), 2, 16);
                if (neighbour.Ref0 > 0)
                {
                    int width = Math.Min(step, bw) * 4 >> sx;
                    int left = x + (at * 4 >> sx);
                    Move(neighbour, plane, left, y, width, (high * 3 + 3 >> 2) * 4 >> sy, _other, width);
                    ReadOnlySpan<byte> shares = InterMasks.Overlap(high * 4 >> sy);
                    for (int row = 0; row < shares.Length; row++)
                    {
                        weights[..width].Fill(shares[row]);
                        MotionSimd.Blend(
                            target.Samples.AsSpan((y + row) * stride + left, width),
                            _other.AsSpan(row * width, width),
                            weights[..width]
                        );
                    }

                    i++;
                }

                at += step;
            }
        }

        if (_modeInfo.Left(c))
        {
            int wide = Math.Min(bw, 16) >> 1;
            int end = Math.Min(bh, _header.MiRows - r);
            int most = Math.Min(Math.ILogB(bh), 4);
            for (int at = 0, i = 0; at < end && i < most; )
            {
                BlockInfo neighbour = _modeInfo.Block(r + at + 1, c - 1)!;
                int step = Math.Clamp(BlockSizes.MiHeight(neighbour.Mode.Size), 2, 16);
                if (neighbour.Ref0 > 0)
                {
                    int width = wide * 4 >> sx;
                    int height = Math.Min(step, bh) * 4 >> sy;
                    int top = y + (at * 4 >> sy);
                    Move(neighbour, plane, x, top, width, height, _other, width);
                    ReadOnlySpan<byte> shares = InterMasks.Overlap(width);
                    for (int row = 0; row < height; row++)
                    {
                        MotionSimd.Blend(
                            target.Samples.AsSpan((top + row) * stride + x, shares.Length),
                            _other.AsSpan(row * width, shares.Length),
                            shares
                        );
                    }

                    i++;
                }

                at += step;
            }
        }
    }

    // The prediction from the block's surroundings, mixed with the one from another frame.
    private void MixIntra(
        BlockInfo block,
        int plane,
        int sx,
        int sy,
        Span<ushort> to,
        int offset,
        int stride,
        int width,
        int height
    )
    {
        for (int row = 0; row < height; row++)
            to.Slice(row * stride, width).CopyTo(_other.AsSpan(row * width));
        PredictionMode mode = block.InterIntra switch
        {
            InterIntraMode.Dc => PredictionMode.Dc,
            InterIntraMode.Vertical => PredictionMode.V,
            InterIntraMode.Horizontal => PredictionMode.H,
            _ => PredictionMode.Smooth,
        };
        TxSize txSize = TxSizes.FromSides(width, height);
        IntraEdges edges = IntraEdge.Availability(_geometry(block, plane), txSize, 0, 0, mode, 0, false);
        IntraPredictor.Predict(mode, 0, null, txSize, edges, _planes[plane].Samples, offset, stride, _bitDepth);
        BlockSize size = block.Mode.Size;
        ReadOnlySpan<byte> mask = block.UsesWedge
            ? InterMasks.Wedge(BlockSizes.Width(size), BlockSizes.Height(size), sx + sy, false, block.WedgeIndex)
            : InterMasks.InterIntra(width, height, block.InterIntra);
        Span<byte> rest = stackalloc byte[32];
        for (int row = 0; row < height; row++)
        {
            for (int x = 0; x < width; x++)
                rest[x] = (byte)(64 - mask[row * width + x]);
            MotionSimd.Blend(to.Slice(row * stride, width), _other.AsSpan(row * width, width), rest[..width]);
        }
    }

    // mc: a block at (x, y) of a plane from where the vector points in a reference, as samples or, raw, as numbers to
    // be mixed.
    private void Move(
        int reference,
        MotionVector vector,
        int filterX,
        int filterY,
        int plane,
        int x,
        int y,
        int width,
        int height,
        Span<short> to,
        int stride,
        bool isRaw
    )
    {
        int sx = plane == 0 ? 0 : _subX;
        int sy = plane == 0 ? 0 : _subY;
        DecodedFrame frame = _references.Frames[reference];
        Av1Plane from = PlaneOf(frame.Picture, plane);
        ReadOnlySpan<short> across = InterFilters.Kind(filterX, width);
        ReadOnlySpan<short> down = InterFilters.Kind(filterY, height);
        int positionX = (x << 4) + vector.Col * (2 >> sx);
        int positionY = (y << 4) + vector.Row * (2 >> sy);
        if (frame.IsScaled(_header))
        {
            MoveScaled(reference, from, positionX, positionY, across, down, width, height, to, stride, isRaw);
            return;
        }

        int partX = positionX & 15;
        int partY = positionY & 15;
        int moreX = partX != 0 ? Before : 0;
        int moreY = partY != 0 ? Before : 0;
        ReadOnlySpan<short> source = Fetch(
            from,
            (positionX >> 4) - moreX,
            (positionY >> 4) - moreY,
            width + (partX != 0 ? Around : 0),
            height + (partY != 0 ? Around : 0),
            out int sourceStride
        );
        across = across.Slice(partX * InterFilters.Taps, InterFilters.Taps);
        down = down.Slice(partY * InterFilters.Taps, InterFilters.Taps);
        if (partX != 0 && partY != 0)
        {
            MotionSimd.Filter(
                source,
                sourceStride,
                1,
                _middle,
                MaxSide,
                width,
                height + Around,
                across,
                new Rounding(1 << (6 - _between) >> 1, 6 - _between, short.MinValue, short.MaxValue)
            );
            MotionSimd.Filter(
                _middle,
                MaxSide,
                MaxSide,
                to,
                stride,
                width,
                height,
                down,
                isRaw ? Raw(6) : _sample with { Round = 32 << _between, Shift = 6 + _between }
            );
        }
        else if (partX != 0)
        {
            MotionSimd.Filter(
                source,
                sourceStride,
                1,
                to,
                stride,
                width,
                height,
                across,
                isRaw ? Raw(6 - _between) : _sample with { Round = 32 + (1 << (6 - _between) >> 1), Shift = 6 }
            );
        }
        else if (partY != 0)
        {
            MotionSimd.Filter(
                source,
                sourceStride,
                sourceStride,
                to,
                stride,
                width,
                height,
                down,
                isRaw ? Raw(6 - _between) : _sample with { Round = 32, Shift = 6 }
            );
        }
        else
        {
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<short> samples = source.Slice(row * sourceStride, width);
                Span<short> result = to.Slice(row * stride, width);
                if (!isRaw)
                {
                    samples.CopyTo(result);
                    continue;
                }

                for (int i = 0; i < result.Length; i++)
                    result[i] = (short)((samples[i] << _between) - Bias);
            }
        }
    }

    private static Rounding Raw(int shift) => new((1 << shift >> 1) - (Bias << shift), shift, short.MinValue, short.MaxValue);

    private static Av1Plane PlaneOf(Av1Picture picture, int plane) =>
        plane == 0 ? picture.Y
        : plane == 1 ? picture.U!
        : picture.V!;

    // The samples at (x, y) of a plane, which repeats its edges without end.
    private ReadOnlySpan<short> Fetch(Av1Plane plane, int x, int y, int width, int height, out int stride)
    {
        if (x >= 0 && y >= 0 && x + width <= plane.Width && y + height <= plane.Height)
        {
            stride = plane.Width;
            return MemoryMarshal.Cast<ushort, short>(plane.Samples.AsSpan(y * stride + x));
        }

        stride = EdgeStride;
        int left = Math.Clamp(-x, 0, width);
        int right = Math.Clamp(x + width - plane.Width, 0, width);
        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<ushort> samples = plane.Samples.AsSpan(
                Math.Clamp(y + row, 0, plane.Height - 1) * plane.Width,
                plane.Width
            );
            Span<ushort> to = _edge.AsSpan(row * EdgeStride, width);
            if (left + right < width)
                samples.Slice(x + left, width - left - right).CopyTo(to[left..]);
            to[..left].Fill(samples[0]);
            to[(width - right)..].Fill(samples[^1]);
        }

        return MemoryMarshal.Cast<ushort, short>(_edge.AsSpan());
    }

    // mc_scaled: from a reference of another size, every sample from its own place in it.
    private void MoveScaled(
        int reference,
        Av1Plane from,
        int positionX,
        int positionY,
        ReadOnlySpan<short> across,
        ReadOnlySpan<short> down,
        int width,
        int height,
        Span<short> to,
        int stride,
        bool isRaw
    )
    {
        (int scaleX, int scaleY) = _references.Scale(reference);
        int startX = Scale(positionX, scaleX);
        int startY = Scale(positionY, scaleY);
        int stepX = (scaleX + 8) >> 4;
        int stepY = (scaleY + 8) >> 4;
        int left = startX >> StepBits;
        int top = startY >> StepBits;
        int wide = ((startX + (width - 1) * stepX) >> StepBits) + 1 - left;
        int high = ((startY + (height - 1) * stepY) >> StepBits) + 1 - top;
        ReadOnlySpan<short> source = Fetch(from, left - Before, top - Before, wide + Around, high + Around, out int sourceStride);
        int part = (1 << StepBits) - 1;
        int shift = 6 - _between;
        for (int row = 0; row < high + Around; row++)
        {
            ReadOnlySpan<short> samples = source.Slice(row * sourceStride, wide + Around);
            Span<short> result = _middle.AsSpan(row * MaxSide, width);
            for (int x = 0, at = startX & part; x < result.Length; x++, at += stepX)
            {
                int sum = Sum(
                    samples.Slice(at >> StepBits, InterFilters.Taps),
                    across.Slice(((at & part) >> 6) * InterFilters.Taps, InterFilters.Taps)
                );
                result[x] = (short)((sum + (1 << shift >> 1)) >> shift);
            }
        }

        Rounding rounding = isRaw ? Raw(6) : _sample with { Round = 32 << _between, Shift = 6 + _between };
        for (int row = 0, at = startY & part; row < height; row++, at += stepY)
        {
            MotionSimd.Filter(
                _middle.AsSpan((at >> StepBits) * MaxSide),
                MaxSide,
                MaxSide,
                to[(row * stride)..],
                stride,
                width,
                1,
                down.Slice(((at & part) >> 6) * InterFilters.Taps, InterFilters.Taps),
                rounding
            );
        }

        static int Scale(int position, int scale)
        {
            long moved = (long)position * scale + (scale - 0x4000) * 8;
            int rounded = (int)((Math.Abs(moved) + 128) >> 8);
            return (moved < 0 ? -rounded : rounded) + 32;
        }
    }

    private static int Sum(ReadOnlySpan<short> samples, ReadOnlySpan<short> taps)
    {
        int sum = 0;
        for (int i = 0; i < taps.Length; i++)
            sum += samples[i] * taps[i];
        return sum;
    }

    // warp_affine: squares of 8 samples, each row and column of which has filters of its own.
    private void Warp(
        WarpModel model,
        int reference,
        int plane,
        int x,
        int y,
        int width,
        int height,
        Span<short> to,
        int stride,
        bool isRaw
    )
    {
        const int Side = 8;
        int sx = plane == 0 ? 0 : _subX;
        int sy = plane == 0 ? 0 : _subY;
        Av1Plane from = PlaneOf(_references.Frames[reference].Picture, plane);
        ReadOnlySpan<int> matrix = model.Matrix;
        Span<short> middle = _middle.AsSpan(0, Side * (Side + Around));
        Rounding rounding = isRaw
            ? new Rounding(64 - (Bias << 7), 7, short.MinValue, short.MaxValue)
            : _sample with
            {
                Round = 64 << _between,
                Shift = 7 + _between,
            };
        int shift = 7 - _between;
        Span<short> column = stackalloc short[InterFilters.Taps];
        for (int row = 0; row < height; row += Side)
        {
            int middleY = (y + row + 4) << sy;
            for (int col = 0; col < width; col += Side)
            {
                int middleX = (x + col + 4) << sx;
                long sourceX = ((long)matrix[2] * middleX + (long)matrix[3] * middleY + matrix[0]) >> sx;
                long sourceY = ((long)matrix[4] * middleX + (long)matrix[5] * middleY + matrix[1]) >> sy;
                int left = Place(sourceX) - 4 - Before;
                int top = Place(sourceY) - 4 - Before;
                int partX = (((int)sourceX & 0xffff) - model.Alpha * 4 - model.Beta * 7) & ~63;
                int partY = (((int)sourceY & 0xffff) - model.Gamma * 4 - model.Delta * 4) & ~63;
                ReadOnlySpan<short> source = Fetch(from, left, top, Side + Around, Side + Around, out int sourceStride);
                for (int i = 0; i < Side + Around; i++, partX += model.Beta)
                {
                    ReadOnlySpan<short> samples = source.Slice(i * sourceStride, Side + Around);
                    for (int j = 0, at = partX; j < Side; j++, at += model.Alpha)
                    {
                        int sum = Sum(samples.Slice(j, InterFilters.Taps), InterFilters.Warp(at));
                        middle[i * Side + j] = (short)((sum + (1 << shift >> 1)) >> shift);
                    }
                }

                for (int i = 0; i < Side; i++, partY += model.Delta)
                {
                    Span<short> result = to.Slice((row + i) * stride + col, Side);
                    for (int j = 0, at = partY; j < Side; j++, at += model.Gamma)
                    {
                        for (int k = 0; k < column.Length; k++)
                            column[k] = middle[(i + k) * Side + j];
                        int sum = Sum(column, InterFilters.Warp(at)) + rounding.Round;
                        result[j] = (short)Math.Clamp(sum >> rounding.Shift, rounding.Low, rounding.High);
                    }
                }
            }
        }

        // Far outside, every sample is the edge's.
        static int Place(long position) => (int)Math.Clamp(position >> 16, -(1 << 20), 1 << 20);
    }
}
