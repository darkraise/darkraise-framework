// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dec/vp8l_dec.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.IO;
using Darkraise.IO.Bits;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.WebP;

// What a VP8L bitstream is decoded as: a VP8L chunk's image (the 5-byte header first), or ALPH method 1's header-less
// stream, whose green channel is the alpha plane.
internal enum Vp8LDecodeMode
{
    Image,
    AlphaGreen,
}

// VP8L decoding as libwebp runs it. Reading past the data is end of stream once more than max(64, 8 x length) bits are
// consumed (VP8LIsEndOfStream). A complete stream decodes as non-incremental WebPDecode does: any end of stream fails
// it. A cut stream decodes as WebPIDecode given the whole input once: its header (transforms, colour cache, Huffman
// codes) is read non-incrementally, so an end there fails it; in the pixel data an end stops the decode, and the rows
// reported are those ProcessRows emitted, in batches of 16. ALPH's 8-bit path (colour indexing alone, no colour cache,
// single-symbol red, blue and alpha codes) fails only on an end before the last pixel (DecodeAlphaData).
internal static class Vp8LDecoder
{
    // Test seam: a level-0 decode on this thread reports its transforms (bit 1 << type: 1 predictor, 2 cross-colour,
    // 4 subtract-green, 8 colour indexing), colour-cache bits and declared Huffman groups once its codes are read.
    [ThreadStatic]
    internal static Action<int, int, int>? StructureHook;

    private const int NumLiteralCodes = 256;
    private const int NumLengthCodes = 24;
    private const int NumDistanceCodes = 40;
    private const int MaxCacheBits = 11;
    private const int MaxAllowedCodeLength = 15;
    private const int CodeLengthCodeLimit = 7;
    private const int NumCodeLengthCodes = 19;
    private const int CodeLengthLiterals = 16;
    private const int CodeLengthRepeatCode = 16;
    private const int DefaultCodeLength = 8;
    private const int MinHuffmanBits = 2;
    private const int NumHuffmanBits = 3;
    private const int MinTransformBits = 2;
    private const int NumTransformBits = 3;

    // NUM_ARGB_CACHE_ROWS: ProcessRows inverts the transforms and emits rows in batches of at most this many.
    private const int RowsPerBatch = 16;
    private const int RowsPerCheck = 16;
    private const int MaxMappedGroups = 1000;
    private const int GroupsPerCheck = 256;
    private const uint HashMultiplier = 0x1e35a7bd;

    // HuffmanDecodeTable's primary table holds at most 2^10 entries; each secondary table of width w (at most 5 bits
    // past a 10-bit primary) belongs to a complete subtree with at least w + 1 leaves, so the secondaries of an
    // n-symbol code hold at most 16n/3 entries.
    private const int PrimaryEntries = 1 << 10;

    private const int MostBitsPerSymbol = 15;

    // A pixel fills the bit window twice at most.
    private const int MostBytesPerPixel = 16;

    private static readonly int[] AlphabetSizes =
    [
        NumLiteralCodes + NumLengthCodes,
        NumLiteralCodes,
        NumLiteralCodes,
        NumLiteralCodes,
        NumDistanceCodes,
    ];
    private static readonly byte[] CodeLengthCodeOrder = [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
    private static readonly byte[] CodeLengthExtraBits = [2, 3, 7];
    private static readonly byte[] CodeLengthRepeatOffsets = [3, 3, 11];

    // csharpier-ignore
    private static readonly byte[] CodeToPlane =
    [
        0x18, 0x07, 0x17, 0x19, 0x28, 0x06, 0x27, 0x29, 0x16, 0x1a,
        0x26, 0x2a, 0x38, 0x05, 0x37, 0x39, 0x15, 0x1b, 0x36, 0x3a,
        0x25, 0x2b, 0x48, 0x04, 0x47, 0x49, 0x14, 0x1c, 0x35, 0x3b,
        0x46, 0x4a, 0x24, 0x2c, 0x58, 0x45, 0x4b, 0x34, 0x3c, 0x03,
        0x57, 0x59, 0x13, 0x1d, 0x56, 0x5a, 0x23, 0x2d, 0x44, 0x4c,
        0x55, 0x5b, 0x33, 0x3d, 0x68, 0x02, 0x67, 0x69, 0x12, 0x1e,
        0x66, 0x6a, 0x22, 0x2e, 0x54, 0x5c, 0x43, 0x4d, 0x65, 0x6b,
        0x32, 0x3e, 0x78, 0x01, 0x77, 0x79, 0x53, 0x5d, 0x11, 0x1f,
        0x64, 0x6c, 0x42, 0x4e, 0x76, 0x7a, 0x21, 0x2f, 0x75, 0x7b,
        0x31, 0x3f, 0x63, 0x6d, 0x52, 0x5e, 0x00, 0x74, 0x7c, 0x41,
        0x4f, 0x10, 0x20, 0x62, 0x6e, 0x30, 0x73, 0x7d, 0x51, 0x5f,
        0x40, 0x72, 0x7e, 0x61, 0x6f, 0x50, 0x71, 0x7f, 0x60, 0x70,
    ];

    // Decodes a VP8L bitstream of width x height pixels into argb (0xAARRGGBB); rows from rowsDecoded on are zero.
    // charged is the running total of the decode's buffers against limits.MaxDecompressedBytes; this adds the
    // transform data, entropy image, colour cache, Huffman tables, pixel buffer and row cache, each before it is built.
    // cutOff applies to Image only: ALPH's stream is never decoded incrementally by libwebp (WebPAlphaDecoder decides
    // what a cut ALPH chunk yields).
    internal static void Decode(
        ReadOnlySpan<byte> data,
        int width,
        int height,
        Span<uint> argb,
        Vp8LDecodeMode mode,
        bool cutOff,
        DecodeLimits limits,
        ref long charged,
        CancellationToken ct,
        out int rowsDecoded
    )
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if (argb.Length < (long)width * height)
            throw new ArgumentException(
                $"The output holds {argb.Length} pixels; the image has {(long)width * height}.",
                nameof(argb)
            );

        WebPCodec.BitstreamDecodersCreated++;
        var decoding = new Decoding(data, limits, ref charged, ct);
        if (mode == Vp8LDecodeMode.Image)
            decoding.ReadImageHeader(width, height);
        Span<uint> output = argb[..(width * height)];
        rowsDecoded = decoding.DecodeLevel0(width, height, output, mode, cutOff && mode == Vp8LDecodeMode.Image);
        output[(rowsDecoded * width)..].Clear();
    }

    // AlphaGreen as libwebp decodes a cut frame's ALPH: lazily, only the rows the VP8 row loop asks for
    // (VP8LDecodeAlphaImageStream up to last_row), so a failure in the pixel data spoils the rows from the one it lies
    // in and no earlier one. Returns the rows before that row (every row when the stream decodes), emitted into argb,
    // the rest zero; a failure before the pixel data (transforms, colour cache, codes) returns 0.
    internal static int DecodeAlphaRows(
        ReadOnlySpan<byte> data,
        int width,
        int height,
        Span<uint> argb,
        DecodeLimits limits,
        ref long charged,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if (argb.Length < (long)width * height)
            throw new ArgumentException(
                $"The output holds {argb.Length} pixels; the image has {(long)width * height}.",
                nameof(argb)
            );

        WebPCodec.BitstreamDecodersCreated++;
        Span<uint> output = argb[..(width * height)];
        var decoding = new Decoding(data, limits, ref charged, ct);
        int rows;
        try
        {
            decoding.DecodeLevel0(width, height, output, Vp8LDecodeMode.AlphaGreen, false);
            rows = height;
        }
        catch (MalformedFileException)
        {
            rows = decoding.RowsBeforeFailure;
            decoding.EmitRows(rows);
        }
        output[(rows * width)..].Clear();
        return rows;
    }

    private static int SubSampleSize(int size, int bits) => Vp8LTransforms.SubSampleSize(size, bits);

    // What an end of stream inside the pixel data does: fail the decode, stop it (a cut stream), or fail it only before
    // the last pixel (ALPH's 8-bit path).
    private enum EndRule
    {
        Fail,
        Stop,
        AfterLastPixel,
    }

    // The five codes of one Huffman group: green with the length prefixes and the colour cache keys, red, blue, alpha
    // and the distance prefixes.
    private sealed class HuffmanGroup(HuffmanDecodeTable[] tables)
    {
        public readonly HuffmanDecodeTable Green = tables[0];
        public readonly HuffmanDecodeTable Red = tables[1];
        public readonly HuffmanDecodeTable Blue = tables[2];
        public readonly HuffmanDecodeTable Alpha = tables[3];
        public readonly HuffmanDecodeTable Distance = tables[4];

        // Whether red, blue and alpha have one symbol each, which OtherChannels then holds (and is 0 otherwise).
        public readonly bool TrivialLiterals = tables[1].Single >= 0 && tables[2].Single >= 0 && tables[3].Single >= 0;
        public readonly uint OtherChannels =
            tables[1].Single >= 0 && tables[2].Single >= 0 && tables[3].Single >= 0
                ? ((uint)tables[3].Single << 24) | ((uint)tables[1].Single << 16) | (uint)tables[2].Single
                : 0;
    }

    // The groups an image stream decodes with, and the entropy image that picks one per tile (none: group 0 throughout).
    // TrivialLiterals is Is8bOptimizable's test over the groups libwebp keeps: every red, blue and alpha code has one
    // symbol.
    private readonly struct HuffmanCodes(HuffmanGroup?[] groups, uint[]? image, int bits, int imageWidth, bool trivialLiterals)
    {
        public readonly HuffmanGroup?[] Groups = groups;
        public readonly uint[]? Image = image;
        public readonly int Bits = bits;
        public readonly int ImageWidth = imageWidth;
        public readonly bool TrivialLiterals = trivialLiterals;

        public HuffmanGroup GroupAt(int x, int y) => Groups[Image is null ? 0 : Image[ImageWidth * (y >> Bits) + (x >> Bits)]]!;
    }

    private ref struct Decoding
    {
        private readonly DecodeLimits _limits;
        private readonly CancellationToken _ct;
        private readonly long _endSlack;
        private readonly ref long _charged;
        private readonly ReadOnlySpan<byte> _data;
        private LsbBitReader _reader;

        // Level 0's row processing (ProcessRows): the transforms in reading order, the decoded pixels they apply to
        // (none without transforms: the pixels are decoded straight into the output), the row cache (a scratch top row
        // of the final width, then RowsPerBatch rows), and the first row not yet emitted.
        private Span<uint> _output;
        private Vp8LTransform[]? _transforms;
        private uint[]? _pixels;
        private uint[]? _rowCache;
        private int _pixelWidth;
        private int _finalWidth;
        private int _lastRow;

        // The level-0 pixel rows completed, once the pixel data has started (DecodeAlphaRows' failure row).
        private bool _pixelsStarted;
        private int _rowsCompleted;

        // The level-0 Huffman groups declared (the largest entropy-image index plus one), for StructureHook.
        private int _declaredGroups;

        public Decoding(ReadOnlySpan<byte> data, DecodeLimits limits, ref long charged, CancellationToken ct)
        {
            _data = data;
            _reader = new LsbBitReader(data);
            _limits = limits;
            _ct = ct;
            _charged = ref charged;
            // libwebp's reader holds 64 bits: a stream shorter than 8 bytes reads zeros up to bit 64 without ending.
            _endSlack = Math.Max(0, 64 - 8L * data.Length);
        }

        public readonly int RowsBeforeFailure => _pixelsStarted ? _rowsCompleted : 0;

        // Emits the completed rows ProcessRows has not emitted yet, up to row.
        public void EmitRows(int row) => ProcessRows(row);

        private readonly bool EndOfStream => _reader.OverrunBits > _endSlack;

        private uint ReadBits(int count) => _reader.Read(count);

        private bool ReadBit() => _reader.Read(1) != 0;

        private readonly void CheckEndOfStream(string where)
        {
            if (EndOfStream)
                throw new MalformedFileException($"The VP8L bitstream ends inside {where}.");
        }

        private readonly void Charge(long bytes, string what)
        {
            if (bytes > Array.MaxLength)
                throw new LimitExceededException($"The VP8L {what} needs {bytes} bytes, past the largest buffer.");
            if (_charged + bytes > _limits.MaxDecompressedBytes)
                throw new LimitExceededException(
                    $"The VP8L {what} needs {bytes} bytes beyond the {_charged} already charged; the limit is {_limits.MaxDecompressedBytes}."
                );
            _charged += bytes;
        }

        // ReadImageInfo: the header is parsed as the walker parses it, then its 40 bits are consumed.
        public void ReadImageHeader(int width, int height)
        {
            (int headerWidth, int headerHeight, _) = WebPChunkWalker.ReadVp8LHeader(_data, 0);
            if (headerWidth != width || headerHeight != height)
                throw new MalformedFileException(
                    $"The VP8L header gives {headerWidth}x{headerHeight}; the frame is {width}x{height}."
                );
            _reader.Skip(8 * WebPChunkWalker.Vp8LHeaderSize);
        }

        // DecodeImageStream at level 0, then VP8LDecodeImage: the transforms, the colour cache, the Huffman codes with
        // their entropy image, then the pixels, emitted through ProcessRows. Returns the rows emitted.
        public int DecodeLevel0(int width, int height, Span<uint> output, Vp8LDecodeMode mode, bool cutOff)
        {
            int pixelWidth = width;
            var transforms = new List<Vp8LTransform>(4);
            int seen = 0;
            while (ReadBit())
                transforms.Add(ReadTransform(ref pixelWidth, height, ref seen));
            int cacheBits = ReadColorCacheBits();
            HuffmanCodes codes = ReadHuffmanCodes(pixelWidth, height, cacheBits, allowRecursion: true);
            StructureHook?.Invoke(seen, cacheBits, _declaredGroups);
            uint[]? cache = AllocateColorCache(cacheBits);

            _output = output;
            _finalWidth = width;
            _pixelWidth = pixelWidth;
            Span<uint> pixels = output;
            if (transforms.Count > 0)
            {
                _transforms = [.. transforms];
                long count = (long)pixelWidth * height;
                Charge(count * sizeof(uint), "pixel buffer");
                _pixels = CodecBuffers.RentPixels(checked((int)count));
                long cacheCount = (long)width * (1 + RowsPerBatch);
                Charge(cacheCount * sizeof(uint), "row cache");
                _rowCache = AllocationHook.Allocate<uint>(cacheCount);
                pixels = _pixels.AsSpan(0, (int)count);
            }

            bool eightBit =
                mode == Vp8LDecodeMode.AlphaGreen
                && transforms.Count == 1
                && transforms[0].Type == Vp8LTransformType.ColorIndexing
                && cacheBits == 0
                && codes.TrivialLiterals;
            EndRule rule =
                eightBit ? EndRule.AfterLastPixel
                : cutOff ? EndRule.Stop
                : EndRule.Fail;
            DecodeImageData(pixels, pixelWidth, height, codes, cache, cacheBits, level0: true, rule);
            if (_pixels is not null)
                CodecBuffers.ReturnPixels(_pixels);
            return _lastRow;
        }

        // ReadTransform: each type at most once; predictor and cross-colour carry a sub-image of tiles, colour indexing
        // a delta-coded colour map and the width its bundling packs the image to.
        private Vp8LTransform ReadTransform(ref int xSize, int ySize, ref int seen)
        {
            var type = (Vp8LTransformType)ReadBits(2);
            if ((seen & (1 << (int)type)) != 0)
                throw new MalformedFileException($"The VP8L image repeats its {type} transform.");
            seen |= 1 << (int)type;

            switch (type)
            {
                case Vp8LTransformType.Predictor:
                case Vp8LTransformType.CrossColor:
                {
                    int bits = MinTransformBits + (int)ReadBits(NumTransformBits);
                    uint[] data = DecodeSubImage(
                        SubSampleSize(xSize, bits),
                        SubSampleSize(ySize, bits),
                        type == Vp8LTransformType.Predictor ? "predictor image" : "cross-colour image"
                    );
                    return new Vp8LTransform(type, xSize, ySize, bits, data);
                }
                case Vp8LTransformType.ColorIndexing:
                {
                    int colors = (int)ReadBits(8) + 1;
                    int bits =
                        colors > 16 ? 0
                        : colors > 4 ? 1
                        : colors > 2 ? 2
                        : 3;
                    int transformWidth = xSize;
                    xSize = SubSampleSize(xSize, bits);
                    uint[] palette = DecodeSubImage(colors, 1, "colour map");
                    return new Vp8LTransform(type, transformWidth, ySize, bits, ExpandColorMap(palette, bits));
                }
                default:
                    return new Vp8LTransform(type, xSize, ySize, 0, null);
            }
        }

        // ExpandColorMap: the map spans every value a bundled index can take, the colours past the palette black (0),
        // and each colour is the previous one plus its delta, channel by channel.
        private readonly uint[] ExpandColorMap(uint[] palette, int bits)
        {
            int finalColors = 1 << (8 >> bits);
            Charge((long)finalColors * sizeof(uint), "colour map");
            uint[] map = AllocationHook.Allocate<uint>(finalColors);
            map[0] = palette[0];
            for (int i = 1; i < palette.Length; i++)
            {
                uint alphaAndGreen = (palette[i] & 0xff00ff00u) + (map[i - 1] & 0xff00ff00u);
                uint redAndBlue = (palette[i] & 0x00ff00ffu) + (map[i - 1] & 0x00ff00ffu);
                map[i] = (alphaAndGreen & 0xff00ff00u) | (redAndBlue & 0x00ff00ffu);
            }
            return map;
        }

        // DecodeImageStream below level 0: an entropy image, transform tiles or a colour map, with no transform and no
        // entropy image of its own.
        private uint[] DecodeSubImage(int width, int height, string what)
        {
            int cacheBits = ReadColorCacheBits();
            HuffmanCodes codes = ReadHuffmanCodes(width, height, cacheBits, allowRecursion: false);
            uint[]? cache = AllocateColorCache(cacheBits);
            long pixels = (long)width * height;
            Charge(pixels * sizeof(uint), what);
            uint[] data = AllocationHook.Allocate<uint>(pixels);
            DecodeImageData(data, width, height, codes, cache, cacheBits, level0: false, EndRule.Fail);
            return data;
        }

        // ProcessRows: inverts the transforms over the rows decoded since the last call and copies them to the output.
        private void ProcessRows(int row)
        {
            int rows = row - _lastRow;
            if (rows > 0 && _transforms is not null)
            {
                int end = _lastRow + rows;
                uint[] input = _pixels!;
                int inOffset = _pixelWidth * _lastRow;
                for (int n = _transforms.Length - 1; n >= 0; n--)
                {
                    Vp8LTransforms.Inverse(_transforms[n], _lastRow, end, input, inOffset, _rowCache!, _finalWidth);
                    input = _rowCache!;
                    inOffset = _finalWidth;
                    WebPCheckpoints.Check(WebPCheckpoint.Vp8LTransform, end, _ct);
                }
                _rowCache.AsSpan(_finalWidth, _finalWidth * rows).CopyTo(_output[(_finalWidth * _lastRow)..]);
            }
            _lastRow = row;
        }

        private int ReadColorCacheBits()
        {
            if (!ReadBit())
                return 0;
            int bits = (int)ReadBits(4);
            if (bits < 1 || bits > MaxCacheBits)
                throw new MalformedFileException($"The VP8L colour cache has {bits} bits; 1 to {MaxCacheBits} are allowed.");
            return bits;
        }

        private readonly uint[]? AllocateColorCache(int bits)
        {
            if (bits == 0)
                return null;
            Charge(sizeof(uint) << bits, "colour cache");
            return AllocationHook.Allocate<uint>(1 << bits);
        }

        // ReadHuffmanCodes and ReadHuffmanCodesHelper. Every declared group (the largest index in the entropy image
        // plus one) is read in index order and its codes checked; only the groups the image uses are kept, which is
        // what libwebp's index mapping does for memory. The tables of every declared group are charged first.
        private HuffmanCodes ReadHuffmanCodes(int width, int height, int cacheBits, bool allowRecursion)
        {
            uint[]? image = null;
            int bits = 0;
            int imageWidth = 0;
            int declared = 1;
            if (allowRecursion && ReadBit())
            {
                bits = MinHuffmanBits + (int)ReadBits(NumHuffmanBits);
                imageWidth = SubSampleSize(width, bits);
                image = DecodeSubImage(imageWidth, SubSampleSize(height, bits), "entropy image");
                for (int i = 0; i < image.Length; i++)
                {
                    // The group index is stored in the red and green bytes.
                    uint group = (image[i] >> 8) & 0xffff;
                    image[i] = group;
                    declared = Math.Max(declared, (int)group + 1);
                }
            }
            CheckEndOfStream("the entropy image");
            if (allowRecursion)
                _declaredGroups = declared;

            int cacheSize = cacheBits > 0 ? 1 << cacheBits : 0;
            int maxAlphabet = AlphabetSizes[0] + cacheSize;
            long tableEntries = 0;
            for (int j = 0; j < AlphabetSizes.Length; j++)
            {
                int alphabet = AlphabetSizes[j] + (j == 0 ? cacheSize : 0);
                tableEntries += PrimaryEntries + (16L * alphabet + 2) / 3;
            }
            // Per group: its tables and its slot; then the code-length buffer and one used flag per group.
            Charge(declared * (tableEntries * sizeof(uint) + IntPtr.Size) + maxAlphabet + declared, "Huffman tables");

            bool[] used = AllocationHook.Allocate<bool>(declared);
            if (image is null)
                used[0] = true;
            else
                foreach (uint group in image)
                    used[group] = true;

            // libwebp keeps only the used groups when it maps indices, and every declared group otherwise.
            bool mapped = image is not null && (declared > MaxMappedGroups || declared > (long)width * height);
            bool trivialLiterals = true;
            byte[] codeLengths = AllocationHook.Allocate<byte>(maxAlphabet);
            var groups = new HuffmanGroup?[declared];
            var tables = new HuffmanDecodeTable[AlphabetSizes.Length];
            Span<bool> single = stackalloc bool[AlphabetSizes.Length];
            for (int g = 0; g < declared; g++)
            {
                for (int j = 0; j < tables.Length; j++)
                    tables[j] = ReadHuffmanCode(AlphabetSizes[j] + (j == 0 ? cacheSize : 0), codeLengths, out single[j]);
                if (used[g])
                    groups[g] = new HuffmanGroup(tables);
                if (used[g] || !mapped)
                    trivialLiterals &= single[1] && single[2] && single[3];
                if ((g + 1) % GroupsPerCheck == 0)
                    WebPCheckpoints.Check(WebPCheckpoint.Vp8LGroups, g + 1, _ct);
            }
            return new HuffmanCodes(groups, image, bits, imageWidth, trivialLiterals);
        }

        // ReadHuffmanCode: a simple code of one or two literal symbols (a symbol past the alphabet is dropped, as
        // BuildHuffmanTable reads only alphabet-size lengths), or code lengths coded with the code-length code. single
        // is BuildHuffmanTable's special case: one symbol, read with no bits.
        private HuffmanDecodeTable ReadHuffmanCode(int alphabetSize, byte[] codeLengths, out bool single)
        {
            Span<byte> lengths = codeLengths.AsSpan(0, alphabetSize);
            lengths.Clear();
            if (ReadBit())
            {
                int symbols = (int)ReadBits(1) + 1;
                int first = (int)ReadBits(ReadBit() ? 8 : 1);
                if (first < alphabetSize)
                    lengths[first] = 1;
                if (symbols == 2)
                {
                    int second = (int)ReadBits(8);
                    if (second < alphabetSize)
                        lengths[second] = 1;
                }
            }
            else
            {
                Span<byte> codeLengthCodeLengths = stackalloc byte[NumCodeLengthCodes];
                codeLengthCodeLengths.Clear();
                int count = (int)ReadBits(4) + 4;
                for (int i = 0; i < count; i++)
                    codeLengthCodeLengths[CodeLengthCodeOrder[i]] = (byte)ReadBits(3);
                ReadHuffmanCodeLengths(codeLengthCodeLengths, lengths);
            }
            CheckEndOfStream("a Huffman code");
            single = lengths.Count((byte)0) == lengths.Length - 1;
            return HuffmanDecodeTable.FromLengths(lengths, BitOrder.Lsb, MaxAllowedCodeLength, allowIncomplete: false);
        }

        // ReadHuffmanCodeLengths: max_symbol counts the tokens read, a repeat included, not the symbols they fill.
        private void ReadHuffmanCodeLengths(scoped ReadOnlySpan<byte> codeLengthCodeLengths, Span<byte> lengths)
        {
            HuffmanDecodeTable table = HuffmanDecodeTable.FromLengths(
                codeLengthCodeLengths,
                BitOrder.Lsb,
                CodeLengthCodeLimit,
                allowIncomplete: false
            );
            int symbols = lengths.Length;
            int maxSymbol = symbols;
            if (ReadBit())
            {
                int lengthBits = 2 + 2 * (int)ReadBits(3);
                maxSymbol = 2 + (int)ReadBits(lengthBits);
                if (maxSymbol > symbols)
                    throw new MalformedFileException($"The VP8L code lengths name {maxSymbol} symbols of {symbols}.");
            }

            int previous = DefaultCodeLength;
            int symbol = 0;
            while (symbol < symbols)
            {
                if (maxSymbol-- == 0)
                    break;
                int codeLength = table.Decode(ref _reader);
                if (codeLength < CodeLengthLiterals)
                {
                    lengths[symbol++] = (byte)codeLength;
                    if (codeLength != 0)
                        previous = codeLength;
                }
                else
                {
                    int slot = codeLength - CodeLengthLiterals;
                    int repeat = (int)ReadBits(CodeLengthExtraBits[slot]) + CodeLengthRepeatOffsets[slot];
                    if (symbol + repeat > symbols)
                        throw new MalformedFileException($"A VP8L code-length repeat runs past symbol {symbols}.");
                    lengths.Slice(symbol, repeat).Fill((byte)(codeLength == CodeLengthRepeatCode ? previous : 0));
                    symbol += repeat;
                }
            }
        }

        // DecodeImageData. Each pixel enters the colour cache as it is produced: libwebp inserts in the same order,
        // lazily, and always before a lookup, so the cache a lookup sees is the same. At level 0 every completed batch of
        // RowsPerBatch rows goes through ProcessRows; a stream that stops at its end (EndRule.Stop) emits no more, as
        // libwebp's incremental decoder suspends there.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void DecodeImageData(
            Span<uint> data,
            int width,
            int height,
            HuffmanCodes codes,
            uint[]? cache,
            int cacheBits,
            bool level0,
            EndRule rule
        )
        {
            const int LengthCodeLimit = NumLiteralCodes + NumLengthCodes;
            int cacheLimit = LengthCodeLimit + (cache is null ? 0 : cache.Length);
            int hashShift = 32 - cacheBits;
            int mask = codes.Image is null ? -1 : (1 << codes.Bits) - 1;
            int end = width * height;
            int pos = 0;
            int col = 0;
            int row = 0;
            HuffmanGroup group = codes.GroupAt(0, 0);
            if (level0)
                _pixelsStarted = true;

            // Until the last bytes a pixel cannot pass the end of the data, whatever it is.
            LsbBitReader.Window bits = _reader.Enter();
            ref byte bytes = ref MemoryMarshal.GetReference(_data);
            int lastStart = _data.Length - MostBytesPerPixel;
            while (pos < end && bits.Position <= lastStart)
            {
                if ((col & mask) == 0)
                    group = codes.GroupAt(col, row);
                bits.Refill(ref bytes);
                int code = group.Green.Decode(ref bits);
                uint pixel;
                if (code < NumLiteralCodes)
                {
                    pixel = group.OtherChannels | ((uint)code << 8);
                    if (!group.TrivialLiterals)
                    {
                        pixel |= (uint)group.Red.Decode(ref bits) << 16;
                        pixel |= (uint)group.Blue.Decode(ref bits);
                        if (bits.Count < MostBitsPerSymbol)
                            bits.Refill(ref bytes);
                        pixel |= (uint)group.Alpha.Decode(ref bits) << 24;
                    }
                }
                else if (code < LengthCodeLimit)
                {
                    bits.Refill(ref bytes);
                    int length = CopyDistance(code - NumLiteralCodes, ref bits);
                    int distance = PlaneCodeToDistance(width, CopyDistance(group.Distance.Decode(ref bits), ref bits));
                    if (pos < distance || end - pos < length)
                        throw BadReference(pos, length, distance, end);
                    CopyPixels(data.Slice(pos - distance, distance + length), distance);
                    if (cache is not null)
                        foreach (uint copied in data.Slice(pos, length))
                            cache[(copied * HashMultiplier) >> hashShift] = copied;
                    pos += length;
                    col += length;
                    while (col >= width)
                    {
                        col -= width;
                        row++;
                        EndRow(row, level0);
                    }

                    if (pos < end)
                        group = codes.GroupAt(col, row);
                    continue;
                }
                else if (code < cacheLimit)
                {
                    pixel = cache![code - LengthCodeLimit];
                }
                else
                {
                    throw new MalformedFileException($"VP8L green symbol {code} is past the alphabet.");
                }

                data[pos++] = pixel;
                if (cache is not null)
                    cache[(pixel * HashMultiplier) >> hashShift] = pixel;
                if (++col == width)
                {
                    col = 0;
                    row++;
                    EndRow(row, level0);
                }
            }

            _reader.Leave(bits);
            while (pos < end)
            {
                if (rule == EndRule.AfterLastPixel && EndOfStream)
                    throw new MalformedFileException("The VP8L bitstream ends inside the pixel data.");
                if ((col & mask) == 0)
                    group = codes.GroupAt(col, row);
                int code = group.Green.Decode(ref _reader);
                if (StopsAtEnd(rule))
                    break;
                if (code < NumLiteralCodes)
                {
                    int red = group.Red.Decode(ref _reader);
                    int blue = group.Blue.Decode(ref _reader);
                    int alpha = group.Alpha.Decode(ref _reader);
                    if (StopsAtEnd(rule))
                        break;
                    data[pos] = ((uint)alpha << 24) | ((uint)red << 16) | ((uint)code << 8) | (uint)blue;
                }
                else if (code < LengthCodeLimit)
                {
                    int length = CopyDistance(code - NumLiteralCodes);
                    int distanceSymbol = group.Distance.Decode(ref _reader);
                    int distance = PlaneCodeToDistance(width, CopyDistance(distanceSymbol));
                    if (StopsAtEnd(rule))
                        break;
                    if (pos < distance || end - pos < length)
                        throw BadReference(pos, length, distance, end);
                    for (int i = 0; i < length; i++)
                    {
                        uint pixel = data[pos - distance];
                        data[pos++] = pixel;
                        if (cache is not null)
                            cache[(pixel * HashMultiplier) >> hashShift] = pixel;
                    }
                    col += length;
                    while (col >= width)
                    {
                        col -= width;
                        row++;
                        EndRow(row, level0);
                    }
                    if (pos < end)
                        group = codes.GroupAt(col, row);
                    continue;
                }
                else if (code < cacheLimit)
                {
                    data[pos] = cache![code - LengthCodeLimit];
                }
                else
                {
                    throw new MalformedFileException($"VP8L green symbol {code} is past the alphabet.");
                }

                if (cache is not null)
                    cache[(data[pos] * HashMultiplier) >> hashShift] = data[pos];
                pos++;
                if (++col == width)
                {
                    col = 0;
                    row++;
                    EndRow(row, level0);
                }
            }
            if (pos < end)
                return;
            if (rule == EndRule.Fail)
                CheckEndOfStream("the pixel data");
            if (level0)
                ProcessRows(height);
        }

        private static MalformedFileException BadReference(int pos, int length, int distance, int end) =>
            new($"A VP8L backward reference at pixel {pos} copies {length} pixels from {distance} back in a {end}-pixel image.");

        // Repeats the first `distance` pixels over the rest.
        private static void CopyPixels(Span<uint> pixels, int distance)
        {
            int length = pixels.Length - distance;
            if (distance == 1)
            {
                pixels[1..].Fill(pixels[0]);
            }
            else if (distance >= length)
            {
                pixels[..length].CopyTo(pixels[distance..]);
            }
            else
            {
                for (int i = distance; i < pixels.Length; i++)
                    pixels[i] = pixels[i - distance];
            }
        }

        // True when the stream has ended and the rule stops the decode there; throws when the rule fails it.
        private readonly bool StopsAtEnd(EndRule rule)
        {
            if (rule == EndRule.AfterLastPixel || !EndOfStream)
                return false;
            if (rule == EndRule.Stop)
                return true;
            throw new MalformedFileException("The VP8L bitstream ends inside the pixel data.");
        }

        private void EndRow(int row, bool level0)
        {
            if (level0)
                _rowsCompleted = row;
            if (row % RowsPerCheck == 0)
                WebPCheckpoints.Check(WebPCheckpoint.Vp8LRows, row, _ct);
            if (level0 && row % RowsPerBatch == 0)
                ProcessRows(row);
        }

        // GetCopyDistance, which GetCopyLength shares: a prefix symbol and its extra bits.
        private int CopyDistance(int symbol)
        {
            if (symbol < 4)
                return symbol + 1;
            int extraBits = (symbol - 2) >> 1;
            int offset = (2 + (symbol & 1)) << extraBits;
            return offset + (int)ReadBits(extraBits) + 1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int CopyDistance(int symbol, ref LsbBitReader.Window bits)
        {
            if (symbol < 4)
                return symbol + 1;
            int extraBits = (symbol - 2) >> 1;
            return ((2 + (symbol & 1)) << extraBits) + bits.Take(extraBits) + 1;
        }

        private static int PlaneCodeToDistance(int width, int planeCode)
        {
            if (planeCode > CodeToPlane.Length)
                return planeCode - CodeToPlane.Length;
            int distanceCode = CodeToPlane[planeCode - 1];
            int yOffset = distanceCode >> 4;
            int xOffset = 8 - (distanceCode & 0xf);
            int distance = yOffset * width + xOffset;
            // A distance below 1 happens at very small widths.
            return distance >= 1 ? distance : 1;
        }
    }
}
