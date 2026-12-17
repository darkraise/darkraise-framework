// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_group.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// DecodeGroup and DecodeGroupImpl: each varblock's quantised coefficients read from every pass's entropy stream of the
// group (DecodeACVarBlock, each pass's shifted into the same block), dequantised with chroma from luma (DequantBlock),
// its lowest frequencies taken from the DC image, and transformed into the frame's pixel planes. A subsampled channel
// has a block only where the block's position is a multiple of its subsampling (LoadBlock), at the shifted position
// of its DC, non-zero counts and pixels. One decoder serves a frame's groups in turn.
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

    public JxlGroupDecoder(JxlVarDctFrame frame, float[] quantBiases, uint xQmScale, uint bQmScale)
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
    }

    // The group of blocks at (x0, y0), width x height, read from readers, one per pass; shifts are the passes'
    // coefficient shifts.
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
            cancellationToken.ThrowIfCancellationRequested();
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

                        int blockCtx = blockContext.Context(frame.QuantDc[row + bx], frame.QuantField[row + bx], ord, c);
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
    private void Dequantize(JxlVarDctFrame frame, JxlAcStrategyType type, int size, float scaled, float xcc, float bcc)
    {
        float scaledX = scaled * _xDmMultiplier;
        float scaledB = scaled * _bDmMultiplier;
        var (table, offset) = frame.Matrices.Matrix(type, 0);
        ReadOnlySpan<float> biases = _biases;
        for (int k = 0; k < size; k++)
        {
            float xMul = table[offset + k] * scaledX;
            float yMul = table[offset + size + k] * scaled;
            float bMul = table[offset + (2 * size) + k] * scaledB;
            float dequantXcc = JxlQuantizer.AdjustQuantBias(0, _quantized[k], biases) * xMul;
            float dequantY = JxlQuantizer.AdjustQuantBias(1, _quantized[size + k], biases) * yMul;
            float dequantBcc = JxlQuantizer.AdjustQuantBias(2, _quantized[(2 * size) + k], biases) * bMul;
            _block[k] = MathF.FusedMultiplyAdd(xcc, dequantY, dequantXcc);
            _block[size + k] = dequantY;
            _block[(2 * size) + k] = MathF.FusedMultiplyAdd(bcc, dequantY, dequantBcc);
        }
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
