// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/predictor_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// Also ports the C versions of the src/dsp/lossless_enc.c functions the transforms use (VP8LPredictorsSub,
// VP8LTransformColor, VP8LCollectColorRedTransforms, VP8LCollectColorBlueTransforms,
// VP8LSubtractGreenFromBlueAndRed) and the VP8LPredictors of src/dsp/lossless.c. VP8LOptimizeSampling is
// Vp8LEncoder.OptimizeSampling.
internal static partial class Vp8LPredictorEncoder
{
    private const int HistoSize = 4 * 256;
    private const long SpatialPredictorBias = 15L << Vp8LEntropy.Log2PrecisionBits;
    private const long CrossColorBias = 3L << Vp8LEntropy.Log2PrecisionBits;
    private const int PredLowEffort = 11;
    private const uint MaskAlpha = 0xff000000u;
    private const uint ArgbBlack = 0xff000000u;
    private const int NumPredModes = 14;
    private const int MaxTransformBits = 9;

    private static ReadOnlySpan<sbyte> GreenRedToBlueOffsets => [0, -1, 0, 1, -1, 0, 1, 0, -1, -1, -1, 1, 1, -1, 1, 1];

    private static ReadOnlySpan<sbyte> GreenRedToBlueDeltas => [16, 16, 8, 4, 2, 2, 2];

    internal readonly record struct Multipliers(byte GreenToRed, byte GreenToBlue, byte RedToBlue);

    // VP8LResidualImage. argb (width * height) becomes the residuals; image receives the predictor sub-image. Sizes, as
    // vp8l_enc.c's AllocateTransformBuffer allocates them: argbScratch at least (width + 1) * 2 words (libwebp adds
    // (width * 2 + 3) / 4 words of near-lossless row maxima, unused here), image at least
    // SubSampleSize(width, 2) * SubSampleSize(height, 2) words.
    // max_quantization is 1 << VP8LNearLosslessBits(nearLosslessQuality), and the only caller passes 100 (palette
    // images pass 100, and this codec's near_lossless is WebPConfigInit's 100), so it is 1: only the lossless branches
    // of GetResidual are ported, and MaxDiffsForRow and NearLossless are not.
    public static void ResidualImage(
        int width,
        int height,
        int minBits,
        int maxBits,
        bool lowEffort,
        Span<uint> argb,
        Span<uint> argbScratch,
        Span<uint> image,
        int nearLosslessQuality,
        bool exact,
        bool usedSubtractGreen,
        CancellationToken cancellationToken,
        out int bestBits
    )
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(nearLosslessQuality, 100);
        // Only the near-lossless quantisation reads it.
        _ = usedSubtractGreen;
        if (lowEffort)
        {
            int tilesPerRow = Vp8LEntropy.SubSampleSize(width, maxBits);
            int tilesPerCol = Vp8LEntropy.SubSampleSize(height, maxBits);
            for (int i = 0; i < tilesPerRow * tilesPerCol; ++i)
            {
                image[i] = ArgbBlack | (PredLowEffort << 8);
            }
            bestBits = maxBits;
        }
        else
        {
            Span<int> modeOffsets = stackalloc int[MaxTransformBits + 1];
            int sumNumPixels = 0;
            for (int bits = minBits; bits <= maxBits; ++bits)
            {
                modeOffsets[bits] = sumNumPixels;
                sumNumPixels += Vp8LEntropy.SubSampleSize(width, bits) * Vp8LEntropy.SubSampleSize(height, bits);
            }
            uint[] modesRaw = new uint[sumNumPixels];
            GetBestPredictorsAndSubSampling(
                width,
                height,
                minBits,
                maxBits,
                argbScratch,
                argb,
                exact,
                modesRaw,
                modeOffsets[minBits..],
                cancellationToken,
                out bestBits,
                out int bestMode
            );
            modesRaw
                .AsSpan(bestMode, Vp8LEntropy.SubSampleSize(width, bestBits) * Vp8LEntropy.SubSampleSize(height, bestBits))
                .CopyTo(image);
        }

        CopyImageWithPrediction(width, height, bestBits, image, argbScratch, argb, lowEffort, exact, cancellationToken);
    }

    // VP8LColorSpaceTransform. argb (width * height) is transformed in place; image receives the multipliers
    // sub-image and needs SubSampleSize(width, bits) * SubSampleSize(height, bits) words.
    public static void ColorSpaceTransform(
        int width,
        int height,
        int bits,
        int quality,
        Span<uint> argb,
        Span<uint> image,
        CancellationToken cancellationToken,
        out int bestBits
    )
    {
        int maxTileSize = 1 << bits;
        int tileXSize = Vp8LEntropy.SubSampleSize(width, bits);
        int tileYSize = Vp8LEntropy.SubSampleSize(height, bits);
        Span<uint> accumulatedRedHisto = stackalloc uint[256];
        Span<uint> accumulatedBlueHisto = stackalloc uint[256];
        accumulatedRedHisto.Clear();
        accumulatedBlueHisto.Clear();
        Multipliers prevX = default;
        Multipliers prevY = default;
        for (int tileY = 0; tileY < tileYSize; ++tileY)
        {
            for (int tileX = 0; tileX < tileXSize; ++tileX)
            {
                int tileXOffset = tileX * maxTileSize;
                int tileYOffset = tileY * maxTileSize;
                int allXMax = Math.Min(tileXOffset + maxTileSize, width);
                int allYMax = Math.Min(tileYOffset + maxTileSize, height);
                int offset = tileY * tileXSize + tileX;
                if (tileY != 0)
                {
                    prevY = ColorCodeToMultipliers(image[offset - tileXSize]);
                }
                prevX = GetBestColorTransformForTile(
                    tileX,
                    tileY,
                    bits,
                    prevX,
                    prevY,
                    quality,
                    width,
                    height,
                    accumulatedRedHisto,
                    accumulatedBlueHisto,
                    argb,
                    cancellationToken
                );
                image[offset] = MultipliersToColorCode(prevX);
                CopyTileWithColorTransform(width, height, tileXOffset, tileYOffset, maxTileSize, prevX, argb, cancellationToken);

                for (int y = tileYOffset; y < allYMax; ++y)
                {
                    CheckRow(y, y == tileYOffset, cancellationToken);
                    int ix = y * width + tileXOffset;
                    int ixEnd = ix + allXMax - tileXOffset;
                    for (; ix < ixEnd; ++ix)
                    {
                        uint pix = argb[ix];
                        if (ix >= 2 && pix == argb[ix - 2] && pix == argb[ix - 1])
                        {
                            continue; // Backward references code repeated pixels.
                        }
                        if (
                            ix >= width + 2
                            && argb[ix - 2] == argb[ix - width - 2]
                            && argb[ix - 1] == argb[ix - width - 1]
                            && pix == argb[ix - width]
                        )
                        {
                            continue;
                        }
                        ++accumulatedRedHisto[(int)((pix >> 16) & 0xff)];
                        ++accumulatedBlueHisto[(int)(pix & 0xff)];
                    }
                }
            }
        }
        Vp8LEncoder.OptimizeSampling(image, width, height, bits, MaxTransformBits, out bestBits);
    }

    // VP8LSubtractGreenFromBlueAndRed_C.
    public static void SubtractGreenFromBlueAndRed(Span<uint> argb, CancellationToken cancellationToken = default)
    {
        var cadence = new Vp8LPixelCadence();
        for (int i = 0; i < argb.Length; ++i)
        {
            cadence.Check(i, cancellationToken);
            int pixel = (int)argb[i];
            int green = (pixel >> 8) & 0xff;
            uint newR = (uint)(((pixel >> 16) & 0xff) - green) & 0xff;
            uint newB = (uint)((pixel & 0xff) - green) & 0xff;
            argb[i] = ((uint)pixel & 0xff00ff00u) | (newR << 16) | newB;
        }
    }

    // A sweep over rows reports its first row and every row that is a multiple of 16, in full-image coordinates.
    private static void CheckRow(int y, bool first, CancellationToken cancellationToken)
    {
        if (first || (y & 15) == 0)
        {
            WebPCheckpoints.Check(WebPCheckpoint.EncodeRows, y, cancellationToken);
        }
    }

    private static uint AddPixels(uint a, uint b)
    {
        uint alphaAndGreen = (a & 0xff00ff00u) + (b & 0xff00ff00u);
        uint redAndBlue = (a & 0x00ff00ffu) + (b & 0x00ff00ffu);
        return (alphaAndGreen & 0xff00ff00u) | (redAndBlue & 0x00ff00ffu);
    }

    private static uint SubPixels(uint a, uint b)
    {
        uint alphaAndGreen = 0x00ff00ffu + (a & 0xff00ff00u) - (b & 0xff00ff00u);
        uint redAndBlue = 0xff00ff00u + (a & 0x00ff00ffu) - (b & 0x00ff00ffu);
        return (alphaAndGreen & 0xff00ff00u) | (redAndBlue & 0x00ff00ffu);
    }

    private static uint Average2(uint a0, uint a1) => (((a0 ^ a1) & 0xfefefefeu) >> 1) + (a0 & a1);

    private static uint Clip255(uint a) => a < 256 ? a : ~a >> 24;

    private static uint AddSubtractComponentFull(int a, int b, int c) => Clip255((uint)(a + b - c));

    private static uint ClampedAddSubtractFull(uint c0, uint c1, uint c2)
    {
        uint a = AddSubtractComponentFull((int)(c0 >> 24), (int)(c1 >> 24), (int)(c2 >> 24));
        uint r = AddSubtractComponentFull((int)((c0 >> 16) & 0xff), (int)((c1 >> 16) & 0xff), (int)((c2 >> 16) & 0xff));
        uint g = AddSubtractComponentFull((int)((c0 >> 8) & 0xff), (int)((c1 >> 8) & 0xff), (int)((c2 >> 8) & 0xff));
        uint b = AddSubtractComponentFull((int)(c0 & 0xff), (int)(c1 & 0xff), (int)(c2 & 0xff));
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private static uint AddSubtractComponentHalf(int a, int b) => Clip255((uint)(a + (a - b) / 2));

    private static uint ClampedAddSubtractHalf(uint c0, uint c1, uint c2)
    {
        uint ave = Average2(c0, c1);
        uint a = AddSubtractComponentHalf((int)(ave >> 24), (int)(c2 >> 24));
        uint r = AddSubtractComponentHalf((int)((ave >> 16) & 0xff), (int)((c2 >> 16) & 0xff));
        uint g = AddSubtractComponentHalf((int)((ave >> 8) & 0xff), (int)((c2 >> 8) & 0xff));
        uint b = AddSubtractComponentHalf((int)(ave & 0xff), (int)(c2 & 0xff));
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private static int Sub3(int a, int b, int c) => Math.Abs(b - c) - Math.Abs(a - c);

    private static uint Select(uint a, uint b, uint c)
    {
        int paMinusPb =
            Sub3((int)(a >> 24), (int)(b >> 24), (int)(c >> 24))
            + Sub3((int)((a >> 16) & 0xff), (int)((b >> 16) & 0xff), (int)((c >> 16) & 0xff))
            + Sub3((int)((a >> 8) & 0xff), (int)((b >> 8) & 0xff), (int)((c >> 8) & 0xff))
            + Sub3((int)(a & 0xff), (int)(b & 0xff), (int)(c & 0xff));
        return paMinusPb <= 0 ? a : b;
    }

    // VP8LPredictor<mode>_C over one buffer: s[left] is the left pixel, s[top] the one above. Each mode reads only its
    // own neighbours, so s[top - 1] is never read at a row start. Modes 14 and 15 are libwebp's padding sentinels.
    private static uint Predict(int mode, ReadOnlySpan<uint> s, int left, int top) =>
        mode switch
        {
            1 => s[left],
            2 => s[top],
            3 => s[top + 1],
            4 => s[top - 1],
            5 => Average2(Average2(s[left], s[top + 1]), s[top]),
            6 => Average2(s[left], s[top - 1]),
            7 => Average2(s[left], s[top]),
            8 => Average2(s[top - 1], s[top]),
            9 => Average2(s[top], s[top + 1]),
            10 => Average2(Average2(s[left], s[top - 1]), Average2(s[top], s[top + 1])),
            11 => Select(s[top], s[left], s[top - 1]),
            12 => ClampedAddSubtractFull(s[left], s[top], s[top - 1]),
            13 => ClampedAddSubtractHalf(s[left], s[top], s[top - 1]),
            _ => ArgbBlack,
        };

    // VP8LPredictorsSub[mode] (PredictorSub<mode>_C): the input pixels start at s[inPos], the row above at s[upperPos].
    internal static void PredictorSub(int mode, ReadOnlySpan<uint> s, int inPos, int upperPos, int numPixels, Span<uint> output)
    {
        int done = Vp8Dsp.Vectors ? PredictorSubV128(mode, s, inPos, upperPos, numPixels, output) : 0;
        for (int x = done; x < numPixels; ++x)
        {
            output[x] = SubPixels(s[inPos + x], Predict(mode, s, inPos + x - 1, upperPos + x));
        }
    }

    // PredictionCostBias: exp_val has a scaling factor of 1/100, the decay of 1/10.
    private static long PredictionCostBias(ReadOnlySpan<uint> counts, ulong weight0, ReadOnlySpan<ulong> expValues)
    {
        counts = counts[..256];
        ulong bits = (weight0 * counts[0]) << Vp8LEntropy.Log2PrecisionBits;
        for (int i = 1; i < expValues.Length; ++i)
            bits += (expValues[i] * (counts[i] + counts[256 - i]) + 50) / 100;
        return -(long)((bits + 5) / 10);
    }

    private static readonly ulong[] SpatialExpValues = ExpValues(94);
    private static readonly ulong[] CrossColorExpValues = ExpValues(240);

    // exp_val at each of the significant symbols, from 1.
    private static ulong[] ExpValues(ulong expVal)
    {
        const int SignificantSymbols = 256 >> 4;
        const ulong ExpDecayFactor = 6;
        var values = new ulong[SignificantSymbols];
        expVal <<= Vp8LEntropy.Log2PrecisionBits;
        for (int i = 1; i < SignificantSymbols; ++i)
        {
            values[i] = expVal;
            expVal = (ulong)Vp8LEntropy.DivRound((long)(ExpDecayFactor * expVal), 10);
        }

        return values;
    }

    private static long PredictionCostSpatialHistogram(
        ReadOnlySpan<uint> accumulated,
        ReadOnlySpan<uint> tile,
        int mode,
        int leftMode,
        int aboveMode
    )
    {
        long retval = 0;
        for (int i = 0; i < 4; ++i)
        {
            retval += PredictionCostBias(tile.Slice(i * 256, 256), 1, SpatialExpValues);
            retval += (long)Vp8LEntropy.CombinedShannonEntropy(tile.Slice(i * 256, 256), accumulated.Slice(i * 256, 256));
        }
        if (mode == leftMode)
        {
            retval -= SpatialPredictorBias;
        }
        if (mode == aboveMode)
        {
            retval -= SpatialPredictorBias;
        }
        return retval;
    }

    private static void UpdateHisto(Span<uint> histoArgb, uint argb)
    {
        ++histoArgb[(int)(argb >> 24)];
        ++histoArgb[256 + (int)((argb >> 16) & 0xff)];
        ++histoArgb[2 * 256 + (int)((argb >> 8) & 0xff)];
        ++histoArgb[3 * 256 + (int)(argb & 0xff)];
    }

    // PredictBatch: current and upper are the offsets of the two scratch rows.
    private static void PredictBatch(
        int mode,
        int xStart,
        int y,
        int numPixels,
        ReadOnlySpan<uint> scratch,
        int current,
        int upper,
        Span<uint> output
    )
    {
        int outPos = 0;
        if (xStart == 0)
        {
            PredictorSub(y == 0 ? 0 : 2, scratch, current, upper, 1, output);
            ++xStart;
            ++outPos;
            --numPixels;
        }
        PredictorSub(y == 0 ? 1 : mode, scratch, current + xStart, upper + xStart, numPixels, output[outPos..]);
    }

    // GetResidual with max_quantization 1. Without exact, a pixel of alpha 0 gets RGB residuals of 0 and the scratch
    // row is updated to what the decoder will rebuild, so later predictions match it.
    private static void GetResidual(
        int width,
        Span<uint> scratch,
        int upper,
        int current,
        int mode,
        int xStart,
        int xEnd,
        int y,
        bool exact,
        Span<uint> output
    )
    {
        // Most tiles have no transparent pixel, and are predicted as if exact.
        if (exact || !AnyTransparent(scratch.Slice(current + xStart, xEnd - xStart)))
        {
            PredictBatch(mode, xStart, y, xEnd - xStart, scratch, current, upper, output);
            return;
        }
        for (int x = xStart; x < xEnd; ++x)
        {
            uint predict;
            if (y == 0)
            {
                predict = x == 0 ? ArgbBlack : scratch[current + x - 1];
            }
            else if (x == 0)
            {
                predict = scratch[upper + x];
            }
            else
            {
                predict = Predict(mode, scratch, current + x - 1, upper + x);
            }
            uint residual = SubPixels(scratch[current + x], predict);
            if ((scratch[current + x] & MaskAlpha) == 0)
            {
                residual &= MaskAlpha;
                scratch[current + x] = predict & ~MaskAlpha;
                // The rightmost pixel of a row reads the leftmost pixel of the next row as its top-right context.
                if (x == 0 && y != 0)
                {
                    scratch[upper + width] = scratch[current];
                }
            }
            output[x - xStart] = residual;
        }
    }

    private static bool AnyTransparent(ReadOnlySpan<uint> pixels)
    {
        foreach (uint pixel in pixels)
            if (pixel <= ~MaskAlpha)
                return true;
        return false;
    }

    private static int HistoOffset(int subsamplingIndex, int mode) => (subsamplingIndex * NumPredModes + mode) * HistoSize;

    // GetBestPredictorForTile: modes[modeOffsets[subsamplingIndex]..] is the mode image of that subsampling.
    private static void GetBestPredictorForTile(
        ReadOnlySpan<uint> allArgb,
        int subsamplingIndex,
        int tileX,
        int tileY,
        int tilesPerRow,
        Span<uint> allAccumulatedArgb,
        uint[] modes,
        ReadOnlySpan<int> modeOffsets,
        Span<uint> allPredHistos
    )
    {
        Span<uint> accumulatedArgb = allAccumulatedArgb.Slice(subsamplingIndex * HistoSize, HistoSize);
        int modesBase = modeOffsets[subsamplingIndex];
        Span<uint> predHistos = allPredHistos[(subsamplingIndex * NumPredModes)..];
        int leftMode = tileX > 0 ? (int)((modes[modesBase + tileY * tilesPerRow + tileX - 1] >> 8) & 0xff) : 0xff;
        int aboveMode = tileY > 0 ? (int)((modes[modesBase + (tileY - 1) * tilesPerRow + tileX] >> 8) & 0xff) : 0xff;
        long bestDiff = Vp8LEntropy.Int64Max;
        uint bestMode = 0;
        int bestHisto = HistoOffset(0, (int)bestMode);
        for (int mode = 0; mode < NumPredModes; ++mode)
        {
            int histoArgb = HistoOffset(subsamplingIndex, mode);
            long curDiff = PredictionCostSpatialHistogram(
                accumulatedArgb,
                allArgb.Slice(histoArgb, HistoSize),
                mode,
                leftMode,
                aboveMode
            );
            if (curDiff < bestDiff)
            {
                bestHisto = histoArgb;
                bestDiff = curDiff;
                bestMode = (uint)mode;
            }
        }
        Vp8LEntropy.AddVectorEq(allArgb.Slice(bestHisto, HistoSize), accumulatedArgb, HistoSize);
        modes[modesBase + tileY * tilesPerRow + tileX] = ArgbBlack | (bestMode << 8);
        ++predHistos[(int)bestMode];
    }

    // ComputeResidualsForTile. upper and current are libwebp's swapped row pointers; their order carries from one
    // mode to the next as in the C.
    private static void ComputeResidualsForTile(
        int width,
        int height,
        int tileX,
        int tileY,
        int minBits,
        uint updateUpToIndex,
        Span<uint> allArgb,
        Span<uint> argbScratch,
        ReadOnlySpan<uint> argb,
        bool exact,
        Span<uint> residuals,
        CancellationToken cancellationToken
    )
    {
        int startX = tileX << minBits;
        int startY = tileY << minBits;
        int tileSize = 1 << minBits;
        int maxY = Math.Min(tileSize, height - startY);
        int maxX = Math.Min(tileSize, width - startX);
        int haveLeft = startX > 0 ? 1 : 0;
        int contextStartX = startX - haveLeft;
        // Each row is one pixel wider than the image: the top-right pixel of the last column is the first pixel of
        // the next row.
        int upper = 0;
        int current = width + 1;
        for (int mode = 0; mode < NumPredModes; ++mode)
        {
            Span<uint> histoArgb = allArgb.Slice(HistoOffset(0, mode), HistoSize);
            if (startY > 0)
            {
                argb.Slice((startY - 1) * width + contextStartX, maxX + haveLeft + 1)
                    .CopyTo(argbScratch[(current + contextStartX)..]);
            }
            for (int relativeY = 0; relativeY < maxY; ++relativeY)
            {
                int y = startY + relativeY;
                CheckRow(y, relativeY == 0, cancellationToken);
                (upper, current) = (current, upper);
                argb.Slice(y * width + contextStartX, maxX + haveLeft + (y + 1 < height ? 1 : 0))
                    .CopyTo(argbScratch[(current + contextStartX)..]);
                GetResidual(width, argbScratch, upper, current, mode, startX, startX + maxX, y, exact, residuals);
                for (int relativeX = 0; relativeX < maxX; ++relativeX)
                {
                    UpdateHisto(histoArgb, residuals[relativeX]);
                }
                for (uint subsamplingIndex = 1; subsamplingIndex <= updateUpToIndex; ++subsamplingIndex)
                {
                    Span<uint> superHisto = allArgb.Slice(HistoOffset((int)subsamplingIndex, mode), HistoSize);
                    for (int relativeX = 0; relativeX < maxX; ++relativeX)
                    {
                        UpdateHisto(superHisto, residuals[relativeX]);
                    }
                }
            }
        }
    }

    // CopyImageWithPrediction with max_quantization 1.
    private static void CopyImageWithPrediction(
        int width,
        int height,
        int bits,
        ReadOnlySpan<uint> modes,
        Span<uint> argbScratch,
        Span<uint> argb,
        bool lowEffort,
        bool exact,
        CancellationToken cancellationToken
    )
    {
        int tilesPerRow = Vp8LEntropy.SubSampleSize(width, bits);
        int upper = 0;
        int current = width + 1;
        for (int y = 0; y < height; ++y)
        {
            CheckRow(y, y == 0, cancellationToken);
            (upper, current) = (current, upper);
            argb.Slice(y * width, width + (y + 1 < height ? 1 : 0)).CopyTo(argbScratch[current..]);
            if (lowEffort)
            {
                PredictBatch(PredLowEffort, 0, y, width, argbScratch, current, upper, argb.Slice(y * width, width));
                continue;
            }
            for (int x = 0; x < width; )
            {
                int mode = (int)((modes[(y >> bits) * tilesPerRow + (x >> bits)] >> 8) & 0xff);
                int xEnd = Math.Min(x + (1 << bits), width);
                GetResidual(width, argbScratch, upper, current, mode, x, xEnd, y, exact, argb[(y * width + x)..]);
                x = xEnd;
            }
        }
    }

    // GetBestPredictorsAndSubSampling: the best predictor of every tile at every subsampling from minBits to maxBits,
    // tiles visited in the Z order that completes super-tiles soonest. bestMode is the offset in modes of the chosen
    // subsampling's mode image, already subsampled by OptimizeSampling.
    private static void GetBestPredictorsAndSubSampling(
        int width,
        int height,
        int minBits,
        int maxBits,
        Span<uint> argbScratch,
        ReadOnlySpan<uint> argb,
        bool exact,
        uint[] modes,
        ReadOnlySpan<int> modeOffsets,
        CancellationToken cancellationToken,
        out int bestBits,
        out int bestMode
    )
    {
        uint tilesPerRow = (uint)Vp8LEntropy.SubSampleSize(width, minBits);
        uint tilesPerCol = (uint)Vp8LEntropy.SubSampleSize(height, minBits);
        uint maxSubsamplingIndex = (uint)(maxBits - minBits);
        int numArgb = (int)(maxSubsamplingIndex + 1) * NumPredModes * HistoSize;
        int numAccumulatedArgb = (int)(maxSubsamplingIndex + 1) * HistoSize;
        int numPredictors = (int)(maxSubsamplingIndex + 1) * NumPredModes;
        uint[] rawData = new uint[numArgb + numAccumulatedArgb + numPredictors];
        Span<uint> allArgb = rawData.AsSpan(0, numArgb);
        Span<uint> allAccumulatedArgb = rawData.AsSpan(numArgb, numAccumulatedArgb);
        Span<uint> allPredHistos = rawData.AsSpan(numArgb + numAccumulatedArgb, numPredictors);
        int maxTileSize = 1 << (int)maxSubsamplingIndex;
        // Up to this subsampling, adding each residual to the super-tile histograms costs less than adding the tile's
        // 1024-bin histogram.
        uint updateUpToIndex = (uint)(Math.Max(Math.Min(4, maxBits), minBits) - minBits);
        uint localTileX = 0,
            localTileY = 0;
        uint maxTileX = 0,
            maxTileY = 0;
        uint tileX = 0,
            tileY = 0;
        Span<uint> residuals = stackalloc uint[1 << MaxTransformBits];

        while (tileY < tilesPerCol)
        {
            ComputeResidualsForTile(
                width,
                height,
                (int)tileX,
                (int)tileY,
                minBits,
                updateUpToIndex,
                allArgb,
                argbScratch,
                argb,
                exact,
                residuals,
                cancellationToken
            );

            uint subsamplingIndex = 0;
            while (true)
            {
                uint superTileX = tileX >> (int)subsamplingIndex;
                uint superTileY = tileY >> (int)subsamplingIndex;
                uint superTilesPerRow = (uint)Vp8LEntropy.SubSampleSize(width, minBits + (int)subsamplingIndex);
                GetBestPredictorForTile(
                    allArgb,
                    (int)subsamplingIndex,
                    (int)superTileX,
                    (int)superTileY,
                    (int)superTilesPerRow,
                    allAccumulatedArgb,
                    modes,
                    modeOffsets,
                    allPredHistos
                );
                if (subsamplingIndex == maxSubsamplingIndex)
                {
                    break;
                }

                ++subsamplingIndex;
                if (subsamplingIndex > updateUpToIndex && subsamplingIndex <= maxSubsamplingIndex)
                {
                    Vp8LEntropy.AddVectorEq(
                        allArgb.Slice(HistoOffset((int)subsamplingIndex - 1, 0), HistoSize * NumPredModes),
                        allArgb.Slice(HistoOffset((int)subsamplingIndex, 0), HistoSize * NumPredModes),
                        HistoSize * NumPredModes
                    );
                }
                // The super-tile is complete when the tile ends its row and column of the super-tile, or the image.
                uint superTileSize = 1u << (int)subsamplingIndex;
                if (
                    !(
                        (tileX == tilesPerRow - 1 || (localTileX + 1) % superTileSize == 0)
                        && (tileY == tilesPerCol - 1 || (localTileY + 1) % superTileSize == 0)
                    )
                )
                {
                    --subsamplingIndex;
                    break;
                }
            }
            allArgb[..(HistoSize * NumPredModes * (int)(subsamplingIndex + 1))].Clear();

            if (subsamplingIndex == maxSubsamplingIndex)
            {
                if (tileX == tilesPerRow - 1)
                {
                    maxTileX = 0;
                    ++maxTileY;
                }
                else
                {
                    ++maxTileX;
                }
                localTileX = 0;
                localTileY = 0;
            }
            else
            {
                uint coordX = localTileX >> (int)subsamplingIndex;
                uint coordY = localTileY >> (int)subsamplingIndex;
                if (tileX == tilesPerRow - 1 && coordX % 2 == 0)
                {
                    ++coordY;
                }
                else if (coordX % 2 == 0)
                {
                    ++coordX;
                }
                else
                {
                    ++coordY;
                    --coordX;
                }
                localTileX = coordX << (int)subsamplingIndex;
                localTileY = coordY << (int)subsamplingIndex;
            }
            tileX = maxTileX * (uint)maxTileSize + localTileX;
            tileY = maxTileY * (uint)maxTileSize + localTileY;
        }

        long bestCost = Vp8LEntropy.Int64Max;
        bestBits = minBits;
        bestMode = modeOffsets[0];
        for (int subsamplingIndex = 0; subsamplingIndex <= (int)maxSubsamplingIndex; ++subsamplingIndex)
        {
            ReadOnlySpan<uint> accumulated = allAccumulatedArgb.Slice(subsamplingIndex * HistoSize, HistoSize);
            long cost = (long)Vp8LEntropy.ShannonEntropy(allPredHistos[(subsamplingIndex * NumPredModes)..], NumPredModes);
            for (int plane = 0; plane < 4; ++plane)
            {
                cost += (long)Vp8LEntropy.ShannonEntropy(accumulated.Slice(plane * 256, 256), 256);
            }
            if (cost < bestCost)
            {
                bestCost = cost;
                bestBits = minBits + subsamplingIndex;
                bestMode = modeOffsets[subsamplingIndex];
            }
        }

        Vp8LEncoder.OptimizeSampling(modes.AsSpan(bestMode), width, height, bestBits, MaxTransformBits, out bestBits);
    }

    private static Multipliers ColorCodeToMultipliers(uint colorCode) =>
        new((byte)(colorCode & 0xff), (byte)((colorCode >> 8) & 0xff), (byte)((colorCode >> 16) & 0xff));

    private static uint MultipliersToColorCode(Multipliers m) =>
        0xff000000u | ((uint)m.RedToBlue << 16) | ((uint)m.GreenToBlue << 8) | m.GreenToRed;

    private static int ColorTransformDelta(sbyte colorPred, sbyte color) => (colorPred * color) >> 5;

    // VP8LTransformColor_C.
    private static void TransformColor(Multipliers m, Span<uint> data)
    {
        for (int i = 0; i < data.Length; ++i)
        {
            uint argb = data[i];
            sbyte green = (sbyte)(argb >> 8);
            sbyte red = (sbyte)(argb >> 16);
            int newRed = red & 0xff;
            int newBlue = (int)(argb & 0xff);
            newRed -= ColorTransformDelta((sbyte)m.GreenToRed, green);
            newRed &= 0xff;
            newBlue -= ColorTransformDelta((sbyte)m.GreenToBlue, green);
            newBlue -= ColorTransformDelta((sbyte)m.RedToBlue, red);
            newBlue &= 0xff;
            data[i] = (argb & 0xff00ff00u) | ((uint)newRed << 16) | (uint)newBlue;
        }
    }

    private static byte TransformColorRed(byte greenToRed, uint argb)
    {
        sbyte green = (sbyte)(argb >> 8);
        int newRed = (int)(argb >> 16);
        newRed -= ColorTransformDelta((sbyte)greenToRed, green);
        return (byte)(newRed & 0xff);
    }

    private static byte TransformColorBlue(byte greenToBlue, byte redToBlue, uint argb)
    {
        sbyte green = (sbyte)(argb >> 8);
        sbyte red = (sbyte)(argb >> 16);
        int newBlue = (int)(argb & 0xff);
        newBlue -= ColorTransformDelta((sbyte)greenToBlue, green);
        newBlue -= ColorTransformDelta((sbyte)redToBlue, red);
        return (byte)(newBlue & 0xff);
    }

    // VP8LCollectColorRedTransforms_C over the tile at argb[start], whose first row is image row firstRow.
    private static void CollectColorRedTransforms(
        ReadOnlySpan<uint> argb,
        int start,
        int stride,
        int tileWidth,
        int tileHeight,
        int firstRow,
        int greenToRed,
        Span<uint> histo,
        CancellationToken cancellationToken
    )
    {
        for (int row = 0; row < tileHeight; ++row)
        {
            CheckRow(firstRow + row, row == 0, cancellationToken);
            CountTransformed(argb.Slice(start, tileWidth), new Multipliers((byte)greenToRed, 0, 0), red: true, histo);
            start += stride;
        }
    }

    // VP8LCollectColorBlueTransforms_C, as CollectColorRedTransforms.
    private static void CollectColorBlueTransforms(
        ReadOnlySpan<uint> argb,
        int start,
        int stride,
        int tileWidth,
        int tileHeight,
        int firstRow,
        int greenToBlue,
        int redToBlue,
        Span<uint> histo,
        CancellationToken cancellationToken
    )
    {
        for (int row = 0; row < tileHeight; ++row)
        {
            CheckRow(firstRow + row, row == 0, cancellationToken);
            CountTransformed(
                argb.Slice(start, tileWidth),
                new Multipliers(0, (byte)greenToBlue, (byte)redToBlue),
                red: false,
                histo
            );
            start += stride;
        }
    }

    // Counts the red or the blue of pixels after their colour transform.
    internal static void CountTransformed(ReadOnlySpan<uint> pixels, Multipliers m, bool red, Span<uint> histo)
    {
        int done = Vp8Dsp.Vectors ? CountTransformedV128(pixels, m, red, histo) : 0;
        foreach (uint argb in pixels[done..])
            ++histo[red ? TransformColorRed(m.GreenToRed, argb) : TransformColorBlue(m.GreenToBlue, m.RedToBlue, argb)];
    }

    private static long PredictionCostCrossColor(ReadOnlySpan<uint> accumulated, ReadOnlySpan<uint> counts)
    {
        return (long)Vp8LEntropy.CombinedShannonEntropy(counts, accumulated) + PredictionCostBias(counts, 3, CrossColorExpValues);
    }

    // The tile of GetBestColorTransformForTile: argb[Start] is its top-left pixel, FirstRow its image row.
    private readonly record struct Tile(int Start, int Stride, int Width, int Height, int FirstRow);

    private static long GetPredictionCostCrossColorRed(
        ReadOnlySpan<uint> argb,
        Tile tile,
        Multipliers prevX,
        Multipliers prevY,
        int greenToRed,
        ReadOnlySpan<uint> accumulatedRedHisto,
        CancellationToken cancellationToken
    )
    {
        Span<uint> histo = stackalloc uint[256];
        histo.Clear();
        CollectColorRedTransforms(
            argb,
            tile.Start,
            tile.Stride,
            tile.Width,
            tile.Height,
            tile.FirstRow,
            greenToRed,
            histo,
            cancellationToken
        );
        long curDiff = PredictionCostCrossColor(accumulatedRedHisto, histo);
        // Favour keeping the areas locally similar.
        if ((byte)greenToRed == prevX.GreenToRed)
        {
            curDiff -= CrossColorBias;
        }
        if ((byte)greenToRed == prevY.GreenToRed)
        {
            curDiff -= CrossColorBias;
        }
        if (greenToRed == 0)
        {
            curDiff -= CrossColorBias;
        }
        return curDiff;
    }

    private static byte GetBestGreenToRed(
        ReadOnlySpan<uint> argb,
        Tile tile,
        Multipliers prevX,
        Multipliers prevY,
        int quality,
        ReadOnlySpan<uint> accumulatedRedHisto,
        CancellationToken cancellationToken
    )
    {
        int maxIters = 4 + ((7 * quality) >> 8);
        int greenToRedBest = 0;
        long bestDiff = GetPredictionCostCrossColorRed(
            argb,
            tile,
            prevX,
            prevY,
            greenToRedBest,
            accumulatedRedHisto,
            cancellationToken
        );
        for (int iter = 0; iter < maxIters; ++iter)
        {
            // The multiplier is 3.5 fixed point (32 is one), so a first delta of 32 explores (-2, 2).
            int delta = 32 >> iter;
            for (int offset = -delta; offset <= delta; offset += 2 * delta)
            {
                int greenToRedCur = offset + greenToRedBest;
                long curDiff = GetPredictionCostCrossColorRed(
                    argb,
                    tile,
                    prevX,
                    prevY,
                    greenToRedCur,
                    accumulatedRedHisto,
                    cancellationToken
                );
                if (curDiff < bestDiff)
                {
                    bestDiff = curDiff;
                    greenToRedBest = greenToRedCur;
                }
            }
        }
        return (byte)(greenToRedBest & 0xff);
    }

    private static long GetPredictionCostCrossColorBlue(
        ReadOnlySpan<uint> argb,
        Tile tile,
        Multipliers prevX,
        Multipliers prevY,
        int greenToBlue,
        int redToBlue,
        ReadOnlySpan<uint> accumulatedBlueHisto,
        CancellationToken cancellationToken
    )
    {
        Span<uint> histo = stackalloc uint[256];
        histo.Clear();
        CollectColorBlueTransforms(
            argb,
            tile.Start,
            tile.Stride,
            tile.Width,
            tile.Height,
            tile.FirstRow,
            greenToBlue,
            redToBlue,
            histo,
            cancellationToken
        );
        long curDiff = PredictionCostCrossColor(accumulatedBlueHisto, histo);
        // Favour keeping the areas locally similar.
        if ((byte)greenToBlue == prevX.GreenToBlue)
        {
            curDiff -= CrossColorBias;
        }
        if ((byte)greenToBlue == prevY.GreenToBlue)
        {
            curDiff -= CrossColorBias;
        }
        if ((byte)redToBlue == prevX.RedToBlue)
        {
            curDiff -= CrossColorBias;
        }
        if ((byte)redToBlue == prevY.RedToBlue)
        {
            curDiff -= CrossColorBias;
        }
        if (greenToBlue == 0)
        {
            curDiff -= CrossColorBias;
        }
        if (redToBlue == 0)
        {
            curDiff -= CrossColorBias;
        }
        return curDiff;
    }

    private static (byte GreenToBlue, byte RedToBlue) GetBestGreenRedToBlue(
        ReadOnlySpan<uint> argb,
        Tile tile,
        Multipliers prevX,
        Multipliers prevY,
        int quality,
        ReadOnlySpan<uint> accumulatedBlueHisto,
        CancellationToken cancellationToken
    )
    {
        const int NumAxis = 8;
        int iters =
            quality < 25 ? 1
            : quality > 50 ? GreenRedToBlueDeltas.Length
            : 4;
        int greenToBlueBest = 0;
        int redToBlueBest = 0;
        long bestDiff = GetPredictionCostCrossColorBlue(
            argb,
            tile,
            prevX,
            prevY,
            greenToBlueBest,
            redToBlueBest,
            accumulatedBlueHisto,
            cancellationToken
        );
        for (int iter = 0; iter < iters; ++iter)
        {
            int delta = GreenRedToBlueDeltas[iter];
            for (int axis = 0; axis < NumAxis; ++axis)
            {
                int greenToBlueCur = GreenRedToBlueOffsets[axis * 2] * delta + greenToBlueBest;
                int redToBlueCur = GreenRedToBlueOffsets[axis * 2 + 1] * delta + redToBlueBest;
                long curDiff = GetPredictionCostCrossColorBlue(
                    argb,
                    tile,
                    prevX,
                    prevY,
                    greenToBlueCur,
                    redToBlueCur,
                    accumulatedBlueHisto,
                    cancellationToken
                );
                if (curDiff < bestDiff)
                {
                    bestDiff = curDiff;
                    greenToBlueBest = greenToBlueCur;
                    redToBlueBest = redToBlueCur;
                }
                // Unreachable in libwebp too: below quality 25 there is one iteration.
                if (quality < 25 && iter == 4)
                {
                    break;
                }
            }
            if (delta == 2 && greenToBlueBest == 0 && redToBlueBest == 0)
            {
                break;
            }
        }
        return ((byte)(greenToBlueBest & 0xff), (byte)(redToBlueBest & 0xff));
    }

    private static Multipliers GetBestColorTransformForTile(
        int tileX,
        int tileY,
        int bits,
        Multipliers prevX,
        Multipliers prevY,
        int quality,
        int xSize,
        int ySize,
        ReadOnlySpan<uint> accumulatedRedHisto,
        ReadOnlySpan<uint> accumulatedBlueHisto,
        ReadOnlySpan<uint> argb,
        CancellationToken cancellationToken
    )
    {
        int maxTileSize = 1 << bits;
        int tileYOffset = tileY * maxTileSize;
        int tileXOffset = tileX * maxTileSize;
        int allXMax = Math.Min(tileXOffset + maxTileSize, xSize);
        int allYMax = Math.Min(tileYOffset + maxTileSize, ySize);
        var tile = new Tile(tileYOffset * xSize + tileXOffset, xSize, allXMax - tileXOffset, allYMax - tileYOffset, tileYOffset);
        byte greenToRed = GetBestGreenToRed(argb, tile, prevX, prevY, quality, accumulatedRedHisto, cancellationToken);
        (byte greenToBlue, byte redToBlue) = GetBestGreenRedToBlue(
            argb,
            tile,
            prevX,
            prevY,
            quality,
            accumulatedBlueHisto,
            cancellationToken
        );
        return new Multipliers(greenToRed, greenToBlue, redToBlue);
    }

    private static void CopyTileWithColorTransform(
        int xSize,
        int ySize,
        int tileX,
        int tileY,
        int maxTileSize,
        Multipliers colorTransform,
        Span<uint> argb,
        CancellationToken cancellationToken
    )
    {
        int xScan = Math.Min(maxTileSize, xSize - tileX);
        int yScan = Math.Min(maxTileSize, ySize - tileY);
        for (int row = 0; row < yScan; ++row)
        {
            CheckRow(tileY + row, row == 0, cancellationToken);
            TransformColor(colorTransform, argb.Slice((tileY + row) * xSize + tileX, xScan));
        }
    }
}
