// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/vp8l_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.WebP;

// One crunch configuration of the entropy stage. CacheBits is what EncodeImageInternal receives in *cache_bits: 0
// searches every colour cache size up to MaxColorCacheBits, a palette sets it to the palette's bit count plus one;
// UseCache false searches none (EncodeImageNoHuffman's case). TryBoxLz77 adds libwebp's box LZ77 sub-configuration
// (EncoderAnalyze's palettes of 1 to 16 colours) and TryNoCache its do_no_cache pass (method 6 at quality 100, or
// method 5 at quality 75 and above).
internal readonly record struct Vp8LEntropyConfig(
    int Quality,
    int Method,
    bool LowEffort,
    bool UseCache,
    int CacheBits,
    int HistogramBits,
    bool TryNoCache = false,
    bool TryBoxLz77 = false
);

// What the iteration EncodeImageInternal keeps produced: its backward references, cache bits, histogram count and
// the code lengths GetHuffBitLengthsAndCodes built, five codes per histogram in order.
internal sealed record Vp8LEntropyStage(PixOrCopy[] Refs, int CacheBits, int Groups, byte[] CodeLengths);

internal static class Vp8LEncoder
{
    private const int NumLiteralCodes = 256;
    private const int NumLengthCodes = 24;
    private const int NumDistanceCodes = 40;
    private const int CodeLengthCodes = 19;
    private const int MinHuffmanBits = 2;
    private const int MaxHuffmanBits = MinHuffmanBits + (1 << 3) - 1;
    private const int MaxColorCacheBits = 10;
    private const int MaxRefsBlockPerImage = 16;
    private const int MaxHuffImageSize = 2600;
    private const int MaxPredictorImageSize = 1 << 14;
    private const int MinTransformBits = 2;
    private const int NumTransformBits = 3;
    private const int MaxTransformBits = MinTransformBits + (1 << NumTransformBits) - 1;
    private const int ImageSizeBits = 14;
    private const int VersionBits = 3;
    private const byte Signature = 0x2f;
    private const uint PredictorTransform = 0;
    private const uint CrossColorTransform = 1;
    private const uint SubtractGreenTransform = 2;
    private const uint ColorIndexingTransform = 3;

    // libwebp's order of the code-length code lengths in the stream.
    private static ReadOnlySpan<byte> StorageOrder => [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    // The literal components in the order StoreImageToBitMask writes them: green, red, blue, alpha.
    private static ReadOnlySpan<byte> LiteralOrder => [1, 2, 0, 3];

    [ThreadStatic]
    internal static Action<Vp8LEntropyStage>? EntropyStageHook;

    private sealed class HuffmanTreeCode(int numSymbols)
    {
        public readonly byte[] CodeLengths = new byte[numSymbols];
        public readonly ushort[] Codes = new ushort[numSymbols];

        public int NumSymbols => CodeLengths.Length;
    }

    // Vp8LEncoder.Encode: VP8LEncodeImage's bytes after the RIFF and chunk headers, the 0x2f signature first. With
    // forAlpha, VP8LEncodeStream's bytes alone (alpha_enc.c writes no signature or image header), which takes the
    // image as given: WebPEncode's replacement of transparent pixels belongs to the picture path only.
    internal static byte[] Encode(
        ReadOnlySpan<uint> argb,
        int width,
        int height,
        WebPEncoderOptions options,
        bool forAlpha,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        if (argb.Length != width * height)
            throw new ArgumentException($"{width}x{height} needs {width * height} pixels, not {argb.Length}.", nameof(argb));
        uint[] picture = argb.ToArray();
        if (!forAlpha && !options.Exact)
            ReplaceTransparentPixels(picture, width, height, ct);

        var writer = new Vp8LBitWriter(0);
        if (!forAlpha)
        {
            writer.PutBits((uint)(width - 1), ImageSizeBits);
            writer.PutBits((uint)(height - 1), ImageSizeBits);
            writer.PutBits(HasTransparency(picture) ? 1u : 0u, 1);
            writer.PutBits(0, VersionBits);
        }
        EncodeStream(writer, picture, width, height, options.Quality, options.Effort, options.Exact, ct);
        ReadOnlySpan<byte> stream = writer.Finish();
        if (forAlpha)
            return stream.ToArray();
        var payload = new byte[1 + stream.Length];
        payload[0] = Signature;
        stream.CopyTo(payload.AsSpan(1));
        return payload;
    }

    // WebPReplaceTransparentPixels(pic, 0x000000): every pixel whose alpha is 0 becomes 0.
    private static void ReplaceTransparentPixels(Span<uint> argb, int width, int height, CancellationToken ct)
    {
        for (int y = 0; y < height; ++y)
        {
            if ((y & 15) == 0)
                WebPCheckpoints.Check(WebPCheckpoint.EncodeRows, y, ct);
            Span<uint> row = argb.Slice(y * width, width);
            for (int x = 0; x < width; ++x)
            {
                if ((row[x] >> 24) == 0)
                    row[x] = 0;
            }
        }
    }

    // WebPPictureHasTransparency over ARGB.
    private static bool HasTransparency(ReadOnlySpan<uint> argb)
    {
        foreach (uint pixel in argb)
        {
            if ((pixel >> 24) != 0xff)
                return true;
        }
        return false;
    }

    // EncoderAnalyze's state, VP8LEncoder's fields: the picture, its palette, the bits EncoderAnalyze chose and the
    // transform buffers (argb, the predictor's scratch rows and the transform image).
    private sealed class StreamEncoder(uint[] picture, int width, int height)
    {
        public readonly uint[] Picture = picture;
        public readonly int Width = width;
        public readonly int Height = height;
        public readonly uint[] PaletteSorted = new uint[Vp8LPalette.MaxPaletteSize];
        public readonly uint[] Palette = new uint[Vp8LPalette.MaxPaletteSize];
        public int PaletteSize;
        public int HistoBits;
        public int PredictorTransformBits;
        public int CrossColorTransformBits;
        public bool UsePredict;
        public bool UseCrossColor;
        public uint[] Argb = [];
        public uint[] ArgbScratch = [];
        public uint[] TransformData = [];
        public int CurrentWidth;
    }

    private enum EntropyIx
    {
        Direct,
        Spatial,
        SubGreen,
        SpatialSubGreen,
        Palette,
        PaletteAndSpatial,
        Count,
    }

    // CrunchConfig: an entropy mode, its palette sorting and the sub-configurations EncodeImageInternal tries.
    private readonly record struct CrunchConfig(
        EntropyIx EntropyIdx,
        Vp8LPaletteSorting Sorting,
        bool TryBoxLz77,
        bool DoNoCache
    );

    // The transforms, in order, and the image EncodeImageInternal received in the crunch configuration
    // EncodeStreamHook kept, with the bits that configuration chose (0 for a transform it did not apply).
    internal sealed record Vp8LTransformStage(
        string[] Transforms,
        uint[] Argb,
        int Width,
        int Height,
        int PaletteSize,
        int CacheBits,
        int HistogramBits,
        int PredictorBits,
        int CrossColorBits
    );

    [ThreadStatic]
    internal static Action<Vp8LTransformStage>? TransformStageHook;

    // VP8LEncodeStream with thread_level 0 (one worker runs every crunch configuration): EncodeStreamHook.
    private static void EncodeStream(
        Vp8LBitWriter writer,
        uint[] picture,
        int width,
        int height,
        int quality,
        int method,
        bool exact,
        CancellationToken ct
    )
    {
        var enc = new StreamEncoder(picture, width, height);
        CrunchConfig[] crunchConfigs = EncoderAnalyze(enc, quality, method, out bool redAndBlueAlwaysZero, ct);
        bool lowEffort = method == 0;
        Action<Vp8LTransformStage>? hook = TransformStageHook;
        Vp8LTransformStage? keptStage = null;
        Vp8LBitWriterMark init = writer.Mark();
        Vp8LBitWriter best = crunchConfigs.Length > 1 ? writer.Clone() : new Vp8LBitWriter(0);
        int bestSize = int.MaxValue;
        int refsBlockSize = (width * height - 1) / MaxRefsBlockPerImage + 1;

        for (int idx = 0; idx < crunchConfigs.Length; ++idx)
        {
            CrunchConfig crunch = crunchConfigs[idx];
            EntropyIx entropyIdx = crunch.EntropyIdx;
            bool usePalette = entropyIdx is EntropyIx.Palette or EntropyIx.PaletteAndSpatial;
            bool useSubtractGreen = entropyIdx is EntropyIx.SubGreen or EntropyIx.SpatialSubGreen;
            enc.UsePredict = entropyIdx is EntropyIx.Spatial or EntropyIx.SpatialSubGreen or EntropyIx.PaletteAndSpatial;
            enc.UseCrossColor = !lowEffort && !usePalette && !redAndBlueAlwaysZero && enc.UsePredict;
            int cacheBits = 0;
            int predictorBits = 0;
            int crossColorBits = 0;
            List<string>? transforms = hook is null ? null : [];
            var refs = new Vp8LBackwardRefs[] { new(refsBlockSize), new(refsBlockSize) };

            if (usePalette)
            {
                if (
                    !Vp8LPalette.PaletteSort(
                        crunch.Sorting,
                        enc.Picture,
                        width,
                        height,
                        width,
                        enc.PaletteSorted,
                        enc.PaletteSize,
                        enc.Palette,
                        ct
                    )
                )
                    throw new System.Diagnostics.UnreachableException($"{crunch.Sorting} is not a palette sorting.");
                EncodePalette(writer, lowEffort, enc, refs, ct);
                MapImageFromPalette(enc, ct);
                transforms?.Add("color-indexing");
                // A colour cache is never larger than the number of colours.
                if (enc.PaletteSize < (1 << MaxColorCacheBits))
                    cacheBits = Vp8LEntropy.BitsLog2Floor((uint)enc.PaletteSize) + 1;
            }
            else
            {
                MakeInputImageCopy(enc);
            }

            if (useSubtractGreen)
            {
                writer.PutBits(1, 1);
                writer.PutBits(SubtractGreenTransform, 2);
                Vp8LPredictorEncoder.SubtractGreenFromBlueAndRed(enc.Argb.AsSpan(0, enc.CurrentWidth * height), ct);
                transforms?.Add("subtract-green");
            }

            if (enc.UsePredict)
            {
                ApplyPredictFilter(
                    enc,
                    enc.CurrentWidth,
                    height,
                    quality,
                    method,
                    lowEffort,
                    useSubtractGreen,
                    exact,
                    writer,
                    refs,
                    out predictorBits,
                    ct
                );
                transforms?.Add("predictor");
            }

            if (enc.UseCrossColor)
            {
                ApplyCrossColorFilter(enc, enc.CurrentWidth, height, quality, lowEffort, writer, refs, out crossColorBits, ct);
                transforms?.Add("cross-color");
            }

            writer.PutBits(0, 1);

            ReadOnlySpan<uint> image = enc.Argb.AsSpan(0, enc.CurrentWidth * height);
            Vp8LTransformStage? stage = transforms is null
                ? null
                : new(
                    [.. transforms],
                    image.ToArray(),
                    enc.CurrentWidth,
                    height,
                    enc.PaletteSize,
                    cacheBits,
                    enc.HistoBits,
                    predictorBits,
                    crossColorBits
                );
            EncodeImageInternal(
                writer,
                image,
                enc.CurrentWidth,
                height,
                new Vp8LEntropyConfig(
                    quality,
                    method,
                    lowEffort,
                    UseCache: true,
                    cacheBits,
                    enc.HistoBits,
                    crunch.DoNoCache,
                    crunch.TryBoxLz77
                ),
                ct
            );

            if (writer.NumBytes < bestSize)
            {
                bestSize = writer.NumBytes;
                keptStage = stage;
                Vp8LBitWriter.Swap(writer, best);
            }
            if (crunchConfigs.Length > 1)
                writer.Reset(init);
        }
        Vp8LBitWriter.Swap(best, writer);
        if (keptStage is not null)
            hook?.Invoke(keptStage);
    }

    // EncoderAnalyze: the palette, the histogram and transform bits, and the crunch configurations to try.
    private static CrunchConfig[] EncoderAnalyze(
        StreamEncoder enc,
        int quality,
        int method,
        out bool redAndBlueAlwaysZero,
        CancellationToken ct
    )
    {
        int width = enc.Width;
        int height = enc.Height;
        bool lowEffort = method == 0;
        bool doNoCache = false;
        int nLz77s;
        redAndBlueAlwaysZero = false;

        enc.PaletteSize = Vp8LPalette.GetColorPalette(enc.Picture, width, height, width, enc.PaletteSorted, ct);
        bool usePalette = enc.PaletteSize <= Vp8LPalette.MaxPaletteSize;
        if (!usePalette)
            enc.PaletteSize = 0;

        enc.HistoBits = GetHistoBits(method, usePalette, width, height);
        int transformBits = GetTransformBits(method, enc.HistoBits);
        enc.PredictorTransformBits = transformBits;
        enc.CrossColorTransformBits = transformBits;

        var configs = new List<(EntropyIx, Vp8LPaletteSorting)>();
        if (lowEffort)
        {
            // AnalyzeEntropy is somewhat slow.
            configs.Add(
                usePalette
                    ? (EntropyIx.Palette, Vp8LPaletteSorting.SortedDefault)
                    : (EntropyIx.SpatialSubGreen, Vp8LPaletteSorting.UnusedPalette)
            );
            nLz77s = 1;
        }
        else
        {
            nLz77s = enc.PaletteSize > 0 && enc.PaletteSize <= 16 ? 2 : 1;
            AnalyzeEntropy(
                enc.Picture,
                width,
                height,
                usePalette,
                enc.PaletteSize,
                transformBits,
                out EntropyIx minEntropyIx,
                out redAndBlueAlwaysZero,
                ct
            );
            if (method == 6 && quality == 100)
            {
                doNoCache = true;
                for (var i = EntropyIx.Direct; i < EntropyIx.Count; ++i)
                {
                    bool paletteMode = i is EntropyIx.Palette or EntropyIx.PaletteAndSpatial;
                    if (paletteMode && !usePalette)
                        continue;
                    if (paletteMode)
                    {
                        // libwebp leaves kSortedDefault out here for backward compatibility.
                        for (
                            var sorting = Vp8LPaletteSorting.SortedDefault;
                            sorting < Vp8LPaletteSorting.UnusedPalette;
                            ++sorting
                        )
                        {
                            if (sorting != Vp8LPaletteSorting.SortedDefault)
                                configs.Add((i, sorting));
                        }
                    }
                    else
                    {
                        configs.Add((i, Vp8LPaletteSorting.UnusedPalette));
                    }
                }
            }
            else
            {
                configs.Add((minEntropyIx, usePalette ? Vp8LPaletteSorting.MinimizeDelta : Vp8LPaletteSorting.UnusedPalette));
                if (quality >= 75 && method == 5)
                {
                    doNoCache = true;
                    if (minEntropyIx == EntropyIx.Palette)
                        configs.Add((EntropyIx.PaletteAndSpatial, Vp8LPaletteSorting.MinimizeDelta));
                }
            }
        }
        return [.. configs.Select(c => new CrunchConfig(c.Item1, c.Item2, nLz77s == 2, doNoCache))];
    }

    // AnalyzeEntropy: the entropy mode whose histograms cost least, and whether that mode's red and blue are all zero.
    private static void AnalyzeEntropy(
        ReadOnlySpan<uint> argb,
        int width,
        int height,
        bool usePalette,
        int paletteSize,
        int transformBits,
        out EntropyIx minEntropyIx,
        out bool redAndBlueAlwaysZero,
        CancellationToken ct
    )
    {
        if (usePalette && paletteSize <= 16)
        {
            // Small palettes pack 2, 4 or 8 pixels together and beat any other transform in practice.
            minEntropyIx = EntropyIx.Palette;
            redAndBlueAlwaysZero = true;
            return;
        }

        var histo = new uint[(int)HistoIx.Total * HistoBuckets];
        uint pixPrev = argb[0]; // Skips the first pixel.
        for (int y = 0; y < height; ++y)
        {
            if ((y & 15) == 0)
                WebPCheckpoints.Check(WebPCheckpoint.EncodeRows, y, ct);
            ReadOnlySpan<uint> currRow = argb.Slice(y * width, width);
            ReadOnlySpan<uint> prevRow = y == 0 ? default : argb.Slice((y - 1) * width, width);
            for (int x = 0; x < width; ++x)
            {
                uint pix = currRow[x];
                uint pixDiff = SubPixels(pix, pixPrev);
                pixPrev = pix;
                if (pixDiff == 0 || (y > 0 && pix == prevRow[x]))
                    continue;
                AddSingle(pix, histo, HistoIx.Alpha, HistoIx.Red, HistoIx.Green, HistoIx.Blue);
                AddSingle(pixDiff, histo, HistoIx.AlphaPred, HistoIx.RedPred, HistoIx.GreenPred, HistoIx.BluePred);
                AddSingleSubGreen(pix, histo, HistoIx.RedSubGreen, HistoIx.BlueSubGreen);
                AddSingleSubGreen(pixDiff, histo, HistoIx.RedPredSubGreen, HistoIx.BluePredSubGreen);
                // The palette's entropy is approximated by that of a multiplicative hash.
                ++histo[Bucket(HistoIx.Palette, HashPix(pix))];
            }
        }

        // One zero more in each predicted histogram: the pixDiff == 0 test removes the zeros too well, and at least
        // one of them is likely to exist.
        ++histo[Bucket(HistoIx.RedPredSubGreen, 0)];
        ++histo[Bucket(HistoIx.BluePredSubGreen, 0)];
        ++histo[Bucket(HistoIx.RedPred, 0)];
        ++histo[Bucket(HistoIx.GreenPred, 0)];
        ++histo[Bucket(HistoIx.BluePred, 0)];
        ++histo[Bucket(HistoIx.AlphaPred, 0)];

        Span<ulong> entropyComp = stackalloc ulong[(int)HistoIx.Total];
        for (int j = 0; j < (int)HistoIx.Total; ++j)
            entropyComp[j] = Vp8LEntropy.BitsEntropy(histo.AsSpan(j * HistoBuckets, HistoBuckets), HistoBuckets);
        Span<ulong> entropy = stackalloc ulong[(int)EntropyIx.Count];
        entropy[(int)EntropyIx.Direct] =
            entropyComp[(int)HistoIx.Alpha]
            + entropyComp[(int)HistoIx.Red]
            + entropyComp[(int)HistoIx.Green]
            + entropyComp[(int)HistoIx.Blue];
        entropy[(int)EntropyIx.Spatial] =
            entropyComp[(int)HistoIx.AlphaPred]
            + entropyComp[(int)HistoIx.RedPred]
            + entropyComp[(int)HistoIx.GreenPred]
            + entropyComp[(int)HistoIx.BluePred];
        entropy[(int)EntropyIx.SubGreen] =
            entropyComp[(int)HistoIx.Alpha]
            + entropyComp[(int)HistoIx.RedSubGreen]
            + entropyComp[(int)HistoIx.Green]
            + entropyComp[(int)HistoIx.BlueSubGreen];
        entropy[(int)EntropyIx.SpatialSubGreen] =
            entropyComp[(int)HistoIx.AlphaPred]
            + entropyComp[(int)HistoIx.RedPredSubGreen]
            + entropyComp[(int)HistoIx.GreenPred]
            + entropyComp[(int)HistoIx.BluePredSubGreen];
        entropy[(int)EntropyIx.Palette] = entropyComp[(int)HistoIx.Palette];

        // The transforms' own storage: 14 predictors per spatial tile, 24 for the three channels a colour transform
        // element holds, and about 8 bits per differentially coded palette entry.
        ulong transformTiles =
            (ulong)Vp8LEntropy.SubSampleSize(width, transformBits) * (ulong)Vp8LEntropy.SubSampleSize(height, transformBits);
        entropy[(int)EntropyIx.Spatial] += transformTiles * Vp8LEntropy.FastLog2(14);
        entropy[(int)EntropyIx.SpatialSubGreen] += transformTiles * Vp8LEntropy.FastLog2(24);
        entropy[(int)EntropyIx.Palette] += ((ulong)paletteSize * 8) << Vp8LEntropy.Log2PrecisionBits;

        EntropyIx lastModeToAnalyze = usePalette ? EntropyIx.Palette : EntropyIx.SpatialSubGreen;
        minEntropyIx = EntropyIx.Direct;
        for (var k = EntropyIx.Direct + 1; k <= lastModeToAnalyze; ++k)
        {
            if (entropy[(int)minEntropyIx] > entropy[(int)k])
                minEntropyIx = k;
        }

        // Whether the chosen mode's red and blue histograms are zero past bucket 0, so that the cross-colour search
        // can be skipped.
        (HistoIx Red, HistoIx Blue) pair = minEntropyIx switch
        {
            EntropyIx.Direct => (HistoIx.Red, HistoIx.Blue),
            EntropyIx.Spatial => (HistoIx.RedPred, HistoIx.BluePred),
            EntropyIx.SubGreen => (HistoIx.RedSubGreen, HistoIx.BlueSubGreen),
            EntropyIx.SpatialSubGreen => (HistoIx.RedPredSubGreen, HistoIx.BluePredSubGreen),
            _ => (HistoIx.Red, HistoIx.Blue),
        };
        redAndBlueAlwaysZero = true;
        for (int i = 1; i < HistoBuckets; ++i)
        {
            if ((histo[Bucket(pair.Red, i)] | histo[Bucket(pair.Blue, i)]) != 0)
            {
                redAndBlueAlwaysZero = false;
                break;
            }
        }
    }

    private enum HistoIx
    {
        Alpha,
        AlphaPred,
        Green,
        GreenPred,
        Red,
        RedPred,
        Blue,
        BluePred,
        RedSubGreen,
        RedPredSubGreen,
        BlueSubGreen,
        BluePredSubGreen,
        Palette,
        Total,
    }

    private const int HistoBuckets = 256;

    private static int Bucket(HistoIx histogram, int value) => (int)histogram * HistoBuckets + value;

    private static void AddSingle(uint p, uint[] histo, HistoIx a, HistoIx r, HistoIx g, HistoIx b)
    {
        ++histo[Bucket(a, (int)((p >> 24) & 0xff))];
        ++histo[Bucket(r, (int)((p >> 16) & 0xff))];
        ++histo[Bucket(g, (int)((p >> 8) & 0xff))];
        ++histo[Bucket(b, (int)(p & 0xff))];
    }

    private static void AddSingleSubGreen(uint p, uint[] histo, HistoIx r, HistoIx b)
    {
        int green = (int)p >> 8; // The upper bits are masked away below.
        ++histo[Bucket(r, (((int)p >> 16) - green) & 0xff)];
        ++histo[Bucket(b, ((int)p - green) & 0xff)];
    }

    private static int HashPix(uint pix) => (int)(((((ulong)pix + (pix >> 19)) * 0x39c5fba7ul) & 0xffffffffu) >> 24);

    // VP8LSubPixels: per-channel a - b modulo 256.
    private static uint SubPixels(uint a, uint b)
    {
        uint alphaAndGreen = 0x00ff00ffu + (a & 0xff00ff00u) - (b & 0xff00ff00u);
        uint redAndBlue = 0xff00ff00u + (a & 0x00ff00ffu) - (b & 0x00ff00ffu);
        return (alphaAndGreen & 0xff00ff00u) | (redAndBlue & 0x00ff00ffu);
    }

    // ClampBits: bits within [minBits, maxBits], raised until the sub-sampled image fits imageSizeMax, then lowered
    // while the image would still be one tile.
    private static int ClampBits(int width, int height, int bits, int minBits, int maxBits, int imageSizeMax)
    {
        bits =
            bits < minBits ? minBits
            : bits > maxBits ? maxBits
            : bits;
        int imageSize = Vp8LEntropy.SubSampleSize(width, bits) * Vp8LEntropy.SubSampleSize(height, bits);
        while (bits < maxBits && imageSize > imageSizeMax)
        {
            ++bits;
            imageSize = Vp8LEntropy.SubSampleSize(width, bits) * Vp8LEntropy.SubSampleSize(height, bits);
        }
        while (bits > minBits && imageSize == 1)
        {
            imageSize = Vp8LEntropy.SubSampleSize(width, bits - 1) * Vp8LEntropy.SubSampleSize(height, bits - 1);
            if (imageSize != 1)
                break;
            --bits;
        }
        return bits;
    }

    private static int GetHistoBits(int method, bool usePalette, int width, int height) =>
        ClampBits(width, height, (usePalette ? 9 : 7) - method, MinHuffmanBits, MaxHuffmanBits, MaxHuffImageSize);

    private static int GetTransformBits(int method, int histoBits)
    {
        int maxTransformBits =
            method < 4 ? 6
            : method > 4 ? 4
            : 5;
        return histoBits > maxTransformBits ? maxTransformBits : histoBits;
    }

    private static void ApplyPredictFilter(
        StreamEncoder enc,
        int width,
        int height,
        int quality,
        int method,
        bool lowEffort,
        bool usedSubtractGreen,
        bool exact,
        Vp8LBitWriter writer,
        Vp8LBackwardRefs[] refs,
        out int bestBits,
        CancellationToken ct
    )
    {
        // A palette's indices are never near-lossless (strength 100), and near_lossless stays at WebPConfigInit's 100.
        const int NearLosslessStrength = 100;
        int maxBits = ClampBits(
            width,
            height,
            enc.PredictorTransformBits,
            MinTransformBits,
            MaxTransformBits,
            MaxPredictorImageSize
        );
        int minBits = ClampBits(
            width,
            height,
            maxBits - 2 * (method > 4 ? method - 4 : 0),
            MinTransformBits,
            MaxTransformBits,
            MaxPredictorImageSize
        );
        Vp8LPredictorEncoder.ResidualImage(
            width,
            height,
            minBits,
            maxBits,
            lowEffort,
            enc.Argb,
            enc.ArgbScratch,
            enc.TransformData,
            NearLosslessStrength,
            exact,
            usedSubtractGreen,
            ct,
            out bestBits
        );
        writer.PutBits(1, 1);
        writer.PutBits(PredictorTransform, 2);
        writer.PutBits((uint)(bestBits - MinTransformBits), NumTransformBits);
        EncodeImageNoHuffman(
            writer,
            enc.TransformData,
            new Vp8LHashChain(Vp8LEntropy.SubSampleSize(width, bestBits) * Vp8LEntropy.SubSampleSize(height, bestBits)),
            refs,
            Vp8LEntropy.SubSampleSize(width, bestBits),
            Vp8LEntropy.SubSampleSize(height, bestBits),
            quality,
            lowEffort,
            ct
        );
    }

    private static void ApplyCrossColorFilter(
        StreamEncoder enc,
        int width,
        int height,
        int quality,
        bool lowEffort,
        Vp8LBitWriter writer,
        Vp8LBackwardRefs[] refs,
        out int bestBits,
        CancellationToken ct
    )
    {
        Vp8LPredictorEncoder.ColorSpaceTransform(
            width,
            height,
            enc.CrossColorTransformBits,
            quality,
            enc.Argb,
            enc.TransformData,
            ct,
            out bestBits
        );
        writer.PutBits(1, 1);
        writer.PutBits(CrossColorTransform, 2);
        writer.PutBits((uint)(bestBits - MinTransformBits), NumTransformBits);
        EncodeImageNoHuffman(
            writer,
            enc.TransformData,
            new Vp8LHashChain(Vp8LEntropy.SubSampleSize(width, bestBits) * Vp8LEntropy.SubSampleSize(height, bestBits)),
            refs,
            Vp8LEntropy.SubSampleSize(width, bestBits),
            Vp8LEntropy.SubSampleSize(height, bestBits),
            quality,
            lowEffort,
            ct
        );
    }

    // AllocateTransformBuffer: argb (width x height), the predictor's two scratch rows of pixels with one extra
    // pixel each plus two rows of bytes, and the transform image at the smallest tile size.
    private static void AllocateTransformBuffer(StreamEncoder enc, int width, int height)
    {
        int argbScratchSize = enc.UsePredict ? (width + 1) * 2 + (width * 2 + sizeof(uint) - 1) / sizeof(uint) : 0;
        int transformDataSize =
            enc.UsePredict || enc.UseCrossColor
                ? Vp8LEntropy.SubSampleSize(width, MinTransformBits) * Vp8LEntropy.SubSampleSize(height, MinTransformBits)
                : 0;
        enc.Argb = new uint[width * height];
        enc.ArgbScratch = new uint[argbScratchSize];
        enc.TransformData = new uint[transformDataSize];
        enc.CurrentWidth = width;
    }

    private static void MakeInputImageCopy(StreamEncoder enc)
    {
        AllocateTransformBuffer(enc, enc.Width, enc.Height);
        enc.Picture.CopyTo(enc.Argb, 0);
    }

    // MapImageFromPalette: each pixel replaced by its palette index, 2, 4 or 8 indices bundled per pixel for palettes
    // of at most 16 colours.
    private static void MapImageFromPalette(StreamEncoder enc, CancellationToken ct)
    {
        int paletteSize = enc.PaletteSize;
        int xbits =
            paletteSize <= 4 ? (paletteSize <= 2 ? 3 : 2)
            : paletteSize <= 16 ? 1
            : 0;
        AllocateTransformBuffer(enc, Vp8LEntropy.SubSampleSize(enc.Width, xbits), enc.Height);
        Vp8LPalette.ApplyPalette(
            enc.Picture,
            enc.Width,
            enc.Argb,
            enc.CurrentWidth,
            enc.Palette,
            paletteSize,
            enc.Width,
            enc.Height,
            xbits,
            ct
        );
    }

    // EncodePalette: the colour-indexing transform and its palette, delta-coded. A last entry of 0 is left to the
    // decoder's zero fill, which only an unbundled palette (more than 16 colours besides 0) can use.
    private static void EncodePalette(
        Vp8LBitWriter writer,
        bool lowEffort,
        StreamEncoder enc,
        Vp8LBackwardRefs[] refs,
        CancellationToken ct
    )
    {
        int paletteSize = enc.PaletteSize;
        uint[] palette = enc.Palette;
        int encodedPaletteSize = palette[paletteSize - 1] == 0 && paletteSize > 17 ? paletteSize - 1 : paletteSize;
        writer.PutBits(1, 1);
        writer.PutBits(ColorIndexingTransform, 2);
        writer.PutBits((uint)(encodedPaletteSize - 1), 8);
        var tmpPalette = new uint[Vp8LPalette.MaxPaletteSize];
        for (int i = encodedPaletteSize - 1; i >= 1; --i)
            tmpPalette[i] = SubPixels(palette[i], palette[i - 1]);
        tmpPalette[0] = palette[0];
        EncodeImageNoHuffman(
            writer,
            tmpPalette.AsSpan(0, encodedPaletteSize),
            new Vp8LHashChain(encodedPaletteSize),
            refs,
            encodedPaletteSize,
            1,
            quality: 20,
            lowEffort,
            ct
        );
    }

    // EncodeImageInternal: the entropy-coded image (colour cache, meta Huffman image, Huffman codes and the coded
    // references) of the post-transform argb, the smallest over the configuration's sub-configurations and cache
    // choices, appended to writer.
    internal static void EncodeImageInternal(
        Vp8LBitWriter writer,
        ReadOnlySpan<uint> argb,
        int width,
        int height,
        Vp8LEntropyConfig config,
        CancellationToken ct
    )
    {
        int histogramBitsIn = config.HistogramBits;
        if (histogramBitsIn is < MinHuffmanBits or > MaxHuffmanBits)
            throw new ArgumentOutOfRangeException(nameof(config), histogramBitsIn, "Histogram bits must be 2 to 9.");
        int pixelCount = width * height;
        int histogramImageXySize =
            Vp8LEntropy.SubSampleSize(width, histogramBitsIn) * Vp8LEntropy.SubSampleSize(height, histogramBitsIn);
        var hashChain = new Vp8LHashChain(pixelCount);
        int refsBlockSize = (pixelCount - 1) / MaxRefsBlockPerImage + 1;
        Vp8LBackwardRefs[] refsArray = [new(refsBlockSize), new(refsBlockSize), new(refsBlockSize), new(refsBlockSize)];
        Vp8LBackwardRefs[] histogramRefs = [refsArray[2], refsArray[3]];
        var histogramArgb = new uint[histogramImageXySize];
        var hashChainHistogram = new Vp8LHashChain(histogramImageXySize);
        Action<Vp8LEntropyStage>? hook = EntropyStageHook;
        Vp8LEntropyStage? keptStage = null;

        hashChain.Fill(config.Quality, argb, width, height, config.LowEffort, ct);

        int cacheBitsInit =
            !config.UseCache ? 0
            : config.CacheBits == 0 ? MaxColorCacheBits
            : config.CacheBits;
        Span<int> lz77 = [Vp8LBackwardRefs.Lz77Standard | Vp8LBackwardRefs.Lz77Rle, Vp8LBackwardRefs.Lz77Box];
        int subConfigs = config.TryBoxLz77 ? 2 : 1;
        Vp8LBitWriterMark init = writer.Mark();
        Vp8LBitWriter best = subConfigs > 1 || config.TryNoCache ? writer.Clone() : new Vp8LBitWriter(0);
        int bestSize = int.MaxValue;

        for (int subConfig = 0; subConfig < subConfigs; ++subConfig)
        {
            Vp8LBackwardRefs.GetBackwardReferences(
                width,
                height,
                argb,
                config.Quality,
                config.LowEffort,
                lz77[subConfig],
                cacheBitsInit,
                config.TryNoCache,
                hashChain,
                refsArray,
                out int cacheBitsBest,
                ct
            );

            for (int iCache = 0; iCache < (config.TryNoCache ? 2 : 1); ++iCache)
            {
                int cacheBits = iCache == 0 ? cacheBitsBest : 0;
                int histogramBits = histogramBitsIn;
                if (iCache == 1 && cacheBitsBest == 0)
                    break;

                writer.Reset(init);

                var histogramImage = new Vp8LHistogramSet(histogramImageXySize, cacheBits);
                var tmpHisto = new Vp8LHistogram(cacheBits);
                Vp8LHistogram.GetHistoImageSymbols(
                    width,
                    height,
                    refsArray[iCache],
                    config.Quality,
                    config.LowEffort,
                    histogramBits,
                    cacheBits,
                    histogramImage,
                    tmpHisto,
                    histogramArgb,
                    ct
                );
                HuffmanTreeCode[] huffmanCodes = GetHuffBitLengthsAndCodes(histogramImage);
                Vp8LEntropyStage? stage = hook is null
                    ? null
                    : Stage(refsArray[iCache], cacheBits, histogramImage.Size, huffmanCodes);

                if (cacheBits > 0)
                {
                    writer.PutBits(1, 1);
                    writer.PutBits((uint)cacheBits, 4);
                }
                else
                {
                    writer.PutBits(0, 1);
                }

                // The meta Huffman image: each tile's histogram index in the green and red bytes.
                uint histogramImageSize = 0;
                for (int i = 0; i < histogramImageXySize; ++i)
                {
                    if (histogramArgb[i] >= histogramImageSize)
                        histogramImageSize = histogramArgb[i] + 1;
                    histogramArgb[i] <<= 8;
                }

                bool writeHistogramImage = histogramImageSize > 1;
                writer.PutBits(writeHistogramImage ? 1u : 0u, 1);
                if (writeHistogramImage)
                {
                    OptimizeSampling(histogramArgb, width, height, histogramBitsIn, MaxHuffmanBits, out histogramBits);
                    writer.PutBits((uint)(histogramBits - 2), 3);
                    EncodeImageNoHuffman(
                        writer,
                        histogramArgb,
                        hashChainHistogram,
                        histogramRefs,
                        Vp8LEntropy.SubSampleSize(width, histogramBits),
                        Vp8LEntropy.SubSampleSize(height, histogramBits),
                        config.Quality,
                        config.LowEffort,
                        ct
                    );
                }

                StoreHuffmanCodes(writer, huffmanCodes, (int)(5 * histogramImageSize));
                StoreImageToBitMask(writer, width, histogramBits, refsArray[iCache], histogramArgb, huffmanCodes, ct);

                if (writer.NumBytes < bestSize)
                {
                    bestSize = writer.NumBytes;
                    keptStage = stage;
                    Vp8LBitWriter.Swap(writer, best);
                }
            }
        }
        Vp8LBitWriter.Swap(writer, best);
        if (keptStage is not null)
            hook?.Invoke(keptStage);
    }

    // EncodeImageNoHuffman: EncodeImageInternal for a sub-image, with no colour cache and one histogram.
    private static void EncodeImageNoHuffman(
        Vp8LBitWriter writer,
        ReadOnlySpan<uint> argb,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs[] refsArray,
        int width,
        int height,
        int quality,
        bool lowEffort,
        CancellationToken ct
    )
    {
        hashChain.Fill(quality, argb, width, height, lowEffort, ct);
        Vp8LBackwardRefs.GetBackwardReferences(
            width,
            height,
            argb,
            quality,
            lowEffort: false,
            Vp8LBackwardRefs.Lz77Standard | Vp8LBackwardRefs.Lz77Rle,
            cacheBitsMax: 0,
            doNoCache: false,
            hashChain,
            refsArray,
            out int cacheBits,
            ct
        );
        Vp8LBackwardRefs refs = refsArray[0];
        var histogramImage = new Vp8LHistogramSet(1, cacheBits);
        histogramImage.Clear();
        Vp8LHistogram.StoreRefs(refs, histogramImage[0]);
        HuffmanTreeCode[] huffmanCodes = GetHuffBitLengthsAndCodes(histogramImage);

        // No colour cache, no meta Huffman image.
        writer.PutBits(0, 1);
        StoreHuffmanCodes(writer, huffmanCodes, 5);
        StoreImageToBitMask(writer, width, 0, refs, [0], huffmanCodes, ct);
    }

    private static Vp8LEntropyStage Stage(Vp8LBackwardRefs refs, int cacheBits, int groups, HuffmanTreeCode[] codes)
    {
        var lengths = new List<byte>();
        for (int i = 0; i < 5 * groups; ++i)
            lengths.AddRange(codes[i].CodeLengths);
        return new Vp8LEntropyStage(refs.AsSpan().ToArray(), cacheBits, groups, [.. lengths]);
    }

    // GetHuffBitLengthsAndCodes: literal (green, length prefixes and cache indices), red, blue, alpha and distance
    // codes for each histogram. BuildLibWebP works on a copy of the counts, where VP8LCreateHuffmanTree rewrites them
    // in place; no histogram is read again afterwards.
    private static HuffmanTreeCode[] GetHuffBitLengthsAndCodes(Vp8LHistogramSet histogramImage)
    {
        var codes = new HuffmanTreeCode[5 * histogramImage.Size];
        for (int i = 0; i < histogramImage.Size; ++i)
        {
            Vp8LHistogram histo = histogramImage[i];
            uint[][] counts = [histo.Literal, histo.Red, histo.Blue, histo.Alpha, histo.Distance];
            for (int k = 0; k < 5; ++k)
            {
                int numSymbols =
                    k == 0 ? Vp8LHistogram.NumCodes(histo.PaletteCodeBits)
                    : k == 4 ? NumDistanceCodes
                    : NumLiteralCodes;
                var code = new HuffmanTreeCode(numSymbols);
                HuffmanCodeBuilder.BuildLibWebP(counts[k].AsSpan(0, numSymbols), 15, code.CodeLengths, code.Codes);
                codes[5 * i + k] = code;
            }
        }
        return codes;
    }

    private static void StoreHuffmanCodes(Vp8LBitWriter writer, HuffmanTreeCode[] codes, int count)
    {
        int maxTokens = 0;
        for (int i = 0; i < count; ++i)
            maxTokens = Math.Max(maxTokens, codes[i].NumSymbols);
        var tokens = new byte[maxTokens];
        var extraBits = new byte[maxTokens];
        for (int i = 0; i < count; ++i)
        {
            StoreHuffmanCode(writer, tokens, extraBits, codes[i]);
            ClearHuffmanTreeIfOnlyOneSymbol(codes[i]);
        }
    }

    private static void StoreHuffmanTreeOfHuffmanTreeToBitMask(Vp8LBitWriter writer, ReadOnlySpan<byte> codeLengthBitDepth)
    {
        // Trailing zeros are not stored.
        int codesToStore = CodeLengthCodes;
        for (; codesToStore > 4; --codesToStore)
        {
            if (codeLengthBitDepth[StorageOrder[codesToStore - 1]] != 0)
                break;
        }
        writer.PutBits((uint)(codesToStore - 4), 4);
        for (int i = 0; i < codesToStore; ++i)
            writer.PutBits(codeLengthBitDepth[StorageOrder[i]], 3);
    }

    private static void ClearHuffmanTreeIfOnlyOneSymbol(HuffmanTreeCode huffmanCode)
    {
        int count = 0;
        for (int k = 0; k < huffmanCode.NumSymbols; ++k)
        {
            if (huffmanCode.CodeLengths[k] != 0)
            {
                ++count;
                if (count > 1)
                    return;
            }
        }
        Array.Clear(huffmanCode.CodeLengths);
        Array.Clear(huffmanCode.Codes);
    }

    private static void StoreHuffmanTreeToBitMask(
        Vp8LBitWriter writer,
        ReadOnlySpan<byte> tokens,
        ReadOnlySpan<byte> extraBits,
        int numTokens,
        HuffmanTreeCode huffmanCode
    )
    {
        for (int i = 0; i < numTokens; ++i)
        {
            int ix = tokens[i];
            writer.PutBits(huffmanCode.Codes[ix], huffmanCode.CodeLengths[ix]);
            switch (ix)
            {
                case 16:
                    writer.PutBits(extraBits[i], 2);
                    break;
                case 17:
                    writer.PutBits(extraBits[i], 3);
                    break;
                case 18:
                    writer.PutBits(extraBits[i], 7);
                    break;
            }
        }
    }

    private static void StoreFullHuffmanCode(Vp8LBitWriter writer, Span<byte> tokens, Span<byte> extraBits, HuffmanTreeCode tree)
    {
        var huffmanCode = new HuffmanTreeCode(CodeLengthCodes);

        writer.PutBits(0, 1);
        int numTokens = HuffmanCodeBuilder.CompressLengthsLibWebP(tree.CodeLengths, tokens, extraBits);
        Span<uint> histogram = stackalloc uint[CodeLengthCodes];
        histogram.Clear();
        for (int i = 0; i < numTokens; ++i)
            ++histogram[tokens[i]];
        HuffmanCodeBuilder.BuildLibWebP(histogram, 7, huffmanCode.CodeLengths, huffmanCode.Codes);

        StoreHuffmanTreeOfHuffmanTreeToBitMask(writer, huffmanCode.CodeLengths);
        ClearHuffmanTreeIfOnlyOneSymbol(huffmanCode);

        int trailingZeroBits = 0;
        int trimmedLength = numTokens;
        int index = numTokens;
        while (index-- > 0)
        {
            int ix = tokens[index];
            if (ix is 0 or 17 or 18)
            {
                --trimmedLength; // discount trailing zeros
                trailingZeroBits += huffmanCode.CodeLengths[ix];
                if (ix == 17)
                    trailingZeroBits += 3;
                else if (ix == 18)
                    trailingZeroBits += 7;
            }
            else
            {
                break;
            }
        }
        bool writeTrimmedLength = trimmedLength > 1 && trailingZeroBits > 12;
        int length = writeTrimmedLength ? trimmedLength : numTokens;
        writer.PutBits(writeTrimmedLength ? 1u : 0u, 1);
        if (writeTrimmedLength)
        {
            if (trimmedLength == 2)
            {
                writer.PutBits(0, 3 + 2); // nbitpairs = 1, trimmed_length = 2
            }
            else
            {
                int nbits = Vp8LEntropy.BitsLog2Floor((uint)(trimmedLength - 2));
                int nbitpairs = nbits / 2 + 1;
                writer.PutBits((uint)(nbitpairs - 1), 3);
                writer.PutBits((uint)(trimmedLength - 2), nbitpairs * 2);
            }
        }
        StoreHuffmanTreeToBitMask(writer, tokens, extraBits, length, huffmanCode);
    }

    private static void StoreHuffmanCode(
        Vp8LBitWriter writer,
        Span<byte> tokens,
        Span<byte> extraBits,
        HuffmanTreeCode huffmanCode
    )
    {
        const int MaxBits = 8;
        const int MaxSymbol = 1 << MaxBits;
        int count = 0;
        Span<int> symbols = [0, 0];

        // A simple code holds one or two symbols below 256.
        for (int i = 0; i < huffmanCode.NumSymbols && count < 3; ++i)
        {
            if (huffmanCode.CodeLengths[i] != 0)
            {
                if (count < 2)
                    symbols[count] = i;
                ++count;
            }
        }

        if (count == 0)
        {
            // Small tree marker 1, count - 1 = 0, a 1-bit symbol 0.
            writer.PutBits(0x01, 4);
        }
        else if (count <= 2 && symbols[0] < MaxSymbol && symbols[1] < MaxSymbol)
        {
            writer.PutBits(1, 1);
            writer.PutBits((uint)(count - 1), 1);
            if (symbols[0] <= 1)
            {
                writer.PutBits(0, 1);
                writer.PutBits((uint)symbols[0], 1);
            }
            else
            {
                writer.PutBits(1, 1);
                writer.PutBits((uint)symbols[0], 8);
            }
            if (count == 2)
                writer.PutBits((uint)symbols[1], 8);
        }
        else
        {
            StoreFullHuffmanCode(writer, tokens, extraBits, huffmanCode);
        }
    }

    private static void WriteHuffmanCode(Vp8LBitWriter writer, HuffmanTreeCode code, int codeIndex) =>
        writer.PutBits(code.Codes[codeIndex], code.CodeLengths[codeIndex]);

    private static void WriteHuffmanCodeWithExtraBits(
        Vp8LBitWriter writer,
        HuffmanTreeCode code,
        int codeIndex,
        int bits,
        int nBits
    )
    {
        int depth = code.CodeLengths[codeIndex];
        writer.PutBits(((uint)bits << depth) | code.Codes[codeIndex], depth + nBits);
    }

    // StoreImageToBitMask: histogramSymbols holds each tile's histogram index shifted left by 8 (the meta Huffman
    // image's pixels); the codes of histogram h are huffmanCodes[5 * h .. 5 * h + 4].
    private static void StoreImageToBitMask(
        Vp8LBitWriter writer,
        int width,
        int histoBits,
        Vp8LBackwardRefs refs,
        ReadOnlySpan<uint> histogramSymbols,
        HuffmanTreeCode[] huffmanCodes,
        CancellationToken ct
    )
    {
        int histoXSize = histoBits != 0 ? Vp8LEntropy.SubSampleSize(width, histoBits) : 1;
        int tileMask = histoBits == 0 ? 0 : -(1 << histoBits);
        int x = 0;
        int y = 0;
        int tileX = x & tileMask;
        int tileY = y & tileMask;
        int histogramIx = (int)((histogramSymbols[0] >> 8) & 0xffff);
        int codes = 5 * histogramIx;
        WebPCheckpoints.Check(WebPCheckpoint.EncodeRows, 0, ct);
        foreach (PixOrCopy v in refs.AsSpan())
        {
            if (tileX != (x & tileMask) || tileY != (y & tileMask))
            {
                tileX = x & tileMask;
                tileY = y & tileMask;
                histogramIx = (int)((histogramSymbols[(y >> histoBits) * histoXSize + (x >> histoBits)] >> 8) & 0xffff);
                codes = 5 * histogramIx;
            }
            if (v.Mode == PixOrCopyMode.Literal)
            {
                for (int k = 0; k < 4; ++k)
                    WriteHuffmanCode(writer, huffmanCodes[codes + k], (int)v.Literal(LiteralOrder[k]));
            }
            else if (v.Mode == PixOrCopyMode.CacheIdx)
            {
                WriteHuffmanCode(writer, huffmanCodes[codes], NumLiteralCodes + NumLengthCodes + (int)v.CacheIdx);
            }
            else
            {
                // The distance is written apart from its extra bits: a 15-bit code and up to 18 extra bits would pass
                // the 32 bits PutBits takes.
                Vp8LEntropy.PrefixEncode(v.Len, out int code, out int nBits, out int bits);
                WriteHuffmanCodeWithExtraBits(writer, huffmanCodes[codes], NumLiteralCodes + code, bits, nBits);
                Vp8LEntropy.PrefixEncode((int)v.Distance, out code, out nBits, out bits);
                WriteHuffmanCode(writer, huffmanCodes[codes + 4], code);
                writer.PutBits((uint)bits, nBits);
            }
            x += v.Len;
            while (x >= width)
            {
                x -= width;
                ++y;
                if ((y & 15) == 0)
                    WebPCheckpoints.Check(WebPCheckpoint.EncodeRows, y, ct);
            }
        }
    }

    // VP8LOptimizeSampling (predictor_enc.c): the largest power-of-two squares of equal values the sub-image is made
    // of, from bits up to maxBits; the image is subsampled in place to them.
    internal static void OptimizeSampling(
        Span<uint> image,
        int fullWidth,
        int fullHeight,
        int bits,
        int maxBits,
        out int bestBitsOut
    )
    {
        int width = Vp8LEntropy.SubSampleSize(fullWidth, bits);
        int height = Vp8LEntropy.SubSampleSize(fullHeight, bits);
        int squareSize;
        int bestBits = bits;
        bestBitsOut = bits;
        // Rows first.
        while (bestBits < maxBits)
        {
            int newSquareSize = 1 << (bestBits + 1 - bits);
            bool isGood = true;
            squareSize = 1 << (bestBits - bits);
            for (int y = 0; y + squareSize < height; y += newSquareSize)
            {
                // The first lines of consecutive line groups.
                if (!image.Slice(y * width, width).SequenceEqual(image.Slice((y + squareSize) * width, width)))
                {
                    isGood = false;
                    break;
                }
            }
            if (isGood)
                ++bestBits;
            else
                break;
        }
        if (bestBits == bits)
            return;

        // Then columns.
        while (bestBits > bits)
        {
            bool isGood = true;
            squareSize = 1 << (bestBits - bits);
            for (int y = 0; isGood && y < height; ++y)
            {
                for (int x = 0; isGood && x < width; x += squareSize)
                {
                    for (int i = x + 1; i < Math.Min(x + squareSize, width); ++i)
                    {
                        if (image[y * width + i] != image[y * width + x])
                        {
                            isGood = false;
                            break;
                        }
                    }
                }
            }
            if (isGood)
                break;
            --bestBits;
        }
        if (bestBits == bits)
            return;

        int oldWidth = width;
        squareSize = 1 << (bestBits - bits);
        width = Vp8LEntropy.SubSampleSize(fullWidth, bestBits);
        height = Vp8LEntropy.SubSampleSize(fullHeight, bestBits);
        for (int y = 0; y < height; ++y)
        {
            for (int x = 0; x < width; ++x)
                image[y * width + x] = image[squareSize * (y * oldWidth + x)];
        }
        bestBitsOut = bestBits;
    }
}
