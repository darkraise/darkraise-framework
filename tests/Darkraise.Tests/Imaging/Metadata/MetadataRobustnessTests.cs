using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// Untrusted input (A18-A21): damaged files fail only as FileFormatException subclasses within time and memory, caps
// act before allocation, cancellation is observed, and reads stay out of image data.
public sealed class MetadataRobustnessTests
{
    private static readonly Lazy<MetadataCorpus> Corpus = new(MetadataCorpus.Load);

    // The smallest well-formed file of each container, all under 8 KiB but CR3's and RAF's trimmed raws.
    private static readonly string[] Small =
    [
        "cases/iptc-only.jpg",
        "cases/png-cicp.png",
        "cases/dng-original-raw.dng",
        "cases/heic-irot-disagree.heic",
        "cases/jxl-bare-lossless.jxl",
    ];

    private static readonly string[] Larger =
    [
        "cases/jpeg-full.jpg",
        "cases/png-full.png",
        "cases/tiff-full.tif",
        "cases/webp-full.webp",
        "cases/gif-xmp.gif",
        "cases/avif-full.avif",
        "cases/raf-trimmed.raf",
    ];

    private static readonly HashSet<string> FatalCaps = new(StringComparer.Ordinal)
    {
        "MaxIfds",
        "MaxTotalBytes",
        "MaxNestingDepth",
        "MaxBoxes",
        "MaxItems",
    };

    [Fact]
    public void Truncations_and_corruptions()
    {
        foreach (string file in Small)
        {
            byte[] data = Load(file);
            Assert.True(data.Length <= 8192, $"{file} is over 8 KiB");
            for (int length = 0; length < data.Length; length++)
                Survive(file, data.AsMemory(0, length));
            byte[] damaged = (byte[])data.Clone();
            for (int at = 0; at < data.Length; at++)
            {
                damaged[at] ^= 0x5A;
                Survive($"{file} with byte {at} changed", damaged);
                damaged[at] = data[at];
            }
        }

        foreach (string file in Larger)
        {
            byte[] data = Load(file);
            Assert.True(data.Length <= 65536, $"{file} is over 64 KiB");
            int step = Math.Max(2, data.Length / 64 & ~1);
            for (int length = 0; length < data.Length; length += step)
                Survive(file, data.AsMemory(0, length));
        }
    }

    public static IEnumerable<TheoryDataRow<string>> LimitCases() =>
        Corpus
            .Value.Cases.Where(c => c.Id.StartsWith("limit-", StringComparison.Ordinal) && c.Limits.Count == 1)
            .Where(c => !c.Id.Contains("near", StringComparison.Ordinal) && c.Id != "limit-loaded-value")
            .Select(c => new TheoryDataRow<string>(c.Id));

    [Theory]
    [MemberData(nameof(LimitCases))]
    public void Limits_before_allocation(string id)
    {
        MetadataReadCase row = Corpus.Value.Case(id);
        string cap = row.Limits.Keys.Single();
        using IByteSource source = ByteSource.FromFile(MetadataCorpus.Path(row.File));
        var options = new MetadataReadOptions { Limits = With(cap, row.Limits[cap]), Strict = row.Strict };
        bool fatal = row.Strict || FatalCaps.Contains(cap) || (cap == "MaxEntriesPerIfd" && row.Container == "tiff");
        if (fatal)
        {
            Assert.Throws<ImageLimitExceededException>(() => MetadataReader.Read(source, options, Token));
            return;
        }

        MetadataSet set = MetadataReader.Read(source, options, Token);
        MetadataWarning warning = Assert.Single(set.Warnings);
        Assert.Equal(nameof(ImageLimitExceededException), warning.ExceptionType);
        Assert.Null(Block(set, warning.Kind));
        Assert.Contains(
            Enum.GetValues<MetadataWarningKind>(),
            kind =>
                kind != warning.Kind
                && kind is not (MetadataWarningKind.Thumbnail or MetadataWarningKind.Container)
                && Block(set, kind) is not null
        );
    }

    public static TheoryData<string, bool> Declared() =>
        new()
        {
            { "png-itxt-length", false },
            { "png-itxt-length", true },
            { "jpeg-ifd0-count", false },
            { "jpeg-ifd0-count", true },
            { "heif-iinf-count", false },
            { "heif-iinf-count", true },
        };

    [Theory]
    [MemberData(nameof(Declared))]
    public void Declared_sizes_allocate_nothing(string shape, bool strict)
    {
        // A PNG chunk declared past the file's end is a truncated container before it is an oversized block.
        (byte[] file, MetadataWarningKind? kind) = shape switch
        {
            "png-itxt-length" => (PngWithItxtLength(1u << 30), (MetadataWarningKind?)MetadataWarningKind.Container),
            "jpeg-ifd0-count" => (JpegWithIfd0Count(0xFFFF), MetadataWarningKind.Exif),
            _ => (HeifWithItemCount(1_000_000), null),
        };
        Assert.True(file.Length < 65536);
        using IByteSource source = ByteSource.FromMemory(file);
        var options = new MetadataReadOptions { Strict = strict };
        long before = GC.GetAllocatedBytesForCurrentThread();
        Exception? thrown = Record.Exception(() =>
        {
            MetadataSet set = MetadataReader.Read(source, options, Token);
            MetadataWarning warning = Assert.Single(set.Warnings);
            Assert.Equal(kind, warning.Kind);
        });
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        if (strict || kind is null)
            Assert.True(thrown is FileFormatException, $"{shape}: {thrown}");
        else
            Assert.Null(thrown);
        Assert.True(allocated < 1 << 20, $"{shape}: {allocated} bytes allocated");
    }

    public static TheoryData<string, int> Checkpoints() =>
        new()
        {
            { "cases/jpeg-full.jpg", 1 },
            { "cases/jpeg-full.jpg", 3 },
            { "cases/png-full.png", 2 },
            { "cases/tiff-full.tif", 2 },
            { "cases/webp-full.webp", 2 },
            { "cases/heic-full.heic", 2 },
            { "cases/avif-full.avif", 2 },
            { "cases/jxl-bare-lossless.jxl", 1 },
        };

    [Theory]
    [MemberData(nameof(Checkpoints))]
    public void Cancellation_checkpoints(string file, int reads)
    {
        byte[] data = Load(file);
        using (var cancelling = new CancellingSource(data, reads))
            Assert.ThrowsAny<OperationCanceledException>(() =>
                MetadataReader.Read(cancelling, new MetadataReadOptions(), cancelling.Token)
            );

        using var rewriting = new CancellingSource(data, reads);
        using var output = new MemoryStream();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            MetadataWriter.Rewrite(
                rewriting,
                output,
                new MetadataEdit().SetDescription("cancelled"),
                new MetadataWriteOptions(),
                rewriting.Token
            )
        );
        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData("cases/jpeg-full.jpg")]
    [InlineData("cases/png-full.png")]
    [InlineData("cases/tiff-full.tif")]
    [InlineData("cases/heic-full.heic")]
    [InlineData("cases/avif-full.avif")]
    [InlineData("cases/cr3-trimmed.cr3")]
    [InlineData("cases/jxl-bare-lossless.jxl")]
    public void Bounded_reads(string file)
    {
        byte[] data = Load(file);
        using var source = new RecordingByteSource(ByteSource.FromMemory(data));
        MetadataSet set = MetadataReader.Read(source, new MetadataReadOptions(), Token);
        long metadata = (set.Exif is null ? 0 : 65536) + (set.Xmp is null ? 0 : 65536) + (set.Icc?.Bytes.Length ?? 0);
        foreach ((long start, long end) in ImageData(file, data))
        {
            long read = source.Reads.Sum(r => Math.Max(0, Math.Min(end, r.Offset + r.Count) - Math.Max(start, r.Offset)));
            // An ISO BMFF mdat or a CR3 holds the metadata items beside the image: those reads are bounded by them.
            long allowed =
                file.EndsWith(".heic", StringComparison.Ordinal)
                || file.EndsWith(".avif", StringComparison.Ordinal)
                || file.EndsWith(".cr3", StringComparison.Ordinal)
                    ? metadata
                    : 0;
            Assert.True(
                read <= allowed,
                $"{file}: {read} bytes of image data at {start}..{end} read: {string.Join(", ", source.Reads.Select(r => $"{r.Offset}+{r.Count}"))}"
            );
        }
    }

    [Fact]
    public void Large_tiff_rewrite_rents_little()
    {
        const long StripBytes = 200_000_000;
        byte[] header = TiffWithStrip(4096, StripBytes);
        using var source = new LongSource(header, 4096 + StripBytes);
        using var output = new CountingStream();
        long before = GC.GetAllocatedBytesForCurrentThread();
        MetadataWriter.Rewrite(source, output, new MetadataEdit().SetDescription("large"), new MetadataWriteOptions(), Token);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(output.Length > StripBytes);
        Assert.True(allocated < header.Length + 2 * 4096 + (1 << 20), $"{allocated} bytes allocated");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static byte[] Load(string file)
    {
        MetadataWriterTests.RequireCorpus(file);
        return File.ReadAllBytes(MetadataCorpus.Path(file));
    }

    private static void Survive(string file, ReadOnlyMemory<byte> input)
    {
        using IByteSource source = ByteSource.FromMemory(input);
        Check(file, input.Length, () => MetadataReader.Read(source, new MetadataReadOptions(), Token));
        Check(
            file,
            input.Length,
            () =>
            {
                using var output = new MemoryStream();
                MetadataWriter.Rewrite(
                    source,
                    output,
                    new MetadataEdit().SetDescription("damaged"),
                    new MetadataWriteOptions(),
                    Token
                );
            }
        );
    }

    private static void Check(string file, int length, Action action)
    {
        var clock = Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Exception? thrown = Record.Exception(action);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(thrown is null or FileFormatException or NotSupportedException, $"{file} at {length} bytes: {thrown}");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{file} at {length} bytes: {clock.Elapsed}");
        Assert.True(
            allocated <= 4L * length + (1 << 20),
            $"{file} at {length} bytes: {allocated} bytes allocated by {action.Method.Name}"
        );
    }

    private static MetadataLimits With(string cap, long value) =>
        cap switch
        {
            "MaxBlockBytes" => MetadataLimits.Default with { MaxBlockBytes = value },
            "MaxTotalBytes" => MetadataLimits.Default with { MaxTotalBytes = value },
            "MaxIfds" => MetadataLimits.Default with { MaxIfds = (int)value },
            "MaxEntriesPerIfd" => MetadataLimits.Default with { MaxEntriesPerIfd = (int)value },
            "MaxNestingDepth" => MetadataLimits.Default with { MaxNestingDepth = (int)value },
            "MaxXmpElements" => MetadataLimits.Default with { MaxXmpElements = (int)value },
            "MaxXmpDepth" => MetadataLimits.Default with { MaxXmpDepth = (int)value },
            "MaxIptcDataSets" => MetadataLimits.Default with { MaxIptcDataSets = (int)value },
            "MaxBoxes" => MetadataLimits.Default with { MaxBoxes = (int)value },
            "MaxItems" => MetadataLimits.Default with { MaxItems = (int)value },
            _ => throw new InvalidDataException($"unknown cap {cap}"),
        };

    private static object? Block(MetadataSet set, MetadataWarningKind kind) =>
        kind switch
        {
            MetadataWarningKind.Exif => set.Exif,
            MetadataWarningKind.Xmp => set.Xmp,
            MetadataWarningKind.Iptc => set.Iptc,
            MetadataWarningKind.Icc => set.Icc,
            _ => null,
        };

    // The byte ranges of image data a metadata read must not touch (spec §9).
    private static IEnumerable<(long Start, long End)> ImageData(string file, byte[] data)
    {
        switch (Path.GetExtension(file))
        {
            case ".jpg":
                int sos = Find(data, [0xFF, 0xDA], 2);
                yield return (sos + 2 + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(sos + 2)), data.Length - 2);
                break;
            case ".png":
                for (int at = 8; at + 12 <= data.Length; )
                {
                    int length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));
                    if (data.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8))
                        yield return (at + 8, at + 8 + length);
                    at += 12 + length;
                }
                break;
            case ".tif":
                using (IByteSource source = ByteSource.FromMemory(data))
                {
                    ExifDirectory ifd0 = MetadataReader.Read(source).Exif!.Ifd0;
                    ifd0.Find(0x0111)!.TryGetUInt32s(out uint[] offsets);
                    ifd0.Find(0x0117)!.TryGetUInt32s(out uint[] counts);
                    for (int i = 0; i < offsets.Length; i++)
                        yield return (offsets[i], offsets[i] + counts[i]);
                }
                break;
            case ".jxl":
                long first = Corpus.Value.Cases.First(c => c.File == file).Jxl!.FirstFrameOffset!.Value;
                yield return (first, data.Length);
                break;
            default:
                int mdat = Find(data, "mdat"u8.ToArray(), 4) - 4;
                yield return (mdat + 8, mdat + BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(mdat)));
                break;
        }
    }

    private static int Find(byte[] data, byte[] pattern, int from)
    {
        int at = data.AsSpan(from).IndexOf(pattern);
        Assert.True(at >= 0, "pattern not found");
        return from + at;
    }

    private static byte[] PngWithItxtLength(uint length)
    {
        var file = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        Chunk(file, "IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 0, 0, 0, 0]);
        file.AddRange(BigEndian(length));
        file.AddRange("iTXtXML:com.adobe.xmp\0\0\0\0\0<x:xmpmeta"u8.ToArray());
        file.AddRange(new byte[64]);
        return [.. file];
    }

    private static byte[] JpegWithIfd0Count(ushort count)
    {
        byte[] tiff = [.. "II*\0"u8, 8, 0, 0, 0, (byte)count, (byte)(count >> 8), .. new byte[24]];
        byte[] payload = [.. "Exif\0\0"u8, .. tiff];
        int length = payload.Length + 2;
        return [0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload, 0xFF, 0xD9];
    }

    private static byte[] HeifWithItemCount(uint count)
    {
        byte[] ftyp = Box("ftyp", [.. "heic"u8, 0, 0, 0, 0, .. "mif1"u8, .. "heic"u8]);
        byte[] hdlr = Box("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "pict"u8, .. new byte[13]]);
        byte[] iinf = Box("iinf", [1, 0, 0, 0, .. BigEndian(count), .. new byte[32]]);
        byte[] meta = Box("meta", [0, 0, 0, 0, .. hdlr, .. iinf]);
        return [.. ftyp, .. meta];
    }

    private static byte[] TiffWithStrip(uint stripOffset, long stripBytes)
    {
        // IFD0: ImageWidth, ImageLength, BitsPerSample, Compression, Photometric, StripOffsets, RowsPerStrip,
        // StripByteCounts, Artist (one 8-bit grey strip of stripBytes bytes).
        (ushort Tag, ushort Type, uint Value)[] entries =
        [
            (256, 4, 10_000),
            (257, 4, (uint)(stripBytes / 10_000)),
            (258, 3, 8),
            (259, 3, 1),
            (262, 3, 1),
            (273, 4, stripOffset),
            (278, 4, (uint)(stripBytes / 10_000)),
            (279, 4, (uint)stripBytes),
            (315, 2, 0x5A5A5A),
        ];
        var file = new byte[stripOffset];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), (ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            Span<byte> entry = file.AsSpan(10 + 12 * i, 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, entries[i].Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], entries[i].Type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], entries[i].Type == 2 ? 4u : 1u);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], entries[i].Value);
        }

        return file;
    }

    private static void Chunk(List<byte> file, string type, byte[] data)
    {
        file.AddRange(BigEndian((uint)data.Length));
        byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
        file.AddRange(typed);
        file.AddRange(BigEndian(0));
    }

    private static byte[] Box(string type, byte[] body) =>
        [.. BigEndian((uint)(body.Length + 8)), .. Encoding.ASCII.GetBytes(type), .. body];

    private static byte[] BigEndian(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    // Cancels its token after a number of reads.
    private sealed class CancellingSource(byte[] data, int reads) : IByteSource
    {
        private readonly CancellationTokenSource _cancel = new();
        private int _reads;

        public CancellationToken Token => _cancel.Token;

        public long Length => data.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (++_reads >= reads)
                _cancel.Cancel();
            int n = (int)Math.Clamp(data.Length - offset, 0, destination.Length);
            data.AsSpan((int)offset, n).CopyTo(destination);
            return n;
        }

        public void Dispose() => _cancel.Dispose();
    }

    private sealed class LongSource(byte[] file, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int n = (int)Math.Clamp(length - offset, 0, destination.Length);
            destination[..n].Clear();
            if (offset < file.Length)
                file.AsSpan((int)offset, (int)Math.Min(n, file.Length - offset)).CopyTo(destination);
            return n;
        }

        public void Dispose() { }
    }

    private sealed class CountingStream : Stream
    {
        private long _length;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position
        {
            get => _length;
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => _length += count;

        public override void Write(ReadOnlySpan<byte> buffer) => _length += buffer.Length;
    }
}
