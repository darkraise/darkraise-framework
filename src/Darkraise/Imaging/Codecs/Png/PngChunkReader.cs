using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Png;

internal readonly record struct PngHeader(int Width, int Height, int BitDepth, PngColorType ColorType, bool Interlaced)
{
    public int Channels =>
        ColorType switch
        {
            PngColorType.Gray or PngColorType.Palette => 1,
            PngColorType.GrayAlpha => 2,
            PngColorType.Rgb => 3,
            _ => 4,
        };

    public int FilterUnit => Math.Max(1, Channels * BitDepth / 8);

    public int RowBytes(int width)
    {
        long bytes = (((long)width * Channels * BitDepth) + 7) / 8;
        if (bytes >= Array.MaxLength)
            throw new ImageLimitExceededException($"A {width}-pixel PNG row needs {bytes} bytes, more than one buffer can hold.");
        return (int)bytes;
    }
}

internal readonly record struct ApngFrame(
    int Width,
    int Height,
    int X,
    int Y,
    ushort DelayNum,
    ushort DelayDen,
    byte Dispose,
    byte Blend,
    long FirstDataChunkOffset,
    int DataChunkCount,
    bool IsIdat
);

internal sealed class ApngAnimation
{
    public required int NumFrames { get; init; }
    public required int NumPlays { get; init; }
    public required bool IdatIsFrame0 { get; init; }
    public required IReadOnlyList<ApngFrame> Frames { get; init; }
}

internal sealed class PngFile
{
    public required PngHeader Header { get; init; }
    public required IByteSource Source { get; init; }

    // The IDAT run: the offset of its first chunk and the number of IDAT chunks; the payloads are found by re-reading
    // chunk headers, so the walk keeps nothing per chunk.
    public required long FirstDataChunkOffset { get; init; }
    public required int DataChunkCount { get; init; }

    // The non-empty IDAT payloads in file order, gathered on each call.
    // Re-reads every IDAT chunk header from the source.
    public List<(long Offset, int Length)> ReadImageSegments() => [.. PngChunkReader.ImageSegments(this)];

    public ApngAnimation? Animation { get; init; }
    public DecodeWarning? AnimationWarning { get; init; }
    public byte[]? Palette { get; init; }
    public byte[]? Transparency { get; init; }
    public byte[]? IccProfile { get; init; }
    public byte[]? Exif { get; init; }
    public byte[]? Xmp { get; init; }
}

// Splits a PNG into its header, its IDAT segments and the ancillary chunks the engine keeps. Metadata is
// best-effort: a damaged iCCP, eXIf or iTXt chunk yields no metadata rather than failing the open. Kept metadata is
// charged to DecodeLimits.MaxMetadataBytes, and going over it refuses the file.
internal static partial class PngChunkReader
{
    private const int CrcSliceBytes = 64 * 1024;
    private const int CancelEverySlices = 16;
    private const int InflateScratchBytes = 64 * 1024;
    private const int WalkCheckBytes = 1024 * 1024;
    private const int WalkCheckChunks = 4096;

    // FDICT in a zlib stream's header asks for a preset dictionary. PNG forbids one, and zlib reports it as an error
    // ZLibStream throws as neither InvalidDataException nor end of data, so every stream is checked before inflating.
    private const byte PresetDictionaryFlag = 0x20;
    private const string IdatCrcMessage = "The PNG IDAT chunk fails its CRC check.";

    private const uint Ihdr = 0x49484452;
    private const uint Plte = 0x504C5445;
    private const uint Idat = 0x49444154;
    private const uint Iend = 0x49454E44;
    private const uint Trns = 0x74524E53;
    private const uint Iccp = 0x69434350;
    private const uint Exif = 0x65584966;
    private const uint Itxt = 0x69545874;
    private const uint Actl = 0x6163544C;
    private const uint Fctl = 0x6663544C;
    private const uint Fdat = 0x66644154;

    public static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> XmpKeyword => "XML:com.adobe.xmp"u8;

    // Reads chunk headers through ReadAt and the payloads of the chunks it keeps, never an IDAT payload, so nothing
    // proportional to the pixel data is read before the caller has checked the declared size; VerifyImageData then
    // checks the IDAT CRCs.
    public static PngFile Read(IByteSource source, CancellationToken cancellationToken = default) =>
        Read(source, DecodeLimits.Default, cancellationToken);

    public static PngFile Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken = default) =>
        Read(source, limits, skipMetadata: false, cancellationToken);

    public static PngFile Read(IByteSource source, DecodeLimits limits, bool skipMetadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        long fileLength = source.Length;
        Span<byte> chunkHeader = stackalloc byte[8];
        if (fileLength < Signature.Length || source.ReadAt(0, chunkHeader) != 8 || !chunkHeader.SequenceEqual(Signature))
            throw new MalformedFileException("Not a PNG file: the signature is missing.");

        PngHeader? header = null;
        long firstIdat = -1;
        int idatCount = 0;
        ApngWalk? apng = null;
        bool idatSeen = false;
        long chunks = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        byte[]? icc = null;
        byte[]? exif = null;
        byte[]? xmp = null;
        bool iccSeen = false;
        bool xmpSeen = false;
        var walk = new Walk(source, limits.MaxMetadataBytes, cancellationToken);
        long pos = Signature.Length;
        bool ended = false;
        Span<byte> crcBytes = stackalloc byte[4];
        while (!ended)
        {
            // A file of millions of tiny chunks is walked in time bounded only by its length, so it must be cancellable.
            if (++chunks % WalkCheckChunks == 0)
                cancellationToken.ThrowIfCancellationRequested();
            // A file cut off after its image data still opens (libpng and WIC accept a missing IEND).
            if (fileLength - pos < 12)
            {
                if (idatSeen)
                    break;
                throw new MalformedFileException("The PNG file ends before its image data.");
            }
            walk.Read(pos, chunkHeader);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(chunkHeader);
            if (length > fileLength - pos - 12)
            {
                apng?.Truncated(BinaryPrimitives.ReadUInt32BigEndian(chunkHeader[4..]), length, pos);
                if (idatSeen)
                    break;
                throw new MalformedFileException("A PNG chunk runs past the end of the file.");
            }
            var type = chunkHeader.Slice(4, 4);
            foreach (byte b in type)
            {
                if (!char.IsAsciiLetter((char)b))
                    throw new MalformedFileException("A PNG chunk has an invalid type.");
            }
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(type);
            if (header is null && tag != Ihdr)
                throw new MalformedFileException("The PNG file does not start with an IHDR chunk.");

            int dataLength = (int)length;
            long dataOffset = pos + 8;
            bool critical = (type[0] & 0x20) == 0;
            long chunkStart = pos;
            pos += 12 + (long)dataLength;
            if (tag == Actl && apng is null && !idatSeen)
            {
                apng = ApngWalk.Start(source, chunkStart, dataLength, header!.Value, limits);
                continue;
            }
            if (tag is Fctl or Fdat)
            {
                apng?.Chunk(tag, chunkStart, dataLength, idatSeen);
                continue;
            }
            if (tag == Idat)
            {
                apng?.Idat(chunkStart);
                if (firstIdat < 0)
                    firstIdat = chunkStart;
                idatCount++;
                // An empty IDAT records no segment for VerifyImageData, so its CRC is checked here.
                if (dataLength == 0 && !CrcMatches(source, dataOffset, dataLength, type, cancellationToken))
                    throw new MalformedFileException(IdatCrcMessage);
                idatSeen = true;
                continue;
            }
            if (!Keeps(tag) || (skipMetadata && tag is Iccp or Exif or Itxt))
            {
                if (critical)
                {
                    if (!CrcMatches(source, dataOffset, dataLength, type, cancellationToken))
                        throw new MalformedFileException($"The PNG {Encoding.ASCII.GetString(type)} chunk fails its CRC check.");
                    throw new MalformedFileException(
                        $"The PNG file has an unknown critical chunk {Encoding.ASCII.GetString(type)}."
                    );
                }
                continue;
            }
            // Sized from the file's own length field, so refuse or skip a length the chunk can never have before
            // allocating for it; a skipped ancillary chunk needs no CRC check, a skipped critical one does.
            if (tag == Ihdr && dataLength != 13)
                throw new MalformedFileException("The PNG IHDR chunk has an invalid length.");
            // libpng reports a non-empty IEND as a benign error and still ends there; its body is never read.
            if (tag == Iend && dataLength != 0)
            {
                ended = true;
                continue;
            }
            if (tag == Plte && (dataLength == 0 || dataLength % 3 != 0 || dataLength > 256 * 3))
                throw new MalformedFileException("The PNG palette has an invalid length.");
            if (tag == Plte && (palette is not null || idatSeen))
            {
                if (!CrcMatches(source, dataOffset, dataLength, type, cancellationToken))
                    throw new MalformedFileException("The PNG PLTE chunk fails its CRC check.");
                continue;
            }
            if (
                (tag == Trns && (transparency is not null || dataLength > 256))
                || (tag == Exif && exif is not null)
                || (tag == Iccp && iccSeen)
                || (tag == Itxt && (xmpSeen || !walk.HasXmpKeyword(dataOffset, dataLength)))
            )
            {
                continue;
            }

            bool metadata = tag is Iccp or Exif or Itxt;
            if (metadata)
                walk.Charge(dataLength, ChunkName(tag));
            byte[] data = AllocationHook.Allocate<byte>(dataLength);
            walk.ReadBody(dataOffset, data);
            walk.Read(dataOffset + dataLength, crcBytes);
            if (Crc32.Compute(type, data) != BinaryPrimitives.ReadUInt32BigEndian(crcBytes))
            {
                if (critical)
                    throw new MalformedFileException($"The PNG {Encoding.ASCII.GetString(type)} chunk fails its CRC check.");
                if (metadata)
                    walk.Settle(dataLength, null);
                continue;
            }

            switch (tag)
            {
                case Ihdr:
                    if (header is not null)
                        throw new MalformedFileException("The PNG file has a second IHDR chunk.");
                    header = ParseHeader(data);
                    break;
                case Plte:
                    if (dataLength == 0 || dataLength % 3 != 0 || dataLength > 256 * 3)
                        throw new MalformedFileException("The PNG palette has an invalid length.");
                    if (palette is null && !idatSeen)
                        palette = data;
                    break;
                case Iend:
                    ended = true;
                    break;
                case Trns:
                    transparency ??= data;
                    break;
                case Iccp:
                    // Only the first chunk is ever inflated: a failed inflate must not invite another attempt.
                    if (!iccSeen)
                    {
                        iccSeen = true;
                        icc = ReadIccp(data, walk);
                        walk.Settle(dataLength, icc?.Length);
                    }
                    break;
                case Exif:
                    if (exif is null && dataLength > 0)
                        exif = data;
                    break;
                case Itxt:
                    xmpSeen = true;
                    xmp = ReadXmp(data, walk);
                    walk.Settle(dataLength, xmp?.Length);
                    break;
            }
        }

        var h = header ?? throw new MalformedFileException("The PNG file has no IHDR chunk.");
        if (!idatSeen)
            throw new MalformedFileException("The PNG file has no image data.");
        if (h.ColorType == PngColorType.Palette && palette is null)
            throw new MalformedFileException("The PNG palette image has no PLTE chunk.");
        apng?.Finish(pos, firstIdat, idatCount);
        return new PngFile
        {
            Header = h,
            Source = source,
            FirstDataChunkOffset = firstIdat,
            DataChunkCount = idatCount,
            Animation = apng?.Animation,
            AnimationWarning = apng?.Warning,
            Palette = palette,
            Transparency = transparency,
            IccProfile = icc,
            Exif = exif,
            Xmp = xmp,
        };
    }

    public static IEnumerable<(long Offset, int Length)> ImageSegments(PngFile png) =>
        Segments(png.Source, png.FirstDataChunkOffset, png.DataChunkCount, Idat);

    // A frame's data: the IDAT run for the IDAT frame, else its fdAT payloads after their sequence numbers.
    public static IEnumerable<(long Offset, int Length)> FrameSegments(PngFile png, ApngFrame frame) =>
        frame.IsIdat ? ImageSegments(png) : Segments(png.Source, frame.FirstDataChunkOffset, frame.DataChunkCount, Fdat);

    // The walk reads only an fdAT's sequence number, so every fdAT CRC, an empty payload's included, is checked here.
    public static void VerifyFrameData(PngFile png, ApngFrame frame, CancellationToken cancellationToken)
    {
        if (frame.IsIdat)
        {
            VerifyImageData(png.Source, png, cancellationToken);
            return;
        }
        byte[] header = new byte[8];
        byte[] slice = CodecBuffers.Rent(CrcSliceBytes);
        try
        {
            long slices = 0;
            long pos = frame.FirstDataChunkOffset;
            for (int seen = 0; seen < frame.DataChunkCount; )
            {
                ReadExactly(png.Source, pos, header);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
                if (BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4)) == Fdat)
                {
                    seen++;
                    if (
                        !CrcMatches(
                            png.Source,
                            pos + 8,
                            (int)length,
                            "fdAT"u8,
                            slice,
                            ref slices,
                            CancelEverySlices,
                            cancellationToken
                        )
                    )
                        throw new MalformedFileException("The APNG fdAT chunk fails its CRC check.");
                }
                pos += 12 + (long)length;
            }
        }
        finally
        {
            CodecBuffers.Return(slice);
        }
    }

    // The non-empty payloads of the first `count` chunks of type `tag` from `first` on, found by re-reading each 8-byte
    // chunk header; an fdAT payload starts after its 4-byte sequence number.
    public static IEnumerable<(long Offset, int Length)> Segments(IByteSource source, long first, int count, uint tag)
    {
        byte[] header = new byte[8];
        int skip = tag == Fdat ? 4 : 0;
        long pos = first;
        for (int seen = 0; seen < count; )
        {
            ReadExactly(source, pos, header);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4)) == tag)
            {
                seen++;
                if (length > skip)
                    yield return (pos + 8 + skip, (int)length - skip);
            }
            pos += 12 + (long)length;
        }
    }

    private static bool Keeps(uint tag) => tag is Ihdr or Plte or Iend or Trns or Iccp or Exif or Itxt;

    private static string ChunkName(uint tag) =>
        tag switch
        {
            Iccp => "iCCP",
            Exif => "eXIf",
            _ => "iTXt",
        };

    // Reads the zlib header across IDAT segments, since the first one may hold a single byte.
    public static bool ImageDataSetsPresetDictionary(IByteSource source, PngFile png) =>
        SetsPresetDictionary(source, ImageSegments(png));

    public static bool SetsPresetDictionary(IByteSource source, IEnumerable<(long Offset, int Length)> segments)
    {
        Span<byte> header = stackalloc byte[2];
        int have = 0;
        foreach (var (offset, length) in segments)
        {
            int take = Math.Min(length, header.Length - have);
            if (take > 0)
                have += source.ReadAt(offset, header.Slice(have, take));
            if (have == header.Length)
                return (header[1] & PresetDictionaryFlag) != 0;
        }
        return false;
    }

    // CRC-checks every IDAT segment Read recorded, in file order. The slice count runs across segments, so a file
    // of many small IDATs is as cancellable as one large one.
    public static void VerifyImageData(IByteSource source, PngFile png, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(png);
        int largest = 0;
        foreach (var (_, length) in ImageSegments(png))
            largest = Math.Max(largest, length);
        byte[] slice = CodecBuffers.Rent(Math.Min(largest, CrcSliceBytes));
        try
        {
            long slices = 0;
            foreach (var (offset, length) in ImageSegments(png))
            {
                if (!CrcMatches(source, offset, length, "IDAT"u8, slice, ref slices, CancelEverySlices, cancellationToken))
                    throw new MalformedFileException(IdatCrcMessage);
            }
        }
        finally
        {
            CodecBuffers.Return(slice);
        }
    }

    // Checks the token before every slice: an unknown critical chunk may be as long as the file.
    private static bool CrcMatches(
        IByteSource source,
        long dataOffset,
        int dataLength,
        ReadOnlySpan<byte> type,
        CancellationToken cancellationToken
    )
    {
        // In slices, so a chunk as long as the file never needs a buffer of its own size.
        byte[] slice = CodecBuffers.Rent(Math.Min(dataLength, CrcSliceBytes));
        try
        {
            long slices = 0;
            return CrcMatches(source, dataOffset, dataLength, type, slice, ref slices, 1, cancellationToken);
        }
        finally
        {
            CodecBuffers.Return(slice);
        }
    }

    // Folds the chunk's CRC through `slice`, checking the token before every `checkEvery`-th slice read.
    private static bool CrcMatches(
        IByteSource source,
        long dataOffset,
        int dataLength,
        ReadOnlySpan<byte> type,
        byte[] slice,
        ref long slices,
        int checkEvery,
        CancellationToken cancellationToken
    )
    {
        Span<byte> crcBytes = stackalloc byte[4];
        ReadExactly(source, dataOffset + dataLength, crcBytes);
        uint crc = Crc32.Update(0xFFFFFFFFu, type);
        for (int done = 0; done < dataLength; )
        {
            if (slices++ % checkEvery == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var part = slice.AsSpan(0, Math.Min(slice.Length, dataLength - done));
            ReadExactly(source, dataOffset + done, part);
            crc = Crc32.Update(crc, part);
            done += part.Length;
        }
        return (crc ^ 0xFFFFFFFFu) == BinaryPrimitives.ReadUInt32BigEndian(crcBytes);
    }

    // The caller has checked the range lies inside the source, so a short read means the source shrank underneath.
    private static void ReadExactly(IByteSource source, long offset, Span<byte> destination)
    {
        if (source.ReadAt(offset, destination) != destination.Length)
            throw new MalformedFileException("A PNG chunk runs past the end of the file.");
    }

    private static PngHeader ParseHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length != 13)
            throw new MalformedFileException("The PNG IHDR chunk is not 13 bytes long.");
        uint width = BinaryPrimitives.ReadUInt32BigEndian(data);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
        if (width == 0 || height == 0 || width > int.MaxValue || height > int.MaxValue)
            throw new MalformedFileException($"The PNG declares an invalid size {width}x{height}.");
        int depth = data[8];
        var colorType = (PngColorType)data[9];
        bool valid = colorType switch
        {
            PngColorType.Gray => depth is 1 or 2 or 4 or 8 or 16,
            PngColorType.Rgb or PngColorType.GrayAlpha or PngColorType.Rgba => depth is 8 or 16,
            PngColorType.Palette => depth is 1 or 2 or 4 or 8,
            _ => false,
        };
        if (!valid)
            throw new MalformedFileException($"The PNG colour type {data[9]} cannot have bit depth {depth}.");
        if (data[10] != 0 || data[11] != 0)
            throw new MalformedFileException("The PNG uses an unknown compression or filter method.");
        if (data[12] > 1)
            throw new MalformedFileException("The PNG uses an unknown interlace method.");
        return new PngHeader((int)width, (int)height, depth, colorType, data[12] == 1);
    }

    private static byte[]? ReadIccp(byte[] chunk, Walk walk)
    {
        int nul = chunk.AsSpan().IndexOf((byte)0);
        if (nul < 1 || nul > 79 || chunk.Length < nul + 2 || chunk[nul + 1] != 0)
            return null;
        return Inflate(chunk, nul + 2, chunk.Length - (nul + 2), walk, "iCCP");
    }

    private static byte[]? ReadXmp(byte[] chunk, Walk walk)
    {
        ReadOnlySpan<byte> data = chunk;
        int nul = data.IndexOf((byte)0);
        if (data.Length < nul + 3)
            return null;
        byte compressed = data[nul + 1];
        byte method = data[nul + 2];
        int language = data[(nul + 3)..].IndexOf((byte)0);
        if (language < 0)
            return null;
        int afterLanguage = nul + 3 + language + 1;
        int translated = data[afterLanguage..].IndexOf((byte)0);
        if (translated < 0)
            return null;
        int start = afterLanguage + translated + 1;
        int count = chunk.Length - start;
        if (compressed == 0)
        {
            if (count == 0)
                return null;
            byte[] packet = CodecBuffers.Allocate(count);
            data[start..].CopyTo(packet);
            return packet;
        }
        return compressed == 1 && method == 0 ? Inflate(chunk, start, count, walk, "iTXt") : null;
    }

    // The chunk's whole body is already charged, so the inflated stream may grow to that plus what the limit has left;
    // every buffer is sized under that bound, and growing past it refuses the file before the buffer grows.
    private static byte[]? Inflate(byte[] array, int offset, int count, Walk walk, string chunk)
    {
        if (count >= 2 && (array[offset + 1] & PresetDictionaryFlag) != 0)
            return null;
        int stored = array.Length;
        long allowance = Math.Min(walk.Allowance + stored, Array.MaxLength);
        int scratchBytes = (int)Math.Min(InflateScratchBytes, allowance + 1);
        byte[] scratch = CodecBuffers.Rent(scratchBytes);
        byte[]? output = null;
        // What was asked for, not the rented array's length, which depends on what the pool holds: grown from that,
        // the requests and so the fuzz figures would differ between a cold and a warm pool.
        int capacity = 0;
        try
        {
            using var input = new MemoryStream(array, offset, count, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            int length = 0;
            int read;
            while (true)
            {
                walk.CancellationToken.ThrowIfCancellationRequested();
                if ((read = zlib.Read(scratch, 0, scratchBytes)) == 0)
                    break;
                if (length + (long)read > allowance)
                    throw walk.Over(walk.Charged - stored + length + read, chunk);
                if (output is null || length + read > capacity)
                {
                    long size = output is null ? scratchBytes : Math.Max(length + read, (long)capacity * 2);
                    capacity = (int)Math.Min(size, allowance);
                    byte[] grown = CodecBuffers.Rent(capacity);
                    if (output is not null)
                    {
                        output.AsSpan(0, length).CopyTo(grown);
                        CodecBuffers.Return(output);
                    }
                    output = grown;
                }
                scratch.AsSpan(0, read).CopyTo(output.AsSpan(length));
                length += read;
            }
            if (output is null || !EndsWithAdler32Of(array.AsSpan(offset, count), output.AsSpan(0, length)))
                return null;
            byte[] inflated = CodecBuffers.Allocate(length);
            output.AsSpan(0, length).CopyTo(inflated);
            return inflated;
        }
        catch (InvalidDataException)
        {
            return null;
        }
        finally
        {
            CodecBuffers.Return(scratch);
            if (output is not null)
                CodecBuffers.Return(output);
        }
    }

    // The chunk walk's reads and its metadata charge. Every read counts towards the next cancellation check, so the walk
    // checks the token at least once per WalkCheckBytes it reads (headers, kept bodies in slices and their CRCs).
    private sealed class Walk(IByteSource source, long maxMetadataBytes, CancellationToken cancellationToken)
    {
        private long _unchecked;

        public CancellationToken CancellationToken => cancellationToken;

        public long Charged { get; private set; }

        // What the limit has left for the chunk being read.
        public long Allowance => maxMetadataBytes - Charged;

        public void Read(long offset, Span<byte> destination)
        {
            ReadExactly(source, offset, destination);
            _unchecked += destination.Length;
            if (_unchecked >= WalkCheckBytes)
            {
                _unchecked = 0;
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        public void ReadBody(long offset, Span<byte> destination)
        {
            for (int done = 0; done < destination.Length; done += CrcSliceBytes)
                Read(offset + done, destination.Slice(done, Math.Min(CrcSliceBytes, destination.Length - done)));
        }

        // Only the keyword and its terminator are read, so a text chunk the codec does not keep is never allocated.
        public bool HasXmpKeyword(long dataOffset, int dataLength)
        {
            Span<byte> keyword = stackalloc byte[XmpKeyword.Length + 1];
            if (dataLength < keyword.Length)
                return false;
            Read(dataOffset, keyword);
            return keyword[^1] == 0 && keyword[..^1].SequenceEqual(XmpKeyword);
        }

        public void Charge(long bytes, string chunk)
        {
            if (bytes > Allowance)
                throw Over(Charged + bytes, chunk);
            Charged += bytes;
        }

        // A chunk was charged its stored length; it ends up costing the larger of that and what it keeps, or nothing
        // when it keeps nothing.
        public void Settle(long stored, long? kept) => Charged += kept is { } k ? Math.Max(0, k - stored) : -stored;

        public ImageLimitExceededException Over(long total, string chunk) =>
            new(
                $"The PNG {chunk} chunk brings the file's metadata to at least {total.ToString(CultureInfo.InvariantCulture)} "
                    + $"bytes; the limit is {maxMetadataBytes.ToString(CultureInfo.InvariantCulture)}."
            );
    }

    // A zlib stream ends with the Adler-32 of what it inflates to. ZLibStream hands back the output of a stream cut
    // short without an error, so the checksum is what tells a whole profile or packet from part of one.
    private static bool EndsWithAdler32Of(ReadOnlySpan<byte> compressed, ReadOnlySpan<byte> inflated)
    {
        const uint Modulus = 65521;
        if (compressed.Length < 6)
            return false;
        uint a = 1,
            b = 0;
        foreach (byte value in inflated)
        {
            a = (a + value) % Modulus;
            b = (b + a) % Modulus;
        }
        return BinaryPrimitives.ReadUInt32BigEndian(compressed[^4..]) == ((b << 16) | a);
    }
}
