// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dec/vp8l_dec.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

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

// VP8L decoding as libwebp's non-incremental WebPDecode runs it. Reading past the data is end of stream once more than
// max(64, 8 x length) bits are consumed (VP8LIsEndOfStream), and any end of stream fails the decode: every path of
// vp8l_dec.c ends on an end-of-stream check, and the flag never clears.
internal static class Vp8LDecoder
{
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
    private const int RowsPerCheck = 16;
    private const int GroupsPerCheck = 256;
    private const uint HashMultiplier = 0x1e35a7bd;

    // HuffmanDecodeTable's primary table holds at most 2^10 entries; each secondary table of width w (at most 5 bits
    // past a 10-bit primary) belongs to a complete subtree with at least w + 1 leaves, so the secondaries of an
    // n-symbol code hold at most 16n/3 entries.
    private const int PrimaryEntries = 1 << 10;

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

    // Decodes a VP8L bitstream of width x height pixels into argb (0xAARRGGBB). charged is the running total of the
    // decode's buffers against limits.MaxDecompressedBytes; this adds the entropy image, the colour cache and the
    // Huffman tables, each before it is built.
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
        _ = cutOff;

        WebPCodec.BitstreamDecodersCreated++;
        var decoding = new Decoding(data, limits, ref charged, ct);
        if (mode == Vp8LDecodeMode.Image)
            decoding.ReadImageHeader(width, height);
        decoding.DecodeLevel0(width, height, argb);
        rowsDecoded = height;
    }

    private static int SubSampleSize(int size, int bits) => (size + (1 << bits) - 1) >> bits;

    // The five codes of one Huffman group: green with the length prefixes and the colour cache keys, red, blue, alpha
    // and the distance prefixes.
    private sealed class HuffmanGroup(HuffmanDecodeTable[] tables)
    {
        public readonly HuffmanDecodeTable Green = tables[0];
        public readonly HuffmanDecodeTable Red = tables[1];
        public readonly HuffmanDecodeTable Blue = tables[2];
        public readonly HuffmanDecodeTable Alpha = tables[3];
        public readonly HuffmanDecodeTable Distance = tables[4];
    }

    // The groups an image stream decodes with, and the entropy image that picks one per tile (none: group 0 throughout).
    private readonly struct HuffmanCodes(HuffmanGroup?[] groups, uint[]? image, int bits, int imageWidth)
    {
        public readonly HuffmanGroup?[] Groups = groups;
        public readonly uint[]? Image = image;
        public readonly int Bits = bits;
        public readonly int ImageWidth = imageWidth;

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
                throw new ImageLimitExceededException($"The VP8L {what} needs {bytes} bytes, past the largest buffer.");
            if (_charged + bytes > _limits.MaxDecompressedBytes)
                throw new ImageLimitExceededException(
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

        // DecodeImageStream at level 0: transforms (none yet), the colour cache, the Huffman codes with their entropy
        // image, then the pixels straight into argb.
        public void DecodeLevel0(int width, int height, Span<uint> argb)
        {
            if (ReadBit())
                throw new NotSupportedException("VP8L transforms land in Task 8.");
            int cacheBits = ReadColorCacheBits();
            HuffmanCodes codes = ReadHuffmanCodes(width, height, cacheBits, allowRecursion: true);
            uint[]? cache = AllocateColorCache(cacheBits);
            DecodeImageData(argb[..(width * height)], width, height, codes, cache, cacheBits);
        }

        // DecodeImageStream below level 0: an entropy image, with no transform and no entropy image of its own.
        private uint[] DecodeSubImage(int width, int height)
        {
            int cacheBits = ReadColorCacheBits();
            HuffmanCodes codes = ReadHuffmanCodes(width, height, cacheBits, allowRecursion: false);
            uint[]? cache = AllocateColorCache(cacheBits);
            long pixels = (long)width * height;
            Charge(pixels * sizeof(uint), "entropy image");
            uint[] data = AllocationHook.Allocate<uint>(pixels);
            DecodeImageData(data, width, height, codes, cache, cacheBits);
            return data;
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
                image = DecodeSubImage(imageWidth, SubSampleSize(height, bits));
                for (int i = 0; i < image.Length; i++)
                {
                    // The group index is stored in the red and green bytes.
                    uint group = (image[i] >> 8) & 0xffff;
                    image[i] = group;
                    declared = Math.Max(declared, (int)group + 1);
                }
            }
            CheckEndOfStream("the entropy image");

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

            byte[] codeLengths = AllocationHook.Allocate<byte>(maxAlphabet);
            var groups = new HuffmanGroup?[declared];
            var tables = new HuffmanDecodeTable[AlphabetSizes.Length];
            for (int g = 0; g < declared; g++)
            {
                for (int j = 0; j < tables.Length; j++)
                    tables[j] = ReadHuffmanCode(AlphabetSizes[j] + (j == 0 ? cacheSize : 0), codeLengths);
                if (used[g])
                    groups[g] = new HuffmanGroup(tables);
                if ((g + 1) % GroupsPerCheck == 0)
                    WebPCheckpoints.Check(WebPCheckpoint.Vp8LGroups, g + 1, _ct);
            }
            return new HuffmanCodes(groups, image, bits, imageWidth);
        }

        // ReadHuffmanCode: a simple code of one or two literal symbols (a symbol past the alphabet is dropped, as
        // BuildHuffmanTable reads only alphabet-size lengths), or code lengths coded with the code-length code.
        private HuffmanDecodeTable ReadHuffmanCode(int alphabetSize, byte[] codeLengths)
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

        // DecodeImageData without incremental suspension. Each pixel enters the colour cache as it is produced: libwebp
        // inserts in the same order, lazily, and always before a lookup, so the cache a lookup sees is the same.
        private void DecodeImageData(Span<uint> data, int width, int height, HuffmanCodes codes, uint[]? cache, int cacheBits)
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
            while (pos < end)
            {
                if ((col & mask) == 0)
                    group = codes.GroupAt(col, row);
                int code = group.Green.Decode(ref _reader);
                CheckEndOfStream("the pixel data");
                if (code < NumLiteralCodes)
                {
                    int red = group.Red.Decode(ref _reader);
                    int blue = group.Blue.Decode(ref _reader);
                    int alpha = group.Alpha.Decode(ref _reader);
                    CheckEndOfStream("the pixel data");
                    data[pos] = ((uint)alpha << 24) | ((uint)red << 16) | ((uint)code << 8) | (uint)blue;
                }
                else if (code < LengthCodeLimit)
                {
                    int length = CopyDistance(code - NumLiteralCodes);
                    int distanceSymbol = group.Distance.Decode(ref _reader);
                    int distance = PlaneCodeToDistance(width, CopyDistance(distanceSymbol));
                    CheckEndOfStream("the pixel data");
                    if (pos < distance || end - pos < length)
                        throw new MalformedFileException(
                            $"A VP8L backward reference at pixel {pos} copies {length} pixels from {distance} back in a {end}-pixel image."
                        );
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
                        if (row % RowsPerCheck == 0)
                            WebPCheckpoints.Check(WebPCheckpoint.Vp8LRows, row, _ct);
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
                    if (row % RowsPerCheck == 0)
                        WebPCheckpoints.Check(WebPCheckpoint.Vp8LRows, row, _ct);
                }
            }
            CheckEndOfStream("the pixel data");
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
