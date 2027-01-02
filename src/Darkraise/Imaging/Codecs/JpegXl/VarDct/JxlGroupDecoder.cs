// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_group.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// DecodeGroup and DecodeGroupImpl: each varblock's quantised coefficients read from every pass's entropy stream of the
// group (DecodeACVarBlock, each pass's shifted into the same block), dequantised with chroma from luma (DequantBlock),
// its lowest frequencies taken from the DC image, and transformed into the frame's pixel planes. A subsampled channel
// has a block only where the block's position is a multiple of its subsampling (LoadBlock), at the shifted position
// of its DC, non-zero counts and pixels. One decoder serves a frame's groups in turn. A frame rebuilt as a JPEG keeps
// each block's quantised coefficients in its JPEG component instead, transposed, with the chroma from luma a
// recompressed 4:4:4 JPEG signals added back in fixed point, and the DC from the undequantised DC image.
internal sealed class JxlGroupDecoder
{
    // kGroupDimInBlocks: the non-zero count planes are this square whatever the group size (GroupDecCache).
    private const int GroupDimInBlocks = 32;

    private static ReadOnlySpan<int> ChannelOrder => [1, 0, 2];

    private readonly JxlTransforms _transforms = new();

    // GroupDecCache's num_nzeroes: per pass, per channel.
    private readonly int[][][] _nonZeros;
    private readonly int[] _quantized;
    private readonly float[] _block;
    private readonly float[] _biases;
    private readonly float _xDmMultiplier;
    private readonly float _bDmMultiplier;

    // The JPEG mode's components, each channel's component, its DC offset (1024 / the DC step without a colour
    // transform) and the fixed-point chroma-from-luma table; the Y block kept for the chroma blocks.
    private readonly JxlJpegData? _jpeg;
    private readonly int[] _jpegOrder = [];
    private readonly bool _jpegGray;
    private readonly int[] _dcOff = new int[3];
    private readonly int[] _scaledQtable = [];
    private readonly int[] _transposedY = new int[64];

    public JxlGroupDecoder(
        JxlVarDctFrame frame,
        float[] quantBiases,
        uint xQmScale,
        uint bQmScale,
        JxlColorTransform transform,
        JxlJpegData? jpeg
    )
    {
        int log2 = 0;
        for (int raw = 0; raw < JxlAcStrategy.NumValidStrategies; raw++)
        {
            if ((frame.UsedAcs & (1u << raw)) != 0)
            {
                log2 = Math.Max(log2, JxlAcStrategy.Log2CoveredBlocks((JxlAcStrategyType)raw));
            }
        }

        int size = 64 << log2;
        _quantized = new int[3 * size];
        _block = new float[3 * size];
        _biases = quantBiases;
        _nonZeros = new int[frame.Passes][][];
        for (int pass = 0; pass < _nonZeros.Length; pass++)
        {
            _nonZeros[pass] =
            [
                new int[GroupDimInBlocks * GroupDimInBlocks],
                new int[GroupDimInBlocks * GroupDimInBlocks],
                new int[GroupDimInBlocks * GroupDimInBlocks],
            ];
        }

        // PassesDecoderState::Init.
        _xDmMultiplier = MathF.Pow(1 / 1.25f, xQmScale - 2.0f);
        _bDmMultiplier = MathF.Pow(1 / 1.25f, bQmScale - 2.0f);
        if (jpeg is null)
        {
            return;
        }

        if (!frame.Correlation.IsJpegCompatible)
        {
            throw new MalformedFileException("A JPEG XL frame's chroma from luma cannot be rebuilt as a JPEG.");
        }

        _jpeg = jpeg;
        _jpegGray = jpeg.Components.Length == 1;
        _jpegOrder = JxlJpegFrame.Order(transform, _jpegGray);
        int[] qtable = JxlJpegFrame.RawTable(frame.Matrices);
        _scaledQtable = new int[3 * 64];
        for (int c = 0; c < 3; c++)
        {
            if (transform == JxlColorTransform.None)
            {
                _dcOff[c] = 1024 / qtable[64 * c];
            }

            for (int i = 0; i < 64; i++)
            {
                // Transposed, as it applies to the transposed block.
                int n = qtable[64 + i];
                int d = qtable[(64 * c) + i];
                if (n <= 0 || d <= 0 || n >= 65536 || d >= 65536)
                {
                    throw new MalformedFileException("A JPEG XL frame's JPEG quantisation table is out of range.");
                }

                _scaledQtable[(64 * c) + ((i % 8) * 8) + (i / 8)] = (1 << JxlColorCorrelation.CflFixedPointPrecision) * n / d;
            }
        }
    }

    // The group of blocks at (x0, y0), width x height, read from readers, one per pass; shifts are the passes'
    // coefficient shifts.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Decode(
        JxlVarDctFrame frame,
        JxlBitReader[] readers,
        int x0,
        int y0,
        int width,
        int height,
        uint[] shifts,
        CancellationToken cancellationToken
    )
    {
        var blockContext = frame.BlockContext;
        int passes = readers.Length;
        var contextOffsets = new int[passes];
        var codes = new JxlEntropyCode[passes];
        var decoders = new JxlEntropyDecoder[passes];
        var orders = new int[passes][];
        int histogramBits = JxlBitReader.CeilLog2Nonzero((uint)frame.NumHistograms);
        for (int pass = 0; pass < passes; pass++)
        {
            // Select which histogram set to use among those of the current pass.
            int histogram = histogramBits != 0 ? (int)readers[pass].ReadBits(histogramBits) : 0;
            if (histogram >= frame.NumHistograms)
            {
                throw new MalformedFileException("A JPEG XL group selects a histogram the frame does not have.");
            }

            contextOffsets[pass] = histogram * blockContext.NumAcContexts;
            codes[pass] = frame.Code(pass);
            decoders[pass] = JxlEntropyDecoder.Create(codes[pass], readers[pass], long.MaxValue);
            orders[pass] = frame.Order(pass);
        }

        var correlation = frame.Correlation;
        var quantizer = frame.Quantizer;
        float invGlobalScale = quantizer.InvGlobalScale;
        int xBlocks = frame.XBlocks;
        int stride = 8 * xBlocks;
        var subsampling = frame.Subsampling;
        Span<int> hshift = [subsampling.HShift(0), subsampling.HShift(1), subsampling.HShift(2)];
        Span<int> vshift = [subsampling.VShift(0), subsampling.VShift(1), subsampling.VShift(2)];
        Span<int> sbx = stackalloc int[3];
        Span<int> sby = stackalloc int[3];
        Span<int> dcOffset = stackalloc int[3];
        for (int by = 0; by < height; by++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.AcBlockRow, by, cancellationToken);
            for (int c = 0; c < 3; c++)
            {
                sby[c] = by >> vshift[c];
            }

            int row = ((y0 + by) * xBlocks) + x0;
            int ty = (y0 + by) / JxlColorCorrelation.TileDimInBlocks;
            int bx = 0;
            for (int tx = 0; tx < (width + 7) / 8; tx++)
            {
                int tile = (ty * frame.TilesX) + tx + (x0 / JxlColorCorrelation.TileDimInBlocks);
                float xcc = correlation.YToXRatio(frame.YToX[tile]);
                float bcc = correlation.YToBRatio(frame.YToB[tile]);
                for (; bx < width && bx < (tx + 1) * JxlColorCorrelation.TileDimInBlocks; )
                {
                    byte strategy = frame.Strategy[row + bx];
                    var type = (JxlAcStrategyType)(strategy >> 1);
                    int coveredX = JxlAcStrategy.CoveredBlocksX(type);
                    if ((strategy & 1) == 0)
                    {
                        bx += coveredX;
                        continue;
                    }

                    int log2 = JxlAcStrategy.Log2CoveredBlocks(type);
                    int covered = 1 << log2;
                    int size = covered * 64;
                    Array.Clear(_quantized, 0, 3 * size);
                    int ord = JxlCoeffOrder.StrategyOrder(type);
                    for (int c = 0; c < 3; c++)
                    {
                        sbx[c] = bx >> hshift[c];
                        dcOffset[c] = ((((y0 >> vshift[c]) + sby[c]) * xBlocks) + (x0 >> hshift[c])) + sbx[c];
                    }

                    foreach (int c in ChannelOrder)
                    {
                        if (!HasBlock(c, bx, by, sbx, sby, hshift, vshift))
                        {
                            continue;
                        }

                        // DecodeACVarBlock reads qdc_row at the full-resolution block, qf_row at the channel's own.
                        int blockCtx = blockContext.Context(frame.QuantDc[row + bx], frame.QuantField[row + sbx[c]], ord, c);
                        for (int pass = 0; pass < passes; pass++)
                        {
                            ReadVarBlock(
                                decoders[pass],
                                codes[pass],
                                blockContext,
                                contextOffsets[pass],
                                blockCtx,
                                type,
                                log2,
                                _nonZeros[pass][c],
                                sbx[c],
                                sby[c],
                                orders[pass],
                                JxlCoeffOrder.Offset(ord, c),
                                c * size,
                                (int)shifts[pass]
                            );
                        }
                    }

                    if (_jpeg is not null)
                    {
                        StoreJpeg(frame, type, x0, y0, bx, by, sbx, sby, hshift, vshift, dcOffset, tile);
                        bx += coveredX;
                        continue;
                    }

                    Dequantize(frame, type, size, invGlobalScale / frame.QuantField[row + bx], xcc, bcc);
                    for (int c = 0; c < 3; c++)
                    {
                        _transforms.LowestFrequenciesFromDc(type, frame.Dc[c], dcOffset[c], xBlocks, _block, c * size);
                    }

                    foreach (int c in ChannelOrder)
                    {
                        if (!HasBlock(c, bx, by, sbx, sby, hshift, vshift))
                        {
                            continue;
                        }

                        int pixel = (8 * ((y0 >> vshift[c]) + sby[c]) * stride) + (8 * ((x0 >> hshift[c]) + sbx[c]));
                        _transforms.ToPixels(type, _block, c * size, frame.Pixels[c], pixel, stride);
                    }

                    bx += coveredX;
                }
            }
        }

        foreach (var decoder in decoders)
        {
            decoder.CheckFinalState();
        }
    }

    // The block's coefficients into its JPEG components: transposed, saturated to 16 bits, chroma from luma restored in
    // a 4:4:4 frame, the DC from the DC image; any coefficient past +-4095 is refused.
    private void StoreJpeg(
        JxlVarDctFrame frame,
        JxlAcStrategyType type,
        int x0,
        int y0,
        int bx,
        int by,
        ReadOnlySpan<int> sbx,
        ReadOnlySpan<int> sby,
        ReadOnlySpan<int> hshift,
        ReadOnlySpan<int> vshift,
        ReadOnlySpan<int> dcOffset,
        int tile
    )
    {
        if (type != JxlAcStrategyType.Dct)
        {
            throw new MalformedFileException("A JPEG XL frame rebuilt as a JPEG uses a transform other than the 8x8 DCT.");
        }

        var jpeg = _jpeg!;
        bool noCfl = !frame.Subsampling.Is444 || (frame.YToX[tile] == 0 && frame.YToB[tile] == 0);
        foreach (int c in ChannelOrder)
        {
            if ((_jpegGray && c != 1) || !HasBlock(c, bx, by, sbx, sby, hshift, vshift))
            {
                continue;
            }

            var component = jpeg.Components[_jpegOrder[c]];
            long position = ((long)component.WidthInBlocks * ((y0 >> vshift[c]) + sby[c]) + (x0 >> hshift[c]) + sbx[c]) * 64;
            if (position < 0 || position + 64 > component.Coefficients.Length)
            {
                throw new MalformedFileException("The JPEG XL jbrd box's components do not hold the frame's blocks.");
            }

            var target = component.Coefficients.AsSpan((int)position, 64);
            var block = _quantized.AsSpan(c * 64, 64);
            Transpose8x8(block);
            if (noCfl)
            {
                for (int i = 0; i < 64; i++)
                {
                    target[i] = Saturate(block[i]);
                }
            }
            else if (c == 1)
            {
                block.CopyTo(_transposedY);
                for (int i = 0; i < 64; i++)
                {
                    target[i] = Saturate(block[i]);
                }
            }
            else
            {
                int scale = JxlColorCorrelation.RatioJpeg(c == 0 ? frame.YToX[tile] : frame.YToB[tile]);
                const int Round = 1 << (JxlColorCorrelation.CflFixedPointPrecision - 1);
                for (int i = 0; i < 64; i++)
                {
                    int coefficientScale =
                        unchecked((_scaledQtable[(c * 64) + i] * scale) + Round) >> JxlColorCorrelation.CflFixedPointPrecision;
                    int cfl =
                        unchecked((_transposedY[i] * coefficientScale) + Round) >> JxlColorCorrelation.CflFixedPointPrecision;
                    target[i] = Saturate(unchecked(block[i] + cfl));
                }
            }

            target[0] = (short)Math.Clamp(frame.Dc[c][dcOffset[c]] - _dcOff[c], -2047f, 2047f);
            foreach (short coefficient in target)
            {
                if (coefficient is > 4095 or < -4095)
                {
                    throw new MalformedFileException("A JPEG XL frame's JPEG DCT coefficients are out of range.");
                }
            }
        }
    }

    // Transpose8x8InPlace.
    private static void Transpose8x8(Span<int> block)
    {
        for (int y = 0; y < 8; y++)
        {
            for (int x = y + 1; x < 8; x++)
            {
                (block[(y * 8) + x], block[(x * 8) + y]) = (block[(x * 8) + y], block[(y * 8) + x]);
            }
        }
    }

    // DemoteTo of 32-bit lanes to 16 bits, which saturates.
    private static short Saturate(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    // Whether channel c has a block at (bx, by): the position is a multiple of its subsampling.
    private static bool HasBlock(
        int c,
        int bx,
        int by,
        ReadOnlySpan<int> sbx,
        ReadOnlySpan<int> sby,
        ReadOnlySpan<int> hshift,
        ReadOnlySpan<int> vshift
    ) => sbx[c] << hshift[c] == bx && sby[c] << vshift[c] == by;

    // DecodeACVarBlock: the number of non-zero coefficients, predicted from the blocks above and to the left, then each
    // coefficient in the channel's order until that many were read.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ReadVarBlock(
        JxlEntropyDecoder decoder,
        JxlEntropyCode code,
        JxlBlockContextMap blockContext,
        int contextOffset,
        int blockCtx,
        JxlAcStrategyType type,
        int log2,
        int[] nonZeros,
        int bx,
        int by,
        int[] order,
        int orderOffset,
        int blockOffset,
        int shift
    )
    {
        int covered = 1 << log2;
        int size = covered * 64;
        int predicted = PredictFromTopAndLeft(nonZeros, bx, by, 32);
        int nzeroContext = blockContext.NonZeroContext(predicted, blockCtx) + contextOffset;
        uint nzeros = Read(decoder, code, nzeroContext);
        if (nzeros > size - covered)
        {
            throw new MalformedFileException($"A JPEG XL varblock of {covered} blocks has {nzeros} non-zero coefficients.");
        }

        int perBlock = (int)((nzeros + covered - 1) >> log2);
        for (int y = 0; y < JxlAcStrategy.CoveredBlocksY(type); y++)
        {
            nonZeros.AsSpan(((by + y) * GroupDimInBlocks) + bx, JxlAcStrategy.CoveredBlocksX(type)).Fill(perBlock);
        }

        int histogramOffset = contextOffset + blockContext.ZeroDensityContextsOffset(blockCtx);
        int prev = nzeros > size / 16 ? 0 : 1;
        for (int k = covered; k < size && nzeros != 0; k++)
        {
            int context = histogramOffset + JxlBlockContextMap.ZeroDensityContext((int)nzeros, k, covered, log2, prev);
            uint u = Read(decoder, code, context);
            uint magnitude = u >> 1;
            uint negative = ~u & 1;
            int coefficient = unchecked((int)(magnitude ^ (negative - 1))) << shift;
            _quantized[blockOffset + order[orderOffset + k]] += coefficient;
            prev = u != 0 ? 1 : 0;
            nzeros -= (uint)prev;
        }

        if (nzeros != 0)
        {
            throw new MalformedFileException("A JPEG XL varblock ends before its non-zero coefficients.");
        }
    }

    // The context map is extended by kZeroDensityContextLimit - kZeroDensityContextCount entries of cluster 0, which the
    // last block context's zero-density contexts can reach.
    private static uint Read(JxlEntropyDecoder decoder, JxlEntropyCode code, int context) =>
        decoder.ReadHybridUintClustered(context < code.Contexts ? code.Cluster(context) : 0);

    // DequantBlock and DequantLane: X and B dequantised with their luma correlation added.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Dequantize(JxlVarDctFrame frame, JxlAcStrategyType type, int size, float scaled, float xcc, float bcc)
    {
        float scaledX = scaled * _xDmMultiplier;
        float scaledB = scaled * _bDmMultiplier;
        var (table, offset) = frame.Matrices.Matrix(type, 0);
        Dequantize(_quantized, _block, table.AsSpan(offset), size, (scaledX, scaled, scaledB), (xcc, bcc), _biases);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void Dequantize(
        ReadOnlySpan<int> quantized,
        Span<float> block,
        ReadOnlySpan<float> table,
        int size,
        (float X, float Y, float B) scales,
        (float X, float B) fromLuma,
        ReadOnlySpan<float> biases
    )
    {
        SimdWidth width = JxlSimd.Width;
        int k = 0;
        if (width == SimdWidth.V256)
            k = Dequantize<JxlLane256>(quantized, block, table, size, k, scales, fromLuma, biases);
        if (width != SimdWidth.Scalar)
            k = Dequantize<JxlLane128>(quantized, block, table, size, k, scales, fromLuma, biases);
        Dequantize<JxlScalarLane>(quantized, block, table, size, k, scales, fromLuma, biases);
    }

    // The coefficients of the three channels from k while a whole lane fits; returns where it stopped.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Dequantize<T>(
        ReadOnlySpan<int> quantized,
        Span<float> block,
        ReadOnlySpan<float> table,
        int size,
        int k,
        (float X, float Y, float B) scales,
        (float X, float B) fromLuma,
        ReadOnlySpan<float> biases
    )
        where T : unmanaged, IJxlLane<T>
    {
        ReadOnlySpan<int> quantizedX = quantized[..size],
            quantizedY = quantized.Slice(size, size),
            quantizedB = quantized.Slice(2 * size, size);
        ReadOnlySpan<float> tableX = table[..size],
            tableY = table.Slice(size, size),
            tableB = table.Slice(2 * size, size);
        Span<float> blockX = block[..size],
            blockY = block.Slice(size, size),
            blockB = block.Slice(2 * size, size);
        T scaleX = T.Splat(scales.X),
            scaleY = T.Splat(scales.Y),
            scaleB = T.Splat(scales.B),
            xcc = T.Splat(fromLuma.X),
            bcc = T.Splat(fromLuma.B),
            biasX = T.Splat(biases[0]),
            biasY = T.Splat(biases[1]),
            biasB = T.Splat(biases[2]),
            reciprocal = T.Splat(-biases[3]);
        for (; k + T.Count <= size; k += T.Count)
        {
            T x =
                JxlQuantizer.AdjustQuantBias(T.LoadIntegers(quantizedX[k..]), biasX, reciprocal) * (T.Load(tableX[k..]) * scaleX);
            T y =
                JxlQuantizer.AdjustQuantBias(T.LoadIntegers(quantizedY[k..]), biasY, reciprocal) * (T.Load(tableY[k..]) * scaleY);
            T b =
                JxlQuantizer.AdjustQuantBias(T.LoadIntegers(quantizedB[k..]), biasB, reciprocal) * (T.Load(tableB[k..]) * scaleB);
            T.Store(T.MulAdd(xcc, y, x), blockX[k..]);
            T.Store(y, blockY[k..]);
            T.Store(T.MulAdd(bcc, y, b), blockB[k..]);
        }

        return k;
    }

    // PredictFromTopAndLeft over the group's non-zero counts.
    private static int PredictFromTopAndLeft(int[] nonZeros, int x, int y, int defaultValue)
    {
        int at = (y * GroupDimInBlocks) + x;
        if (x == 0)
        {
            return y == 0 ? defaultValue : nonZeros[at - GroupDimInBlocks];
        }

        if (y == 0)
        {
            return nonZeros[at - 1];
        }

        return (nonZeros[at - GroupDimInBlocks] + nonZeros[at - 1] + 1) / 2;
    }
}
