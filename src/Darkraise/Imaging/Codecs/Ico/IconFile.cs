using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Ico;

// One directory entry as the walk left it. Offset and Length are the entry's byte range, clipped to the file.
// BitsPerSample is what ImageInfo reports for the image, and PaletteColors the count of four-byte palette entries
// after a bitmap header. A dropped entry (Entry.Frame -1) keeps the directory's size, and nothing more of it is read.
internal readonly record struct IconImage(IconEntry Entry, long Offset, long Length, int BitsPerSample, int PaletteColors);

// The walk of an icon or cursor file: the 6-byte header, the 16-byte directory entries and the first bytes of each
// image, never its pixels.
//
// Every entry is read through a view of its own byte range, its offset and declared length clipped to the file, and
// no byte outside that range is read as part of it. An image's size and depth come from its 40-byte bitmap header,
// whose height counts the colour rows and the mask rows together, or from its PNG IHDR, of which only the first 33
// bytes of the PNG are read: a full chunk walk per entry would make entries that share bytes quadratic.
//
// An entry is dropped with ico.truncated when its range ends before its bitmap header and palette do, or when it is
// a PNG whose declared bytes are not all in the file, and with ico.corrupt-entry when it holds neither a PNG with a
// usable IHDR nor a usable bitmap header, or when keeping it would take the kept entries' lengths, summed in
// directory order, past the length of the file. That sum is what stops entries that overlap from making one call
// read the same bytes more often than the file is long. A bitmap entry whose range ends inside its rows or its mask
// is kept, with ico.truncated. A file with no entry left is refused.
//
// The kept entries are the frames, best first: the most pixels, then the higher bit depth, then directory order.
//
// A decode walks the file as Identify does and then reads each frame it delivers through the view of that entry's
// byte range, as Bgra8 at the frame's own size. A bitmap entry is its palette, its colour rows and its 1-bit mask
// rows, both bottom-up. Below 32 bits a set mask bit makes the pixel transparent and leaves its colour; at 32 bits
// the stored alpha is delivered, unless every alpha byte the entry holds is 0, when the mask decides as it does
// below 32 bits. A pixel whose bytes the range does not hold whole is all zero, and a pixel it holds whose mask bit
// it does not hold is opaque: the walk has already warned of such an entry. A PNG entry is decoded by PngCodec.
internal sealed class IconFile
{
    internal const int SniffLength = 22;

    internal static readonly PixelFormat[] EncodeFormats = [PixelFormat.Bgra8, PixelFormat.Rgba8];

    // What the codecs hand out: a caller that casts the list back cannot rewrite the array the encoder checks.
    internal static readonly IReadOnlyList<PixelFormat> EncodeFormatList = Array.AsReadOnly(EncodeFormats);

    internal const string TruncatedCode = "ico.truncated";
    internal const string CorruptEntryCode = "ico.corrupt-entry";

    private const int HeaderBytes = 6;
    private const int EntryBytes = 16;
    private const int BitmapHeaderBytes = 40;
    private const int PngHeadBytes = 33;
    private const int BandRows = 256;
    private const int MaxSide = 256;
    private const uint OpaqueBlack = 0xFF000000u;

    private static readonly PngCodec PngPayloads = new() { SkipsMetadata = true };
    private static readonly PngEncoderOptions PngDefaults = new();

    // An icon's 16-bit pixels are 5-5-5, and its 32-bit pixels blue, green, red and alpha bytes.
    private static readonly Masks Rgb555 = new(
        new MaskChannel(0x7C00),
        new MaskChannel(0x03E0),
        new MaskChannel(0x001F),
        MaskChannel.Empty
    );

    private static readonly Masks Argb8888 = new(
        new MaskChannel(0x00FF0000),
        new MaskChannel(0x0000FF00),
        new MaskChannel(0x000000FF),
        new MaskChannel(0xFF000000)
    );

    private readonly IconImage[] _images;
    private readonly int[] _frames;
    private readonly DecodeWarning[] _warnings;

    private IconFile(bool isCursor, IconImage[] images, int[] frames, DecodeWarning[] warnings)
    {
        IsCursor = isCursor;
        _images = images;
        _frames = frames;
        _warnings = warnings;
    }

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    internal bool IsCursor { get; }

    // The directory entries in file order.
    internal IReadOnlyList<IconImage> Images => _images;

    // The directory index of each frame, best first.
    internal IReadOnlyList<int> Frames => _frames;

    // The warnings the directory and the file's length establish, in directory order.
    internal IReadOnlyList<DecodeWarning> Warnings => _warnings;

    // The first entry's reserved byte and its image offset, which cannot lie inside the directory, are what tell a
    // directory from another format's first bytes.
    internal static bool Sniff(ReadOnlySpan<byte> header, bool cursor)
    {
        if (header.Length < SniffLength)
            return false;
        int count = U16(header, 4);
        return U16(header, 0) == 0
            && U16(header, 2) == (cursor ? 2 : 1)
            && count >= 1
            && header[HeaderBytes + 3] == 0
            && U32(header, HeaderBytes + 12) >= (uint)(HeaderBytes + (EntryBytes * count));
    }

    internal static IconFile Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        Read(source, limits, null, cancellationToken);

    // cursor names the one type the caller reads: a file of the other type is refused before its directory is walked.
    internal static IconFile Read(IByteSource source, DecodeLimits limits, bool? cursor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (source.ReadAt(0, header) < HeaderBytes)
            throw new MalformedFileException("The icon header is truncated.");
        int type = U16(header, 2);
        if (U16(header, 0) != 0 || type is not (1 or 2))
            throw new MalformedFileException("Not an icon or cursor file: its first words are not 0 and 1 or 2.");
        bool isCursor = type == 2;
        if (cursor is { } wanted && wanted != isCursor)
            throw new MalformedFileException(
                isCursor ? "The file is a cursor, not an icon." : "The file is an icon, not a cursor."
            );
        int count = U16(header, 4);
        if (count == 0)
            throw new MalformedFileException("The icon directory lists no image.");
        if (count > limits.MaxFrames)
            throw new ImageLimitExceededException($"The icon directory lists {count} images; the limit is {limits.MaxFrames}.");
        int directoryBytes = EntryBytes * count;
        if (HeaderBytes + directoryBytes > source.Length)
            throw new MalformedFileException("The icon directory is truncated.");

        IconImage[] images = AllocationHook.Allocate<IconImage>(count);
        var warnings = new List<DecodeWarning>();
        int kept = 0;
        byte[] directory = CodecBuffers.Rent(directoryBytes);
        try
        {
            if (source.ReadAt(HeaderBytes, directory.AsSpan(0, directoryBytes)) < directoryBytes)
                throw new MalformedFileException("The source ended before the length it reports.");
            long keptBytes = 0;
            for (int i = 0; i < count; i++)
            {
                CodecCheckpoints.Check(CodecCheckpoints.IcoEntry, i, cancellationToken);
                ReadOnlySpan<byte> entry = directory.AsSpan(i * EntryBytes, EntryBytes);
                images[i] = Walk(source, i, entry, isCursor, limits, ref keptBytes, warnings);
                if (images[i].Entry.Frame == 0)
                    kept++;
            }
        }
        finally
        {
            CodecBuffers.Return(directory);
        }
        if (kept == 0)
            throw new MalformedFileException("The icon holds no image that can be read.");

        int[] frames = AllocationHook.Allocate<int>(kept);
        for (int i = 0, k = 0; i < count; i++)
        {
            if (images[i].Entry.Frame == 0)
                frames[k++] = i;
        }
        Array.Sort(frames, (a, b) => BestFirst(images[a].Entry, a, images[b].Entry, b));
        for (int k = 0; k < frames.Length; k++)
            images[frames[k]] = images[frames[k]] with { Entry = images[frames[k]].Entry with { Frame = k } };
        return new IconFile(isCursor, images, frames, [.. warnings]);
    }

    // What Identify and every decode report: frame 0's size and stored depth.
    internal ImageInfo Describe(string formatId)
    {
        IconImage best = _images[_frames[0]];
        return new ImageInfo
        {
            FormatId = formatId,
            Width = best.Entry.Width,
            Height = best.Entry.Height,
            PixelFormat = PixelFormat.Bgra8,
            BitsPerSample = best.BitsPerSample,
            FrameCount = _frames.Length,
            Warnings = _warnings,
        };
    }

    // The one frame the request names.
    internal static ImageInfo Decode(
        IByteSource source,
        bool cursor,
        string formatId,
        DecodeRequest request,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(sink);
        return Deliver(source, cursor, formatId, request, new OneFrameSink(sink), all: false, cancellationToken);
    }

    // Every frame from the one the request names on, best first.
    internal static ImageInfo DecodeFrames(
        IByteSource source,
        bool cursor,
        string formatId,
        DecodeRequest request,
        IFrameSink sink,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(sink);
        return Deliver(source, cursor, formatId, request, sink, all: true, cancellationToken);
    }

    // The region is in the coordinates of each frame decoded. A frame's four bytes per pixel are charged, on top of
    // the frames this call delivered before it, before its sink is asked for; the region does not lower the charge.
    private static ImageInfo Deliver(
        IByteSource source,
        bool cursor,
        string formatId,
        DecodeRequest request,
        IFrameSink sink,
        bool all,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        request.RefuseRegionWithTargetSize();
        ArgumentOutOfRangeException.ThrowIfNegative(request.Frame, nameof(request));
        IconFile icon = Read(source, request.Limits, cursor, cancellationToken);
        int count = icon._frames.Length;
        if (request.Frame >= count)
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The icon has {count} frame(s); frame {request.Frame} does not exist."
            );

        long limit = request.Limits.MaxDecompressedBytes;
        long charged = 0;
        List<DecodeWarning>? payloadWarnings = null;
        int last = all ? count - 1 : request.Frame;
        for (int index = request.Frame; index <= last; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IconImage image = icon._images[icon._frames[index]];
            int width = image.Entry.Width;
            int height = image.Entry.Height;
            var whole = new RectI(0, 0, width, height);
            RectI extent = request.Region is { } region ? RectI.Intersect(region, whole) : whole;
            if (extent.IsEmpty)
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    $"The region {request.Region} misses frame {index} of the icon, which is {width}x{height}."
                );
            long pixels = (long)width * height;
            if (pixels > (limit - charged) / 4)
                throw new ImageLimitExceededException(
                    $"Frame {index} of the icon decodes to four bytes for each of its {width}x{height} pixels, after "
                        + $"{charged} bytes of the frames before it; the limit is {limit} bytes."
                );
            long left = limit - charged;
            charged += pixels * 4;
            long bandBytes = (long)width * 4 * Math.Min(BandRows, height);
            if (bandBytes > Array.MaxLength)
                throw new ImageLimitExceededException(
                    $"A band of frame {index} of the icon needs {bandBytes} bytes, more than one buffer can hold."
                );

            IPixelSink? output = sink.BeginFrame(index, TimeSpan.Zero);
            if (output is null)
                break;
            var header = new ImageHeader(new SizeI(width, height), PixelFormat.Bgra8, 1, null, whole);
            IPixelSink target = extent == whole ? output : new ExtentSink(output, extent);
            using var range = new SliceSource(source, image.Offset, image.Length);
            if (!image.Entry.IsPng)
            {
                DecodeBitmap(range, image, header, target, cancellationToken);
                continue;
            }

            // The payload is decoded under the caller's limits, less what the frames before it were charged, and neither
            // the frame nor the region of the request reaches it. Its warnings and its exceptions pass through.
            var payload = new DecodeRequest { Limits = request.Limits with { MaxDecompressedBytes = left } };
            ImageInfo decoded = PngPayloads.Decode(
                range,
                payload,
                new BmpCodec.PayloadSink(target, header, cancellationToken),
                cancellationToken
            );
            if (decoded.Warnings.Count > 0)
                (payloadWarnings ??= []).AddRange(decoded.Warnings);
        }

        ImageInfo info = icon.Describe(formatId);
        return payloadWarnings is null ? info : info with { Warnings = [.. icon._warnings, .. payloadWarnings] };
    }

    // One bitmap entry in bands of at most BandRows rows. Rows are stored bottom-up, so a band's colour rows are
    // one block of the entry and its mask rows another.
    private static void DecodeBitmap(
        SliceSource range,
        in IconImage image,
        ImageHeader header,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        int width = image.Entry.Width;
        int height = image.Entry.Height;
        int bits = image.Entry.BitsPerPixel;
        // Neither stride passes four bytes a pixel, which the caller has held to one buffer for a band.
        int stride = (int)((((long)width * bits) + 31) / 32 * 4);
        int maskStride = (int)(((long)width + 31) / 32 * 4);
        int outStride = width * 4;
        long pixelOffset = BitmapHeaderBytes + (4L * image.PaletteColors);
        long maskOffset = pixelOffset + ((long)stride * height);
        var bmp = new BmpHeader(
            width,
            height,
            bits,
            TopDown: false,
            BmpEncoding.Uncompressed,
            pixelOffset,
            ReadPalette(range, image.PaletteColors),
            bits == 16 ? Rgb555 : Argb8888,
            ProfileOffset: 0,
            ProfileLength: 0,
            PayloadLength: 0
        );

        int bandRows = Math.Min(BandRows, height);
        byte[] colour = CodecBuffers.Rent(stride * bandRows);
        byte[] mask = CodecBuffers.Rent(maskStride * bandRows);
        byte[] band = CodecBuffers.Rent(outStride * bandRows);
        try
        {
            bool masked =
                bits < 32 || HoldsNoAlpha(range, pixelOffset, maskOffset, colour.AsSpan(0, stride * bandRows), cancellationToken);
            sink.Begin(header);
            int rows;
            for (int bandY = 0; bandY < height; bandY += rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                rows = Math.Min(BandRows, height - bandY);
                long firstStored = height - bandY - rows;
                int held = ReadHeld(range, pixelOffset + (firstStored * stride), colour.AsSpan(0, rows * stride));
                int heldMask = masked
                    ? ReadHeld(range, maskOffset + (firstStored * maskStride), mask.AsSpan(0, rows * maskStride))
                    : 0;
                for (int r = 0; r < rows; r++)
                {
                    int stored = rows - 1 - r;
                    int rowBytes = Math.Clamp(held - (stored * stride), 0, stride);
                    Span<byte> pixels = band.AsSpan(r * outStride, outStride);
                    int whole = (int)Math.Min(width, (long)rowBytes * 8 / bits);
                    // Zeros are written: the pooled buffer holds whatever its last user left.
                    if (whole < width)
                        pixels.Clear();
                    if (whole == 0)
                        continue;
                    BmpHeader part = whole == width ? bmp : bmp with { Width = whole };
                    BmpRows.DecodeRow(colour.AsSpan(stored * stride, rowBytes), pixels, in part);
                    if (!masked)
                        continue;
                    int maskBytes = Math.Clamp(heldMask - (stored * maskStride), 0, maskStride);
                    ReadOnlySpan<byte> maskRow = mask.AsSpan(stored * maskStride, maskBytes);
                    for (int x = 0; x < whole; x++)
                    {
                        bool hidden = x >> 3 < maskBytes && (maskRow[x >> 3] & (0x80 >> (x & 7))) != 0;
                        pixels[(x * 4) + 3] = hidden ? (byte)0 : (byte)255;
                    }
                }
                sink.WriteRows(0, bandY, rows, band.AsSpan(0, rows * outStride), outStride);
            }
        }
        finally
        {
            CodecBuffers.Return(colour);
            CodecBuffers.Return(mask);
            CodecBuffers.Return(band);
        }
    }

    // Whether every alpha byte of the 32-bit pixels the entry holds whole, from offset up to end, is 0.
    private static bool HoldsNoAlpha(SliceSource range, long offset, long end, Span<byte> buffer, CancellationToken ct)
    {
        long whole = (Math.Min(end, range.Length) - offset) / 4 * 4;
        int chunk = buffer.Length / 4 * 4;
        for (long done = 0; done < whole; done += chunk)
        {
            ct.ThrowIfCancellationRequested();
            Span<byte> pixels = buffer[..(int)Math.Min(chunk, whole - done)];
            ReadHeld(range, offset + done, pixels);
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                    return false;
            }
        }
        return true;
    }

    // Reads what the entry holds of destination's bytes at offset, and returns their count.
    private static int ReadHeld(SliceSource range, long offset, Span<byte> destination)
    {
        int count = (int)Math.Clamp(range.Length - offset, 0, destination.Length);
        if (count > 0 && range.ReadAt(offset, destination[..count]) < count)
            throw new MalformedFileException("The source ended before the length it reports.");
        return count;
    }

    // The walk kept the entry only with its whole palette inside its range. The reserved byte of an entry is not
    // its alpha, and an index past the stored colours reads opaque black, as in a BMP file.
    private static uint[] ReadPalette(SliceSource range, int colors)
    {
        if (colors == 0)
            return [];
        Span<byte> stored = stackalloc byte[4 * 256];
        stored = stored[..(4 * colors)];
        if (range.ReadAt(BitmapHeaderBytes, stored) < stored.Length)
            throw new MalformedFileException("The source ended before the length it reports.");
        var palette = new uint[256];
        Array.Fill(palette, OpaqueBlack);
        for (int i = 0; i < colors; i++)
            palette[i] = BinaryPrimitives.ReadUInt32LittleEndian(stored[(i * 4)..]) | OpaqueBlack;
        return palette;
    }

    // One encoded image and what its directory entry states. Bits is the bit count of a bitmap, and 32 for a PNG.
    private readonly record struct Written(byte[] Payload, int Width, int Height, int Bits, PointI Hotspot);

    // Writes one entry per frame, in the order given, and then the payloads in that order. A frame whose longer
    // side reaches options.PngThreshold is a PNG file as PngCodec writes it with its default options; any other is
    // a bitmap at options.Depth. hotspots is empty for an icon, and for a cursor whose hotspots are all (0, 0).
    //
    // Each frame is validated and encoded before the next one is asked for, because the caller may reuse its buffer
    // from then on, and the file is written only after the last one, so a refused encode writes nothing.
    internal static void Write(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        bool cursor,
        IcoEncoderOptions options,
        IReadOnlyList<PointI> hotspots,
        CancellationToken cancellationToken
    )
    {
        var images = new List<Written>();
        long fileBytes = HeaderBytes;
        foreach (EncodeFrame frame in frames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int index = images.Count;
            if (index == ushort.MaxValue)
                throw new ArgumentException($"An icon holds at most {ushort.MaxValue} images.", nameof(frames));
            PixelBuffer buffer = frame.Buffer;
            int width = buffer.Width;
            int height = buffer.Height;
            if (Array.IndexOf(EncodeFormats, buffer.Format) < 0)
            {
                throw new ArgumentException(
                    $"An icon encodes {string.Join(", ", EncodeFormats)}, not {buffer.Format} (frame {index}).",
                    nameof(frames)
                );
            }
            if (width > MaxSide || height > MaxSide)
            {
                throw new ArgumentException(
                    $"Frame {index} is {width}x{height}; an icon's images are at most {MaxSide} pixels a side.",
                    nameof(frames)
                );
            }
            PointI hotspot = default;
            if (hotspots.Count > 0)
            {
                if (index >= hotspots.Count)
                    throw new ArgumentException($"There are more frames than the {hotspots.Count} hotspot(s).", nameof(options));
                hotspot = hotspots[index];
                if ((uint)hotspot.X >= (uint)width || (uint)hotspot.Y >= (uint)height)
                {
                    throw new ArgumentException(
                        $"The hotspot ({hotspot.X}, {hotspot.Y}) is outside frame {index}, which is {width}x{height}.",
                        nameof(options)
                    );
                }
            }

            bool png = options.PngThreshold is { } threshold && Math.Max(width, height) >= threshold;
            int bits = png ? 32 : BitCount(options.Depth);
            byte[] payload = png
                ? PngPayload(buffer, cancellationToken)
                : BitmapPayload(buffer, bits, options, cancellationToken);
            fileBytes += EntryBytes + payload.Length;
            if (fileBytes > uint.MaxValue)
                throw new ArgumentException("The frames do not fit the 4 GiB an icon file can hold.", nameof(frames));
            images.Add(new Written(payload, width, height, bits, hotspot));
        }
        if (images.Count == 0)
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        if (hotspots.Count > images.Count)
            throw new ArgumentException($"There are {hotspots.Count} hotspots for {images.Count} frame(s).", nameof(options));

        // An entry of 256 rows or fewer is checked once, at its first row: a token cancelled after that still stops
        // the encode before a byte is written.
        cancellationToken.ThrowIfCancellationRequested();

        var directory = new byte[HeaderBytes + (EntryBytes * images.Count)];
        BinaryPrimitives.WriteUInt16LittleEndian(directory.AsSpan(2), (ushort)(cursor ? 2 : 1));
        BinaryPrimitives.WriteUInt16LittleEndian(directory.AsSpan(4), (ushort)images.Count);
        uint offset = (uint)directory.Length;
        for (int i = 0; i < images.Count; i++)
        {
            Written image = images[i];
            Span<byte> entry = directory.AsSpan(HeaderBytes + (i * EntryBytes), EntryBytes);
            // A side of 256 is stored as 0, and so is the colour count of an image of 8 bits or more.
            entry[0] = (byte)image.Width;
            entry[1] = (byte)image.Height;
            entry[2] = (byte)(image.Bits < 8 ? 1 << image.Bits : 0);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], (ushort)(cursor ? image.Hotspot.X : 1));
            BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], (ushort)(cursor ? image.Hotspot.Y : image.Bits));
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], (uint)image.Payload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], offset);
            offset += (uint)image.Payload.Length;
        }
        output.Write(directory);
        foreach (Written image in images)
            output.Write(image.Payload);
    }

    private static int BitCount(IconDepth depth) =>
        depth switch
        {
            IconDepth.Indexed1 => 1,
            IconDepth.Indexed4 => 4,
            IconDepth.Indexed8 => 8,
            IconDepth.Rgb24 => 24,
            _ => 32,
        };

    private static byte[] PngPayload(PixelBuffer buffer, CancellationToken cancellationToken)
    {
        using var png = new MemoryStream();
        PngPayloads.Encode(new[] { new EncodeFrame(buffer) }, png, PngDefaults, cancellationToken);
        return png.ToArray();
    }

    // The 40-byte header, a full palette at 8 bits or fewer, the colour rows and the mask rows, both bottom-up and
    // padded to four bytes. An indexed depth takes its palette from the colours alone, and every depth below 32 bits
    // hides a pixel of alpha under 128 with its mask bit; at 32 bits the alpha is stored and the mask repeats alpha 0.
    private static byte[] BitmapPayload(
        PixelBuffer buffer,
        int bits,
        IcoEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        int width = buffer.Width;
        int height = buffer.Height;
        int red = buffer.Format == PixelFormat.Rgba8 ? 0 : 2;
        int blue = 2 - red;
        PaletteResult? reduced =
            bits <= 8 ? BmpEncoder.Reduce(buffer, 1 << bits, options.Quantizer, options.Dither, cancellationToken) : null;
        int stride = ((width * bits) + 31) / 32 * 4;
        int maskStride = (width + 31) / 32 * 4;
        int colourOffset = BitmapHeaderBytes + (reduced is null ? 0 : 4 << bits);
        int maskOffset = colourOffset + (stride * height);
        var payload = new byte[maskOffset + (maskStride * height)];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, BitmapHeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), 2 * height);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(14), (ushort)bits);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20), (uint)(payload.Length - colourOffset));
        for (int i = 0; reduced is not null && i < reduced.Count; i++)
        {
            Span<byte> stored = payload.AsSpan(BitmapHeaderBytes + (i * 4), 4);
            stored[0] = reduced.Palette[(i * 3) + 2];
            stored[1] = reduced.Palette[(i * 3) + 1];
            stored[2] = reduced.Palette[i * 3];
        }

        for (int fileRow = 0; fileRow < height; fileRow++)
        {
            if (fileRow % BandRows == 0)
                CodecCheckpoints.Check(CodecCheckpoints.IcoEncodeBand, fileRow, cancellationToken);
            int y = height - 1 - fileRow;
            ReadOnlySpan<byte> row = buffer.GetRow(0, y);
            ReadOnlySpan<byte> indices = reduced is null ? default : reduced.Indices.AsSpan(y * width, width);
            Span<byte> colour = payload.AsSpan(colourOffset + (fileRow * stride), stride);
            Span<byte> mask = payload.AsSpan(maskOffset + (fileRow * maskStride), maskStride);
            for (int x = 0; x < width; x++)
            {
                ReadOnlySpan<byte> pixel = row.Slice(x * 4, 4);
                byte alpha = pixel[3];
                switch (bits)
                {
                    case 32:
                        colour[x * 4] = pixel[blue];
                        colour[(x * 4) + 1] = pixel[1];
                        colour[(x * 4) + 2] = pixel[red];
                        colour[(x * 4) + 3] = alpha;
                        break;
                    case 24:
                        colour[x * 3] = pixel[blue];
                        colour[(x * 3) + 1] = pixel[1];
                        colour[(x * 3) + 2] = pixel[red];
                        break;
                    case 8:
                        colour[x] = indices[x];
                        break;
                    default:
                        // The first pixel of a byte takes its top bits.
                        colour[x * bits / 8] |= (byte)(indices[x] << (8 - bits - (x * bits % 8)));
                        break;
                }
                if (bits == 32 ? alpha == 0 : alpha < 128)
                    mask[x >> 3] |= (byte)(0x80 >> (x & 7));
            }
        }
        return payload;
    }

    // Decode delivers only the requested frame, the one frame the decoder begins.
    private sealed class OneFrameSink(IPixelSink sink) : IFrameSink
    {
        public IPixelSink BeginFrame(int index, TimeSpan delay) => sink;
    }

    // Hands on the part of a frame's rows that the extent holds, under a header that names the extent.
    private sealed class ExtentSink(IPixelSink inner, RectI extent) : IPixelSink
    {
        public void Begin(ImageHeader header) => inner.Begin(header with { Extent = extent });

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            int first = Math.Max(y, extent.Y);
            int end = Math.Min(y + rowCount, extent.Bottom);
            if (end <= first)
                return;
            int length = ((end - first - 1) * stride) + (extent.Width * 4);
            inner.WriteRows(
                plane,
                first - extent.Y,
                end - first,
                rows.Slice(((first - y) * stride) + (extent.X * 4), length),
                stride
            );
        }
    }

    private static int BestFirst(IconEntry a, int indexA, IconEntry b, int indexB)
    {
        int order = ((long)b.Width * b.Height).CompareTo((long)a.Width * a.Height);
        if (order == 0)
            order = b.BitsPerPixel.CompareTo(a.BitsPerPixel);
        return order != 0 ? order : indexA.CompareTo(indexB);
    }

    // One directory entry: a kept image has Frame 0 until the frames are ordered. keptBytes is the sum of the kept
    // entries' lengths so far.
    private static IconImage Walk(
        IByteSource source,
        int index,
        ReadOnlySpan<byte> entry,
        bool cursor,
        DecodeLimits limits,
        ref long keptBytes,
        List<DecodeWarning> warnings
    )
    {
        // A cursor's directory holds its hotspot where an icon's holds the planes and the bit count.
        int bitCountOrHotspotY = U16(entry, 6);
        PointI hotspot = cursor ? new PointI(U16(entry, 4), bitCountOrHotspotY) : default;
        uint declared = U32(entry, 8);
        uint offset = U32(entry, 12);
        using var range = new SliceSource(source, offset, declared);
        long end = Math.Min(offset, source.Length) + range.Length;

        // 33 bytes answer a PNG; a bitmap header needs the seven after them.
        Span<byte> head = stackalloc byte[BitmapHeaderBytes];
        int held = range.ReadAt(0, head[..PngHeadBytes]);
        bool png = head[..held].StartsWith(PngSignature);
        if (!png && held == PngHeadBytes)
            held += range.ReadAt(PngHeadBytes, head[PngHeadBytes..]);
        head = head[..held];

        int width = 0;
        int height = 0;
        int bits = 0;
        int sampleBits = 0;
        int colors = 0;
        string? code = null;
        string problem = "";
        if (png)
        {
            if (offset + (long)declared > source.Length)
                (code, problem) = (TruncatedCode, "its PNG image ends before its declared length");
            else if (!TryReadPngHead(head, out width, out height, out bits, out sampleBits))
                (code, problem) = (CorruptEntryCode, "its PNG image has no usable IHDR chunk");
        }
        else if (held >= 4 && U32(head, 0) == BitmapHeaderBytes)
        {
            if (held < BitmapHeaderBytes)
                (code, problem) = (TruncatedCode, "its data ends inside its bitmap header");
            else if (!TryReadBitmapHeader(head, out width, out height, out bits, out colors))
                (code, problem) = (CorruptEntryCode, "its bitmap header is not one an icon can hold");
            else if (BitmapHeaderBytes + (4L * colors) > range.Length)
                (code, problem) = (TruncatedCode, "its data ends inside its palette");
            sampleBits =
                bits <= 8 ? bits
                : bits == 16 ? 5
                : 8;
        }
        else if (held < 4 || (held < PngSignature.Length && PngSignature.StartsWith(head)))
        {
            (code, problem) = (TruncatedCode, "its data ends before its header");
        }
        else
        {
            (code, problem) = (CorruptEntryCode, "it holds neither a PNG image nor a 40-byte bitmap header");
        }

        if (code is null && keptBytes + range.Length > source.Length)
            (code, problem) = (CorruptEntryCode, "its bytes would take the kept entries past the length of the file");

        if (code is not null)
        {
            // The damage of a truncated entry is where its bytes stop; of a corrupt one, where they start.
            long at = code == TruncatedCode ? end : offset;
            warnings.Add(new DecodeWarning(code, $"entry {index} is dropped: {problem}, at byte {at}"));
            int listedBits = cursor ? 0 : bitCountOrHotspotY;
            return new IconImage(
                new IconEntry(DirectorySize(entry[0]), DirectorySize(entry[1]), listedBits, png, hotspot, -1),
                offset,
                range.Length,
                0,
                0
            );
        }

        limits.CheckImage(width, height);
        keptBytes += range.Length;
        if (!png && EndsInsidePixels(width, height, bits, colors, range.Length))
            warnings.Add(new DecodeWarning(TruncatedCode, $"entry {index} ends inside its pixel data at byte {end}"));
        return new IconImage(new IconEntry(width, height, bits, png, hotspot, 0), offset, range.Length, sampleBits, colors);
    }

    private static int DirectorySize(byte stored) => stored == 0 ? 256 : stored;

    // The signature and the IHDR chunk, whose CRC is not checked here: PngCodec checks it when it decodes the image.
    private static bool TryReadPngHead(ReadOnlySpan<byte> head, out int width, out int height, out int bits, out int sampleBits)
    {
        width = height = bits = sampleBits = 0;
        if (
            head.Length < PngHeadBytes
            || BinaryPrimitives.ReadUInt32BigEndian(head[8..]) != 13
            || !head.Slice(12, 4).SequenceEqual("IHDR"u8)
        )
            return false;
        uint storedWidth = BinaryPrimitives.ReadUInt32BigEndian(head[16..]);
        uint storedHeight = BinaryPrimitives.ReadUInt32BigEndian(head[20..]);
        int depth = head[24];
        int channels = head[25] switch
        {
            0 or 3 => 1,
            4 => 2,
            2 => 3,
            6 => 4,
            _ => 0,
        };
        if (storedWidth is 0 or > int.MaxValue || storedHeight is 0 or > int.MaxValue)
            return false;
        if (channels == 0 || depth is not (1 or 2 or 4 or 8 or 16))
            return false;
        (width, height, bits, sampleBits) = ((int)storedWidth, (int)storedHeight, depth * channels, depth);
        return true;
    }

    // An icon's bitmap is uncompressed, of one plane, bottom-up, and holds at least one colour row and one mask row.
    // The palette of an image of 8 bits or fewer has the header's colour count, or all 2^bits entries when that is 0
    // or more than they are; a deeper image has none.
    private static bool TryReadBitmapHeader(ReadOnlySpan<byte> head, out int width, out int height, out int bits, out int colors)
    {
        width = BinaryPrimitives.ReadInt32LittleEndian(head[4..]);
        int storedHeight = BinaryPrimitives.ReadInt32LittleEndian(head[8..]);
        int planes = U16(head, 12);
        bits = U16(head, 14);
        uint compression = U32(head, 16);
        uint colorsUsed = U32(head, 32);
        height = storedHeight / 2;
        colors = 0;
        if (width <= 0 || storedHeight < 2 || planes != 1 || compression != 0)
            return false;
        if (bits is not (1 or 2 or 4 or 8 or 16 or 24 or 32))
            return false;
        if (bits <= 8)
            colors = colorsUsed == 0 || colorsUsed > 1u << bits ? 1 << bits : (int)colorsUsed;
        return true;
    }

    // Whether a bitmap's byte range ends before its last pixel does. Colour rows and mask rows are padded to four
    // bytes, and the last mask row needs no padding. 128 bits: under lifted limits the rows pass 63.
    private static bool EndsInsidePixels(int width, int height, int bits, int colors, long held)
    {
        long colourStride = (((long)width * bits) + 31) / 32 * 4;
        long maskStride = ((long)width + 31) / 32 * 4;
        long lastMaskRow = ((long)width + 7) / 8;
        Int128 needed = BitmapHeaderBytes + (4L * colors) + lastMaskRow;
        needed += ((Int128)colourStride * height) + ((Int128)maskStride * (height - 1));
        return needed > held;
    }

    private static int U16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);

    private static uint U32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
}
