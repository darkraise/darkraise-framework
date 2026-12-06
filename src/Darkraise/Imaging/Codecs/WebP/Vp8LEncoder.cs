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
