using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.WebP;

// The WebP chunk walk (spec §3): the one source of frame count, animation, metadata and structural warnings for
// Identify and every decode. Each verdict follows the Ruling 17 record of libwebp 1.6.0
// (tools/conformance/webp_ruling17.json): a still is read as WebPDecode reads it (webp_dec.c ParseHeadersInternal),
// an animation as WebPDemux does (demux.c ParseVP8XChunks, StoreFrame, IsValidExtendedFormat). RiffReader throws
// before it yields a chunk that runs past the region's end, so the walk reads that chunk's header itself and recovers
// around it (§3, Ruling 17 (l), (n)).
internal static class WebPChunkWalker
{
    internal const string TruncatedCode = "webp.truncated";
    internal const int Vp8HeaderSize = 10;
    internal const int Vp8LHeaderSize = 5;

    internal const uint Vp8X = 0x58385056; // "VP8X"
    internal const uint Vp8 = 0x20385056; // "VP8 "
    internal const uint Vp8L = 0x4C385056; // "VP8L"
    internal const uint Alph = 0x48504C41; // "ALPH"
    internal const uint Anim = 0x4D494E41; // "ANIM"
    internal const uint Anmf = 0x464D4E41; // "ANMF"
    internal const uint Iccp = 0x50434349; // "ICCP"
    internal const uint Exif = 0x46495845; // "EXIF"
    internal const uint Xmp = 0x20504D58; // "XMP "

    private const int Vp8XSize = 10;
    private const int AnimSize = 6;
    private const int AnmfHeaderSize = 16;
    private const ulong MaxImageArea = 1UL << 32;
    private const long CheckBytes = 1 << 20;
    private const int CheckChunks = 4096;

    // ICCP, EXIF and XMP: their chunk ids and VP8X flags, at indexes 0, 1 and 2 of both arrays and of the kept chunks.
    private static readonly uint[] MetadataIds = [Iccp, Exif, Xmp];
    private static readonly byte[] MetadataFlags = [0x20, 0x08, 0x04];

    internal static WebPFile Walk(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        return new Walker(source, limits, cancellationToken).Run();
    }

    // Ruling 20: the chunk cap, four chunks a frame and 1,024 more.
    internal static int MaxEntriesFor(DecodeLimits limits) => (int)Math.Min(4L * limits.MaxFrames + 1024, int.MaxValue);

    // VP8's 10-byte frame header as VP8GetInfo checks it, chunkSize being the declared payload size. An inter frame
    // and a version above 3 are refused as unsupported (Ruling 17 (h)), every other failure as malformed.
    internal static (int Width, int Height) ReadVp8Header(ReadOnlySpan<byte> header, long chunkSize, long offset)
    {
        if (header.Length < Vp8HeaderSize)
            throw new MalformedFileException($"The VP8 frame header at byte {offset} holds {header.Length} of 10 bytes.");
        if (header[3] != 0x9d || header[4] != 0x01 || header[5] != 0x2a)
            throw new MalformedFileException($"The VP8 frame header at byte {offset} has no start code.");
        uint bits = (uint)(header[0] | (header[1] << 8) | (header[2] << 16));
        if ((bits & 1) != 0)
            throw new UnsupportedFormatException($"The VP8 frame at byte {offset} is an inter frame; WebP holds key frames.");
        if (((bits >> 1) & 7) > 3)
            throw new UnsupportedFormatException(
                $"The VP8 frame at byte {offset} has version {(bits >> 1) & 7}; 0-3 are defined."
            );
        if (((bits >> 4) & 1) == 0)
            throw new MalformedFileException($"The VP8 frame at byte {offset} is not shown.");
        if ((bits >> 5) >= chunkSize)
            throw new MalformedFileException(
                $"The VP8 frame at byte {offset} declares a {bits >> 5}-byte first partition in a {chunkSize}-byte chunk."
            );
        int width = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]) & 0x3fff;
        int height = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]) & 0x3fff;
        if (width == 0 || height == 0)
            throw new MalformedFileException($"The VP8 frame at byte {offset} is {width}x{height}.");
        return (width, height);
    }

    // VP8L's 5-byte header as VP8LGetInfo checks it; a version other than 0 is refused as unsupported (Ruling 17 (h)).
    internal static (int Width, int Height, bool HasAlpha) ReadVp8LHeader(ReadOnlySpan<byte> header, long offset)
    {
        if (header.Length < Vp8LHeaderSize)
            throw new MalformedFileException($"The VP8L header at byte {offset} holds {header.Length} of 5 bytes.");
        if (header[0] != 0x2f)
            throw new MalformedFileException($"The VP8L header at byte {offset} has signature 0x{header[0]:x2}, not 0x2f.");
        uint bits = BinaryPrimitives.ReadUInt32LittleEndian(header[1..]);
        if (bits >> 29 != 0)
            throw new UnsupportedFormatException($"The VP8L bitstream at byte {offset} has version {bits >> 29}; 0 is defined.");
        return ((int)(bits & 0x3fff) + 1, (int)((bits >> 14) & 0x3fff) + 1, ((bits >> 28) & 1) != 0);
    }

    private enum ItemKind
    {
        End,
        Chunk,
        Broken,
    }

    // A chunk met by the walk. A broken one runs past its region's end (Available holds what is there) or has a
    // header with fewer than 8 bytes (HeaderBytes), and Error is what RiffReader threw for it.
    private readonly record struct Item(
        ItemKind Kind,
        uint Id,
        long Header,
        long Size,
        long Available,
        int HeaderBytes,
        MalformedFileException? Error
    )
    {
        public long Data => Header + 8;

        public string FourCc => HeaderBytes >= 4 ? RiffReader.FourCcOf(Id) : "RIFF";
    }

    private sealed class Walker(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        private readonly List<WebPChunkListing> _chunks = [];
        private readonly List<WebPFrameRecord> _frames = [];
        private RiffReader _reader = null!;
        private long _lastCheckOffset;
        private int _chunksSinceCheck;
        private string? _cutFourCc;
        private long _cutOffset;
        private DecodeWarning? _overrunWarning;
        private int _canvasWidth;
        private int _canvasHeight;
        private int _loopCount;
        private bool _animSeen;
        private byte _vp8xFlags;
        private readonly Item?[] _metadata = new Item?[3];
        private long _metadataCharged;

        public WebPFile Run()
        {
            Span<byte> header = stackalloc byte[12];
            int read = source.ReadAt(0, header);
            if (read < 4 || !header[..4].SequenceEqual("RIFF"u8))
                throw new MalformedFileException("The input does not start with RIFF.");
            if (read < 12)
                throw new MalformedFileException($"The RIFF header is cut off at byte {read}.");
            if (!header[8..12].SequenceEqual("WEBP"u8))
                throw new MalformedFileException("The RIFF form type is not WEBP.");

            ContainerLimits containerLimits = limits.ToContainerLimits() with { MaxEntries = MaxEntriesFor(limits) };
            _reader = RiffReader.Open(source, containerLimits, cancellationToken);
            long regionEnd = Math.Min(8 + _reader.DeclaredSize, source.Length);
            bool isAnimation = false;
            using (IEnumerator<RiffChunk> chunks = _reader.Chunks().GetEnumerator())
            {
                long position = 12;
                Item first = Next(chunks, ref position, regionEnd);
                if (first.Kind == ItemKind.End)
                    throw new MalformedFileException("The RIFF chunk holds no image chunk.");
                if (first.Kind == ItemKind.Broken)
                {
                    if (!_reader.IsTruncated)
                        throw first.Error!;
                    _cutFourCc = first.FourCc;
                    _cutOffset = first.Header;
                    if (first.Id is not (Vp8 or Vp8L) || first.HeaderBytes < 8)
                        throw new MalformedFileException($"The input ends at byte {source.Length} inside {first.FourCc}.");
                    TakeStillImage(first, alpha: null, extended: false);
                }
                else if (first.Id == Vp8X)
                {
                    isAnimation = ReadVp8X(first);
                    if (isAnimation)
                        WalkAnimation(chunks, ref position, regionEnd);
                    else
                        WalkStill(chunks, ref position, regionEnd, extended: true);
                }
                else if (first.Id is Vp8 or Vp8L)
                {
                    TakeStillImage(first, alpha: null, extended: false);
                    WalkStill(chunks, ref position, regionEnd, extended: false);
                }
                else
                    throw new MalformedFileException($"The first chunk is '{first.FourCc}', not VP8X, VP8 or VP8L.");
            }

            if (_frames.Count == 0)
                throw new MalformedFileException(
                    _reader.IsTruncated
                        ? $"The input ends at byte {source.Length} inside {_cutFourCc ?? "RIFF"}, before any frame's bitstream."
                        : "The RIFF chunk holds no image chunk."
                );

            byte[]? icc = ReadMetadata(0);
            byte[]? exif = ReadMetadata(1);
            byte[]? xmp = ReadMetadata(2);

            List<DecodeWarning> warnings = [];
            if (_reader.IsTruncated)
                warnings.Add(
                    new(
                        TruncatedCode,
                        $"the input ends at byte {source.Length} inside {_cutFourCc ?? "RIFF"} at byte {_cutOffset}"
                    )
                );
            else if (_overrunWarning is not null)
                warnings.Add(_overrunWarning);

            return new WebPFile
            {
                CanvasWidth = _canvasWidth,
                CanvasHeight = _canvasHeight,
                IsAnimation = isAnimation,
                LoopCount = _loopCount,
                Frames = _frames,
                Icc = icc,
                Exif = exif,
                Xmp = xmp,
                Orientation = exif is null ? 1 : ExifOrientation.Read(exif),
                Warnings = warnings,
                Chunks = _chunks,
            };
        }

        // VP8X: a still needs exactly 10 bytes (ParseVP8X of webp_dec.c), an animation at least 10 (the demuxer's).
        private bool ReadVp8X(Item item)
        {
            if (item.Size < Vp8XSize)
                throw new MalformedFileException($"The VP8X chunk at byte {item.Header} holds {item.Size} of 10 bytes.");
            Span<byte> payload = stackalloc byte[Vp8XSize];
            Read(item.Data, payload);
            _vp8xFlags = payload[0];
            bool isAnimation = (payload[0] & 0x02) != 0;
            if (!isAnimation && item.Size != Vp8XSize)
                throw new MalformedFileException($"The VP8X chunk at byte {item.Header} declares {item.Size} bytes, not 10.");
            _canvasWidth = ReadUInt24(payload[4..]) + 1;
            _canvasHeight = ReadUInt24(payload[7..]) + 1;
            if ((ulong)_canvasWidth * (ulong)_canvasHeight >= MaxImageArea)
                throw new MalformedFileException($"The VP8X canvas {_canvasWidth}x{_canvasHeight} has 2^32 pixels or more.");
            limits.CheckImage(_canvasWidth, _canvasHeight);
            return isAnimation;
        }

        // After a still's VP8X (or its simple-format image): optional chunks, the last ALPH before the image, the image,
        // then anything (Ruling 17 (c)); a chunk overrunning a complete file after the image ends the walk (Ruling 17 (n)).
        private void WalkStill(IEnumerator<RiffChunk> chunks, ref long position, long regionEnd, bool extended)
        {
            Item? alpha = null;
            while (true)
            {
                Item item = Next(chunks, ref position, regionEnd);
                if (item.Kind == ItemKind.End)
                    return;
                if (item.Kind == ItemKind.Broken)
                {
                    if (_reader.IsTruncated)
                    {
                        _cutFourCc = item.FourCc;
                        _cutOffset = item.Header;
                        if (_frames.Count == 0 && item.Id is Vp8 or Vp8L && item.HeaderBytes == 8)
                            TakeStillImage(item, alpha, extended);
                        return;
                    }

                    if (_frames.Count == 0)
                        throw item.Error!;
                    return;
                }

                NoteMetadata(item);
                if (_frames.Count > 0)
                    continue;
                if (item.Id == Alph)
                    alpha = item;
                else if (item.Id is Vp8 or Vp8L)
                    TakeStillImage(item, alpha, extended);
            }
        }

        private void TakeStillImage(Item image, Item? alpha, bool extended)
        {
            bool lossless = image.Id == Vp8L;
            CheckLength(image);
            if (alpha is { } a && !lossless)
                CheckLength(a);
            (int width, int height) = ReadBitstreamHeader(image);
            if (extended && (width != _canvasWidth || height != _canvasHeight))
                throw new MalformedFileException(
                    $"The VP8X canvas is {_canvasWidth}x{_canvasHeight}; the image at byte {image.Header} is {width}x{height}."
                );
            if (!extended)
            {
                limits.CheckImage(width, height);
                _canvasWidth = width;
                _canvasHeight = height;
            }

            // An ALPH beside VP8L is ignored: VP8L carries its own alpha (Ruling 17 (g)).
            bool useAlpha = alpha is not null && !lossless;
            _frames.Add(
                new WebPFrameRecord(
                    AnmfOffset: -1,
                    X: 0,
                    Y: 0,
                    width,
                    height,
                    DurationMs: 0,
                    Blend: false,
                    DisposeToBackground: false,
                    AlphaOffset: useAlpha ? alpha!.Value.Data : -1,
                    AlphaSize: useAlpha ? (int)alpha!.Value.Size : 0,
                    ImageOffset: image.Data,
                    ImageSize: (int)image.Available,
                    lossless,
                    CutOff: image.Available < image.Size
                )
            );
        }

        // An animation's chunks as WebPDemux parses them: ANIM before every ANMF, no image chunk outside an ANMF.
        private void WalkAnimation(IEnumerator<RiffChunk> chunks, ref long position, long regionEnd)
        {
            while (true)
            {
                Item item = Next(chunks, ref position, regionEnd);
                if (item.Kind == ItemKind.End)
                    return;
                if (item.Kind == ItemKind.Broken)
                {
                    if (_reader.IsTruncated)
                    {
                        _cutFourCc = item.FourCc;
                        _cutOffset = item.Header;
                        if (item.Id == Anmf && item.HeaderBytes == 8)
                        {
                            if (!_animSeen)
                                throw new MalformedFileException($"The ANMF chunk at byte {item.Header} precedes ANIM.");
                            ReadFrame(item);
                        }

                        return;
                    }

                    // A complete file whose last chunks overrun it (Ruling 17 (n)): an overrunning ANMF is read as a cut
                    // frame, which does not exist; anything else is dropped.
                    if (_frames.Count == 0)
                        throw item.Error!;
                    if (item.Id == Anmf && item.HeaderBytes == 8)
                        _overrunWarning = new(
                            TruncatedCode,
                            $"the input ends at byte {regionEnd} inside ANMF at byte {item.Header}"
                        );
                    return;
                }

                switch (item.Id)
                {
                    case Anim when !_animSeen:
                        if (item.Size < AnimSize)
                            throw new MalformedFileException(
                                $"The ANIM chunk at byte {item.Header} holds {item.Size} of 6 bytes."
                            );
                        _loopCount = ReadLoopCount(item);
                        _animSeen = true;
                        break;
                    case Anmf:
                        if (!_animSeen)
                            throw new MalformedFileException($"The ANMF chunk at byte {item.Header} precedes ANIM.");
                        ReadFrame(item);
                        break;
                    case Alph or Vp8 or Vp8L:
                        throw new MalformedFileException(
                            $"The '{item.FourCc}' chunk at byte {item.Header} lies outside an ANMF in an animation."
                        );
                    case Vp8X:
                        throw new MalformedFileException($"A second VP8X chunk is at byte {item.Header}.");
                    default:
                        NoteMetadata(item);
                        break;
                }
            }
        }

        // ICCP, EXIF and XMP as WebPDemux stores them (demux.c ParseVP8XChunks): only under their VP8X flag, so never
        // in a simple-format file, only a complete chunk, and the first of each kind (Ruling 17 (d), (i)). Each is
        // charged its declared size against MaxMetadataBytes when met, and read only once the walk is done, so no
        // metadata buffer exists when the walk refuses the file (§4).
        private void NoteMetadata(Item item)
        {
            int kind = Array.IndexOf(MetadataIds, item.Id);
            if (kind < 0 || (_vp8xFlags & MetadataFlags[kind]) == 0 || _metadata[kind] is not null)
                return;
            if (item.Size > limits.MaxMetadataBytes - _metadataCharged)
                throw new ImageLimitExceededException(
                    $"The '{item.FourCc}' chunk at byte {item.Header} brings the file's metadata to {_metadataCharged + item.Size} bytes; the limit is {limits.MaxMetadataBytes}."
                );
            _metadataCharged += item.Size;
            _metadata[kind] = item;
        }

        // Row (j): an EXIF payload starting "Exif\0\0" is reported from its TIFF byte-order mark, and an
        // empty chunk as none.
        private byte[]? ReadMetadata(int kind)
        {
            if (_metadata[kind] is not { } item)
                return null;
            long skip = 0;
            if (item.Id == Exif && item.Size >= 6)
            {
                Span<byte> prefix = stackalloc byte[6];
                Read(item.Data, prefix);
                if (prefix.SequenceEqual("Exif\0\0"u8))
                    skip = 6;
            }

            return item.Size == skip ? null : _reader.ReadData(new RiffChunk(item.Id, item.Data + skip, item.Size - skip));
        }

        private int ReadLoopCount(Item anim)
        {
            Span<byte> payload = stackalloc byte[AnimSize];
            Read(anim.Data, payload);
            return BinaryPrimitives.ReadUInt16LittleEndian(payload[4..]);
        }

        // One ANMF (Ruling 17 (c), (o)): its 16-byte header, then ALPH and VP8 or VP8L; an unknown chunk is skipped only
        // after the bitstream, an ANMF with no bitstream adds no frame, and the bitstream's size wins over the ANMF's.
        // A cut ANMF keeps frame 0 when the cut falls inside its image data; a later cut frame does not exist (§3).
        private void ReadFrame(Item anmf)
        {
            bool cut = anmf.Available < anmf.Size;
            if (!cut && anmf.Size < AnmfHeaderSize)
                throw new MalformedFileException($"The ANMF chunk at byte {anmf.Header} holds {anmf.Size} of 16 bytes.");
            if (anmf.Available < AnmfHeaderSize)
            {
                CutBeforeBitstream(anmf, "ANMF");
                return;
            }

            Span<byte> header = stackalloc byte[AnmfHeaderSize];
            Read(anmf.Data, header);
            int x = 2 * ReadUInt24(header);
            int y = 2 * ReadUInt24(header[3..]);
            long declaredWidth = ReadUInt24(header[6..]) + 1L;
            long declaredHeight = ReadUInt24(header[9..]) + 1L;
            if ((ulong)(declaredWidth * declaredHeight) >= MaxImageArea && (!cut || _frames.Count == 0))
                throw new MalformedFileException($"The ANMF chunk at byte {anmf.Header} declares 2^32 pixels or more.");
            int duration = ReadUInt24(header[12..]);
            byte flags = header[15];

            long subStart = anmf.Data + AnmfHeaderSize;
            long subEnd = anmf.Data + anmf.Available;
            Item? alpha = null;
            Item? image = null;
            Item? cutSub = null;
            bool interrupted = false;
            // A later frame the input cuts does not exist (§3), so its ANMF is read only to find where the input ends.
            bool strict = !cut || _frames.Count == 0;
            using (IEnumerator<RiffChunk> subs = _reader.ChunksIn(subStart, subEnd - subStart).GetEnumerator())
            {
                long position = subStart;
                while (true)
                {
                    Item sub = Next(subs, ref position, subEnd);
                    if (sub.Kind == ItemKind.End)
                        break;
                    if (sub.Kind == ItemKind.Broken)
                    {
                        if (!cut)
                            throw sub.Error!;
                        cutSub = sub;
                        _cutFourCc = sub.HeaderBytes >= 4 ? sub.FourCc : "ANMF";
                        _cutOffset = sub.HeaderBytes >= 4 ? sub.Header : anmf.Header;
                        break;
                    }

                    if (!strict)
                        continue;

                    if (image is null)
                    {
                        if (sub.Id is Alph or Vp8 or Vp8L && interrupted)
                            throw new MalformedFileException(
                                $"An unknown chunk precedes the '{sub.FourCc}' chunk at byte {sub.Header} in the ANMF at byte {anmf.Header}."
                            );
                        if (sub.Id == Alph && alpha is not null)
                            throw new MalformedFileException($"A second ALPH chunk is at byte {sub.Header}.");
                        if (sub.Id == Vp8L && alpha is not null)
                            throw new MalformedFileException($"An ALPH chunk precedes the VP8L chunk at byte {sub.Header}.");
                        if (sub.Id is Vp8X or Anmf)
                            throw new MalformedFileException($"A '{sub.FourCc}' chunk is at byte {sub.Header} inside an ANMF.");
                        if (sub.Id == Alph)
                            alpha = sub;
                        else if (sub.Id is Vp8 or Vp8L)
                            image = sub;
                        else
                            interrupted = true;
                    }
                    else if (sub.Id is Alph or Vp8 or Vp8L or Vp8X or Anmf)
                        throw new MalformedFileException(
                            $"A '{sub.FourCc}' chunk follows the bitstream at byte {sub.Header} in the ANMF at byte {anmf.Header}."
                        );
                }
            }

            if (cut && cutSub is { } broken && broken.Id is Vp8 or Vp8L && broken.HeaderBytes == 8 && image is null)
            {
                if (interrupted)
                    throw new MalformedFileException(
                        $"An unknown chunk precedes the '{broken.FourCc}' chunk at byte {broken.Header} in the ANMF at byte {anmf.Header}."
                    );
                image = broken;
            }

            if (cut && _cutFourCc is null)
                _cutFourCc = "ANMF";
            if (!strict)
                return;

            if (image is not { } bitstream)
            {
                if (cut)
                    CutBeforeBitstream(anmf, _cutFourCc!);
                else if (alpha is not null)
                    throw new MalformedFileException($"The ANMF chunk at byte {anmf.Header} holds ALPH but no bitstream.");
                return;
            }

            bool imageCut = bitstream.Available < bitstream.Size;
            int headerSize = bitstream.Id == Vp8L ? Vp8LHeaderSize : Vp8HeaderSize;
            if (imageCut && bitstream.Available < headerSize)
            {
                CutBeforeBitstream(anmf, bitstream.FourCc);
                return;
            }

            CheckLength(bitstream);
            if (alpha is { } alphaChunk)
                CheckLength(alphaChunk);
            (int width, int height) = ReadBitstreamHeader(bitstream);
            AddFrame(
                new WebPFrameRecord(
                    anmf.Header,
                    x,
                    y,
                    width,
                    height,
                    duration,
                    Blend: (flags & 2) == 0,
                    DisposeToBackground: (flags & 1) != 0,
                    AlphaOffset: alpha?.Data ?? -1,
                    AlphaSize: alpha is { } a ? (int)a.Size : 0,
                    bitstream.Data,
                    (int)bitstream.Available,
                    bitstream.Id == Vp8L,
                    CutOff: imageCut
                )
            );
        }

        // The input ends in a frame before its bitstream header is complete: frame 0 cannot be read, a later frame
        // does not exist (§3 Errors).
        private void CutBeforeBitstream(Item anmf, string fourCc)
        {
            if (_frames.Count == 0)
                throw new MalformedFileException(
                    $"The input ends at byte {source.Length} inside {fourCc}, before frame 0's bitstream header (ANMF at byte {anmf.Header})."
                );
        }

        private void AddFrame(WebPFrameRecord frame)
        {
            if (_frames.Count >= limits.MaxFrames)
                throw new ImageLimitExceededException(
                    $"The ANMF chunk at byte {frame.AnmfOffset} would be frame {_frames.Count + 1}; the limit is {limits.MaxFrames}."
                );
            if ((long)frame.X + frame.Width > _canvasWidth || (long)frame.Y + frame.Height > _canvasHeight)
                throw new MalformedFileException(
                    $"Frame {_frames.Count} ({frame.X},{frame.Y} {frame.Width}x{frame.Height}) passes the {_canvasWidth}x{_canvasHeight} canvas."
                );
            limits.CheckImage(frame.Width, frame.Height);
            _frames.Add(frame);
        }

        // A frame's bitstream and alpha are read into one buffer each, so a chunk past Array.MaxLength cannot be (§4).
        private static void CheckLength(Item chunk)
        {
            if (chunk.Available > Array.MaxLength)
                throw new ImageLimitExceededException(
                    $"The '{chunk.FourCc}' chunk at byte {chunk.Header} holds {chunk.Available} bytes, more than one buffer can hold."
                );
        }

        // The bitstream header that sizes a frame; a complete chunk shorter than it is malformed, as is a cut one.
        private (int Width, int Height) ReadBitstreamHeader(Item image)
        {
            int size = image.Id == Vp8L ? Vp8LHeaderSize : Vp8HeaderSize;
            if (image.Available < size)
            {
                if (image.Available < image.Size)
                    throw new MalformedFileException(
                        $"The input ends at byte {source.Length} inside {image.FourCc}, before its bitstream header."
                    );
                throw new MalformedFileException(
                    $"The '{image.FourCc}' chunk at byte {image.Header} holds {image.Size} bytes, under its {size}-byte header."
                );
            }

            Span<byte> header = stackalloc byte[Vp8HeaderSize];
            Read(image.Data, header[..size]);
            if (image.Id == Vp8L)
            {
                (int w, int h, _) = ReadVp8LHeader(header[..size], image.Data);
                return (w, h);
            }

            return ReadVp8Header(header, image.Size, image.Data);
        }

        // The next chunk of a list, or the broken chunk RiffReader threw at, read from its header at position.
        private Item Next(IEnumerator<RiffChunk> chunks, ref long position, long regionEnd)
        {
            try
            {
                if (!chunks.MoveNext())
                    return new Item(ItemKind.End, 0, position, 0, 0, 0, null);
            }
            catch (MalformedFileException error)
            {
                return Broken(position, regionEnd, error);
            }

            RiffChunk chunk = chunks.Current;
            long header = chunk.DataOffset - 8;
            _chunks.Add(new WebPChunkListing(chunk.FourCc, header, chunk.Size));
            position = chunk.DataOffset + chunk.Size + (chunk.Size & 1);
            Count(position);
            return new Item(ItemKind.Chunk, chunk.Id, header, chunk.Size, chunk.Size, 8, null);
        }

        private Item Broken(long position, long regionEnd, MalformedFileException error)
        {
            Span<byte> header = stackalloc byte[8];
            int bytes = (int)Math.Clamp(regionEnd - position, 0, 8);
            int read = source.ReadAt(position, header[..bytes]);
            uint id = read >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(header) : 0;
            if (read < 8)
                return new Item(ItemKind.Broken, id, position, -1, 0, read, error);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            long available = Math.Clamp(regionEnd - (position + 8), 0, size);
            _chunks.Add(new WebPChunkListing(RiffReader.FourCcOf(id), position, size));
            return new Item(ItemKind.Broken, id, position, size, available, 8, error);
        }

        // Spec §4: a check whenever 1 MiB of input has been covered since the last one, and at least every 4,096 chunks.
        private void Count(long offset)
        {
            _chunksSinceCheck++;
            if (_chunksSinceCheck < CheckChunks && offset - _lastCheckOffset < CheckBytes)
                return;
            _chunksSinceCheck = 0;
            _lastCheckOffset = offset;
            WebPCheckpoints.Check(WebPCheckpoint.Walk, offset, cancellationToken);
        }

        private void Read(long offset, Span<byte> destination)
        {
            if (source.ReadAt(offset, destination) != destination.Length)
                throw new MalformedFileException($"The input ends at byte {source.Length}, inside the chunk data at {offset}.");
        }

        private static int ReadUInt24(ReadOnlySpan<byte> bytes) => bytes[0] | (bytes[1] << 8) | (bytes[2] << 16);
    }
}
