using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Gif;

// One image of the walk: where its descriptor is, its region and flags, the graphic control state it took, and where
// its LZW data starts. TransparentIndex is -1 without the transparency flag; CutOff marks the frame whose data
// sub-blocks the input cuts. MinimumCodeSize and FirstSubBlockOffset would be -1 for an input ending before the code
// size byte, but Decision 7 (m) makes such an image no frame, so the walk always records both.
internal sealed record GifFrameRecord(
    long DescriptorOffset,
    int X,
    int Y,
    int Width,
    int Height,
    bool Interlaced,
    byte[]? LocalTable,
    int Disposal,
    int TransparentIndex,
    int DelayCs,
    int MinimumCodeSize,
    long FirstSubBlockOffset,
    bool CutOff
);

internal sealed class GifFile
{
    public required int CanvasWidth { get; init; }
    public required int CanvasHeight { get; init; }
    public required int ScreenWidth { get; init; }
    public required int ScreenHeight { get; init; }

    // RGB triples, at most 768 bytes.
    public required byte[]? GlobalTable { get; init; }
    public required int BackgroundIndex { get; init; }
    public required IReadOnlyList<GifFrameRecord> Frames { get; init; }

    // Plays, 0 forever (Decision 8).
    public required int LoopCount { get; init; }
    public byte[]? Xmp { get; init; }
    public byte[]? IccProfile { get; init; }

    // Structural only: gif.truncated and gif.unknown-block.
    public required IReadOnlyList<DecodeWarning> Warnings { get; init; }
}

// Walks a GIF's blocks without decoding any LZW data: the one source of frame count, animation, canvas and structural
// warnings for Identify and every decode. Where libnsgif 1.0.0 settles a case (spec Decision 7, the record in
// tests/assets/verification/conformance/README.md), the walk follows it.
internal static class GifBlockReader
{
    internal const string TruncatedCode = "gif.truncated";
    internal const string UnknownBlockCode = "gif.unknown-block";

    private const int WindowBytes = 64 * 1024;
    private const long WalkCheckBytes = 1024 * 1024;
    private const int WalkCheckBlocks = 4096;
    private const int HeaderBytes = 6;
    private const int ScreenBytes = 7;
    private const int DescriptorBytes = 10;

    private const byte ImageSeparator = 0x2C;
    private const byte ExtensionIntroducer = 0x21;
    private const byte Trailer = 0x3B;
    private const byte GraphicControlLabel = 0xF9;
    private const byte ApplicationLabel = 0xFF;
    private const byte CommentLabel = 0xFE;
    private const byte PlainTextLabel = 0x01;

    private const int RestoreToPrevious = 3;
    private const int RestoreQuirk = 4;

    private static ReadOnlySpan<byte> Netscape => "NETSCAPE2.0"u8;
    private static ReadOnlySpan<byte> AnimExts => "ANIMEXTS1.0"u8;
    private static ReadOnlySpan<byte> XmpIdentifier => "XMP DataXMP"u8;
    private static ReadOnlySpan<byte> IccIdentifier => "ICCRGBG1012"u8;
    private const int MagicTrailerBytes = 257;
    private const int MetadataCheckBytes = 64 * 1024;

    public static GifFile Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        var input = new Input(source, cancellationToken);
        input.Check(0);

        Span<byte> head = stackalloc byte[HeaderBytes + ScreenBytes];
        if (!input.TryRead(0, head[..4]) || !head.StartsWith("GIF8"u8))
            throw new MalformedFileException("Not a GIF file: the header does not start GIF8.");
        if (!input.TryRead(0, head[..HeaderBytes]))
            throw new MalformedFileException("The GIF header is cut off.");
        // Decision 7 (i): the two version bytes are not checked, as libnsgif does not check them.
        if (!input.TryRead(HeaderBytes, head[HeaderBytes..]))
            throw new MalformedFileException("The GIF logical screen descriptor is cut off.");
        int screenWidth = BinaryPrimitives.ReadUInt16LittleEndian(head[6..]);
        int screenHeight = BinaryPrimitives.ReadUInt16LittleEndian(head[8..]);
        byte screenFlags = head[10];
        int backgroundIndex = head[11];
        limits.CheckImage(screenWidth, screenHeight);

        long pos = HeaderBytes + ScreenBytes;
        byte[]? globalTable = null;
        if ((screenFlags & 0x80) != 0)
        {
            globalTable = AllocationHook.Allocate<byte>(TableBytes(screenFlags));
            if (!input.TryRead(pos, globalTable))
                throw new MalformedFileException("The GIF global colour table is cut off.");
            pos += globalTable.Length;
        }

        // Decision 7 (c): libnsgif replaces a screen with a zero side, a side over 2048 or one of six common monitor
        // sizes by 1x1, and (d1) lets the first frame grow it.
        (int canvasWidth, int canvasHeight) = ReplacedScreen(screenWidth, screenHeight) ? (1, 1) : (screenWidth, screenHeight);

        var frames = new List<GifFrameRecord>();
        var warnings = new List<DecodeWarning>();
        int loopCount = 1;
        var metadata = new Metadata(input, limits.MaxMetadataBytes, cancellationToken);
        var pending = GraphicControl.None;
        Span<byte> descriptor = stackalloc byte[DescriptorBytes - 1];
        long blocks = 0;
        while (true)
        {
            if (++blocks % WalkCheckBlocks == 0)
                input.Check(pos);
            input.Covered(pos);
            if (!input.TryReadByte(pos, out byte introducer) || introducer == Trailer)
                break;

            if (introducer == ExtensionIntroducer)
            {
                var extension = ReadExtension(input, ref pos, ref pending, ref loopCount, metadata);
                if (extension is not null)
                {
                    warnings.Add(Truncated(input, extension));
                    break;
                }
                continue;
            }

            if (introducer != ImageSeparator)
            {
                warnings.Add(new DecodeWarning(UnknownBlockCode, $"unknown block introducer 0x{introducer:x2} at byte {pos}"));
                break;
            }

            if (frames.Count >= limits.MaxFrames)
                throw new ImageLimitExceededException($"The GIF has more than {limits.MaxFrames} frames, the limit.");
            long descriptorOffset = pos;
            int index = frames.Count;
            if (!input.TryRead(pos + 1, descriptor))
            {
                warnings.Add(Truncated(input, $"the image descriptor of frame {index}"));
                break;
            }
            int x = BinaryPrimitives.ReadUInt16LittleEndian(descriptor);
            int y = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[2..]);
            int width = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[4..]);
            int height = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[6..]);
            byte flags = descriptor[8];
            limits.CheckImage(width, height);
            pos += DescriptorBytes;

            byte[]? localTable = null;
            if ((flags & 0x80) != 0)
            {
                localTable = AllocationHook.Allocate<byte>(TableBytes(flags));
                if (!input.TryRead(pos, localTable))
                {
                    warnings.Add(Truncated(input, $"the local colour table of frame {index}"));
                    break;
                }
                pos += localTable.Length;
            }

            // Decision 7 (m): libnsgif counts an image as a frame only once three bytes follow its table (the code
            // size, the first sub-block's length and one byte of it); with fewer, the frame and its pending graphic
            // control state are dropped.
            if (input.Length - pos < 3)
            {
                warnings.Add(Truncated(input, $"the image data of frame {index}"));
                break;
            }

            if (index == 0)
            {
                canvasWidth = Math.Max(canvasWidth, x + width);
                canvasHeight = Math.Max(canvasHeight, y + height);
            }

            input.TryReadByte(pos, out byte minimumCodeSize);
            pos++;
            long firstSubBlock = pos;
            bool complete = SkipSubBlocks(input, ref pos);
            frames.Add(
                new GifFrameRecord(
                    descriptorOffset,
                    x,
                    y,
                    width,
                    height,
                    (flags & 0x40) != 0,
                    localTable,
                    pending.Disposal,
                    pending.TransparentIndex,
                    pending.DelayCs,
                    minimumCodeSize,
                    firstSubBlock,
                    !complete
                )
            );
            pending = GraphicControl.None;
            if (!complete)
            {
                warnings.Add(Truncated(input, $"the image data of frame {index}"));
                break;
            }
        }

        if (frames.Count == 0)
            throw new MalformedFileException("The GIF holds no frame.");
        limits.CheckImage(canvasWidth, canvasHeight);
        return new GifFile
        {
            CanvasWidth = canvasWidth,
            CanvasHeight = canvasHeight,
            ScreenWidth = screenWidth,
            ScreenHeight = screenHeight,
            GlobalTable = globalTable,
            BackgroundIndex = backgroundIndex,
            Frames = frames,
            LoopCount = loopCount,
            Xmp = metadata.Xmp,
            IccProfile = metadata.IccProfile,
            Warnings = warnings,
        };
    }

    private static int TableBytes(byte flags) => 3 * (2 << (flags & 7));

    private static bool ReplacedScreen(int width, int height) =>
        width == 0
        || height == 0
        || width > 2048
        || height > 2048
        || (width, height) is (640, 480) or (640, 512) or (800, 600) or (1024, 768) or (1280, 1024) or (1600, 1200);

    private static DecodeWarning Truncated(Input input, string what) =>
        new(TruncatedCode, $"the input ends at byte {input.Length} inside {what}");

    // Reads the extension at pos (its introducer) and moves pos past its block terminator. Returns null when the
    // extension is complete, otherwise what the input ends inside.
    private static string? ReadExtension(
        Input input,
        ref long pos,
        ref GraphicControl pending,
        ref int loopCount,
        Metadata metadata
    )
    {
        if (!input.TryReadByte(pos + 1, out byte label))
            return "an extension";
        long subBlocks = pos + 2;
        switch (label)
        {
            case GraphicControlLabel:
            {
                // libnsgif reads the fields at fixed offsets whatever the size byte says, then skips by it.
                Span<byte> fields = stackalloc byte[5];
                if (!input.TryRead(subBlocks, fields) || !SkipSubBlocks(input, ref subBlocks))
                    return "a graphic control extension";
                pending = pending.Merge(fields[1], BinaryPrimitives.ReadUInt16LittleEndian(fields[2..]), fields[4]);
                break;
            }
            case ApplicationLabel:
            {
                // Decision 7 (m): a loop block's count takes effect once its 17 bytes (label to count) are read,
                // even when the input ends before its terminator.
                Span<byte> loop = stackalloc byte[16];
                loop.Clear();
                input.TryRead(subBlocks, loop[..12]);
                if (
                    input.TryRead(subBlocks, loop)
                    && loop[0] == 11
                    && (loop.Slice(1, 11).SequenceEqual(Netscape) || loop.Slice(1, 11).SequenceEqual(AnimExts))
                    && loop[12] == 3
                    && loop[13] == 1
                )
                {
                    int count = BinaryPrimitives.ReadUInt16LittleEndian(loop[14..]);
                    loopCount = count == 0 ? 0 : count + 1;
                }
                bool complete =
                    loop[0] != 11 ? SkipSubBlocks(input, ref subBlocks)
                    : loop.Slice(1, 11).SequenceEqual(XmpIdentifier) ? metadata.ReadXmp(ref subBlocks)
                    : loop.Slice(1, 11).SequenceEqual(IccIdentifier) ? metadata.ReadIcc(ref subBlocks)
                    : SkipSubBlocks(input, ref subBlocks);
                if (!complete)
                    return "an application extension";
                break;
            }
            default:
                if (!SkipSubBlocks(input, ref subBlocks))
                    return label switch
                    {
                        CommentLabel => "a comment extension",
                        PlainTextLabel => "a plain text extension",
                        _ => $"an extension with label 0x{label:x2}",
                    };
                break;
        }
        pos = subBlocks;
        return null;
    }

    // Moves pos past the sub-blocks at pos and their terminator, reading only the length bytes. Returns false when the
    // input ends first, with pos at the end of the last complete sub-block.
    private static bool SkipSubBlocks(Input input, ref long pos)
    {
        while (true)
        {
            if (!input.TryReadByte(pos, out byte length))
                return false;
            if (length == 0)
            {
                pos++;
                return true;
            }
            if (pos + 1 + length > input.Length)
                return false;
            pos += 1 + length;
            input.Covered(pos);
        }
    }

    // The graphic control state the next image takes (Decision 7 (l)): every extension before it replaces delay and
    // disposal and sets, never clears, the transparent index.
    private readonly record struct GraphicControl(int Disposal, int TransparentIndex, int DelayCs)
    {
        public static GraphicControl None => new(0, -1, 0);

        public GraphicControl Merge(byte packed, int delayCs, byte transparentIndex)
        {
            int disposal = (packed >> 2) & 7;
            return new GraphicControl(
                disposal == RestoreQuirk ? RestoreToPrevious : disposal,
                (packed & 1) != 0 ? transparentIndex : TransparentIndex,
                delayCs
            );
        }
    }

    // The first XMP DataXMP and the first ICCRGBG1012 block, assembled sub-block by sub-block. Both are charged together
    // against MaxMetadataBytes before their buffer grows; a later duplicate is walked by its length bytes only, and a
    // block the input cuts keeps nothing.
    private sealed class Metadata(Input input, long maxBytes, CancellationToken cancellationToken)
    {
        private long _charged;
        private bool _xmpSeen;
        private bool _iccSeen;

        public byte[]? Xmp { get; private set; }
        public byte[]? IccProfile { get; private set; }

        // XMP (spec §3 Metadata): the raw bytes from after the identifier to the terminator, length bytes included,
        // with the magic trailer removed when it is there.
        public bool ReadXmp(ref long pos)
        {
            if (_xmpSeen)
                return SkipSubBlocks(input, ref pos);
            _xmpSeen = true;
            pos += 12;
            if (!Assemble(ref pos, keepLengths: true, out byte[] raw, out int length))
                return false;
            if (length >= MagicTrailerBytes && IsMagicTrailer(raw.AsSpan(length - MagicTrailerBytes, MagicTrailerBytes)))
                length -= MagicTrailerBytes;
            Xmp = Trimmed(raw, length);
            return true;
        }

        // ICC: the concatenation of the sub-blocks' payloads.
        public bool ReadIcc(ref long pos)
        {
            if (_iccSeen)
                return SkipSubBlocks(input, ref pos);
            _iccSeen = true;
            pos += 12;
            if (!Assemble(ref pos, keepLengths: false, out byte[] bytes, out int length))
                return false;
            IccProfile = Trimmed(bytes, length);
            return true;
        }

        // The kept bytes, through AllocationHook like the buffer they come from; within the charge, as length never
        // exceeds the bytes assembled.
        private static byte[] Trimmed(byte[] buffer, int length)
        {
            if (length == buffer.Length)
                return buffer;
            byte[] kept = AllocationHook.Allocate<byte>(length);
            buffer.AsSpan(0, length).CopyTo(kept);
            return kept;
        }

        private static bool IsMagicTrailer(ReadOnlySpan<byte> trailer)
        {
            if (trailer[0] != 1)
                return false;
            for (int i = 1; i < MagicTrailerBytes; i++)
            {
                if (trailer[i] != 256 - i)
                    return false;
            }
            return true;
        }

        private bool Assemble(ref long pos, bool keepLengths, out byte[] buffer, out int length)
        {
            buffer = [];
            length = 0;
            long nextCheck = MetadataCheckBytes;
            Span<byte> piece = stackalloc byte[256];
            while (true)
            {
                if (!input.TryReadByte(pos, out byte size))
                    return false;
                if (size == 0)
                {
                    pos++;
                    return true;
                }
                int take = size + (keepLengths ? 1 : 0);
                if (!input.TryRead(keepLengths ? pos : pos + 1, piece[..take]))
                    return false;
                if (take > maxBytes - _charged)
                    throw new ImageLimitExceededException($"The GIF's XMP and ICC metadata pass {maxBytes} bytes, the limit.");
                _charged += take;
                if (length + take > buffer.Length)
                {
                    // Never larger than this block could hold under the limit.
                    long grown = Math.Min(
                        Math.Max(length + take, Math.Max(256L, buffer.Length * 2L)),
                        length + take + (maxBytes - _charged)
                    );
                    byte[] larger = AllocationHook.Allocate<byte>(grown);
                    buffer.AsSpan(0, length).CopyTo(larger);
                    buffer = larger;
                }
                piece[..take].CopyTo(buffer.AsSpan(length));
                length += take;
                pos += 1 + size;
                input.Covered(pos);
                if (length >= nextCheck)
                {
                    GifCheckpoints.Check(GifCheckpoint.Metadata, length, cancellationToken);
                    nextCheck += MetadataCheckBytes;
                }
            }
        }
    }

    // Reads the source through one window and checks the token as the walk covers input.
    private sealed class Input(IByteSource source, CancellationToken cancellationToken)
    {
        private readonly byte[] _window = new byte[(int)Math.Min(WindowBytes, source.Length)];
        private long _start;
        private int _count;
        private long _checkedAt;

        public long Length { get; } = source.Length;

        public bool TryReadByte(long offset, out byte value)
        {
            if (offset < 0 || offset >= Length || !Fill(offset, 1))
            {
                value = 0;
                return false;
            }
            value = _window[offset - _start];
            return true;
        }

        // All or nothing: false when the input ends before the destination is full.
        public bool TryRead(long offset, Span<byte> destination)
        {
            if (offset < 0 || destination.Length > Length - offset)
                return false;
            int done = 0;
            while (done < destination.Length)
            {
                int want = Math.Min(destination.Length - done, _window.Length);
                if (!Fill(offset + done, want))
                    return false;
                _window.AsSpan((int)(offset + done - _start), want).CopyTo(destination[done..]);
                done += want;
            }
            return true;
        }

        public void Covered(long pos)
        {
            if (pos - _checkedAt >= WalkCheckBytes)
                Check(pos);
        }

        public void Check(long pos)
        {
            _checkedAt = pos;
            GifCheckpoints.Check(GifCheckpoint.Walk, pos, cancellationToken);
        }

        private bool Fill(long offset, int bytes)
        {
            if (offset >= _start && offset + bytes <= _start + _count)
                return true;
            _start = offset;
            _count = source.ReadAt(offset, _window.AsSpan(0, (int)Math.Min(_window.Length, Length - offset)));
            return bytes <= _count;
        }
    }
}
