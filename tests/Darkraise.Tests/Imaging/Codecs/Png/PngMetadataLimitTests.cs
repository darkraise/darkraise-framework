using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class PngMetadataLimitTests
{
    private const int MiB = 1024 * 1024;
    private const int Slice = 64 * 1024;

    private static readonly PngCodec Codec = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly byte[] XmpPrefix = [.. "XML:com.adobe.xmp"u8, 0, 0, 0, 0, 0];

    // Signature and IHDR of a 1x1 RGBA8 image, and its IDAT and IEND; the chunks under test go between the two.
    private static byte[] Head => new PngStreamBuilder().Ihdr(1, 1, 8, PngColorType.Rgba).Build();

    private static byte[] Tail => Chunks(b => b.Idat(PngStreamBuilder.Rows([1, 2, 3, 4], 4)).Iend());

    private static byte[] Chunks(Action<PngStreamBuilder> add)
    {
        var builder = new PngStreamBuilder();
        add(builder);
        return builder.Build()[8..];
    }

    // The length and type of a chunk whose body the source serves as zeros.
    private static byte[] ChunkHeader(long length, string type)
    {
        byte[] header = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)length);
        Encoding.ASCII.GetBytes(type).CopyTo(header, 4);
        return header;
    }

    private static byte[] Pattern(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(i % 13))];

    private static byte[] Noise(int length)
    {
        var bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        return bytes;
    }

    private static List<long> RecordAllocations(Action action)
    {
        var reports = new List<long>();
        AllocationHook.Requested = reports.Add;
        try
        {
            action();
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        return reports;
    }

    public static TheoryData<string> OverCapCases => ["icc-stored", "icc-inflated", "exif-and-xmp", "icc-64mib"];

    [Theory]
    [MemberData(nameof(OverCapCases))]
    public void MetadataOverCap_IsLimitException(string name)
    {
        byte[] inflating = Chunks(b => b.Iccp(Pattern(1001)));
        (IByteSource source, long cap, long largestReport, string chunk) = name switch
        {
            "icc-stored" => (
                new SyntheticSource()
                    .Bytes(Head)
                    .Bytes(Chunks(b => b.Chunk("iCCP", [.. "icc"u8, 0, 0, .. Noise(996)])))
                    .Bytes(Tail),
                1000L,
                1001L,
                "iCCP"
            ),
            "icc-inflated" => (new SyntheticSource().Bytes(Head).Bytes(inflating).Bytes(Tail), 1000L, 1001L, "iCCP"),
            "exif-and-xmp" => (
                new SyntheticSource()
                    .Bytes(Head)
                    .Bytes(Chunks(b => b.Exif(Noise(600)).Chunk("iTXt", [.. XmpPrefix, .. Pattern(500 - XmpPrefix.Length)])))
                    .Bytes(Tail),
                1000L,
                1001L,
                "iTXt"
            ),
            _ => (
                new SyntheticSource()
                    .Bytes(Head)
                    .Bytes(ChunkHeader(64L * MiB, "iCCP"))
                    .Zeros(64L * MiB)
                    .Bytes(new byte[4])
                    .Bytes(Tail),
                16L * MiB,
                1024L,
                "iCCP"
            ),
        };
        if (name == "icc-inflated")
            Assert.True(inflating.Length - 12 <= 300, $"The iCCP body is {inflating.Length - 12} bytes.");

        ImageLimitExceededException? thrown = null;
        var reports = RecordAllocations(() =>
            thrown = Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Identify(source, new DecodeLimits { MaxMetadataBytes = cap }, Ct)
            )
        );

        Assert.Contains(chunk, thrown!.Message);
        Assert.All(reports, bytes => Assert.True(bytes <= largestReport, $"A request of {bytes} bytes."));
    }

    public static TheoryData<long> NonXmpLengths => [64L * MiB, 8L * MiB];

    [Theory]
    [MemberData(nameof(NonXmpLengths))]
    public void NonXmpItxt_IsNeverAllocated(long length)
    {
        byte[] keyword = [.. "Comment"u8, 0, 0, 0, 0, 0];
        var source = new SyntheticSource()
            .Bytes(Head)
            .Bytes(ChunkHeader(length, "iTXt"))
            .Bytes(keyword)
            .Zeros(length - keyword.Length)
            .Bytes(new byte[4])
            .Bytes(Tail);

        ImageInfo? info = null;
        var reports = RecordAllocations(() => info = Codec.Identify(source, DecodeLimits.Default, Ct));

        Assert.Null(info!.Xmp);
        Assert.All(reports, bytes => Assert.True(bytes <= 1024, $"A request of {bytes} bytes."));
    }

    public static TheoryData<string> CancelCases => ["large-chunks", "tiny-chunks", "critical-crc", "iccp-inflate"];

    [Theory]
    [MemberData(nameof(CancelCases))]
    public void CancelDuringWalk_ThrowsBeforeNextCheck(string name)
    {
        using var cts = new CancellationTokenSource();
        var source = new SyntheticSource().Bytes(Head);
        long servedAtCancel = -1;
        void Cancel()
        {
            if (servedAtCancel < 0)
            {
                servedAtCancel = source.Served;
                cts.Cancel();
            }
        }
        Action<long> onAllocation = _ => { };
        Action check;
        switch (name)
        {
            case "large-chunks":
            {
                source
                    .Bytes(ChunkHeader(3L * MiB, "eXIf"))
                    .Zeros(3L * MiB)
                    .Bytes(new byte[4])
                    .Bytes(ChunkHeader(3L * MiB, "iTXt"))
                    .Bytes(XmpPrefix)
                    .Zeros((3L * MiB) - XmpPrefix.Length)
                    .Bytes(new byte[4]);
                source.OnRead = (_, _) =>
                {
                    if (source.Served > MiB)
                        Cancel();
                };
                check = () => Assert.True(source.Served < (2L * MiB) + Slice, $"Served {source.Served} bytes.");
                break;
            }
            case "tiny-chunks":
            {
                long first = source.Length;
                source.Bytes(Chunks(b => Enumerable.Range(0, 10_000).ToList().ForEach(_ => b.Chunk("tiNy", []))));
                // Chunk 1 is IHDR, so the tiny chunk at index i is chunk i + 2.
                long ChunkNumber(long offset) => offset >= first && (offset - first) % 12 == 0 ? 2 + ((offset - first) / 12) : 0;
                long highest = 0;
                source.OnRead = (offset, _) =>
                {
                    long number = ChunkNumber(offset);
                    if (number > 10_001)
                        return;
                    highest = Math.Max(highest, number);
                    if (number == 4096)
                        Cancel();
                };
                check = () => Assert.True(highest < 8193, $"Chunk {highest} was read.");
                break;
            }
            case "critical-crc":
            {
                long body = source.Length + 8;
                source.Bytes(ChunkHeader(4L * MiB, "Crit")).Zeros(4L * MiB).Bytes(new byte[4]);
                source.OnRead = (_, _) =>
                {
                    if (source.Served > body + (256 * 1024))
                        Cancel();
                };
                check = () =>
                    Assert.True(source.Served - servedAtCancel < Slice, $"Served {source.Served - servedAtCancel} more.");
                break;
            }
            default:
            {
                byte[] iccp = Chunks(b => b.Iccp(Pattern(2 * MiB)));
                long crc = source.Length + iccp.Length - 4;
                source.Bytes(iccp).Bytes(ChunkHeader(2L * MiB, "eXIf")).Zeros(2L * MiB).Bytes(new byte[4]);
                bool crcServed = false;
                source.OnRead = (offset, _) => crcServed |= offset == crc;
                onAllocation = _ =>
                {
                    if (crcServed)
                        Cancel();
                };
                check = () =>
                    Assert.True(source.Served - servedAtCancel < Slice, $"Served {source.Served - servedAtCancel} more.");
                break;
            }
        }
        source.Bytes(Tail);

        AllocationHook.Requested = onAllocation;
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => Codec.Identify(source, DecodeLimits.Default, cts.Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.True(servedAtCancel >= 0, "The token was never cancelled.");
        check();
    }

    [Fact]
    public void Exif_Orientation6_IsReported()
    {
        byte[] exif = ExifOrientation.Stamp(null, 6)!;
        byte[] rows = PngStreamBuilder.Rows([1, 2, 3, 4, 5, 6, 7, 8], 8);
        byte[] still = new PngStreamBuilder().Ihdr(2, 1, 8, PngColorType.Rgba).Exif(exif).Idat(rows).Iend().Build();
        byte[] apng = new PngStreamBuilder()
            .Ihdr(2, 1, 8, PngColorType.Rgba)
            .Exif(exif)
            .Actl(2)
            .Fctl(2, 1)
            .Idat(rows)
            .Fctl(2, 1)
            .Fdat(rows)
            .Iend()
            .Build();
        var sink = new MemoryPixelSink();

        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(still), DecodeLimits.Default, Ct);
        Codec.Decode(ByteSource.FromMemory(still), new DecodeRequest(), sink, Ct);
        ImageInfo animated = Codec.Identify(ByteSource.FromMemory(apng), DecodeLimits.Default, Ct);

        Assert.Equal(6, identified.Orientation);
        Assert.Equal(6, sink.Header!.Orientation);
        Assert.Equal(2, animated.FrameCount);
        Assert.Equal(6, animated.Orientation);
    }

    // Byte arrays and runs of zeros laid end to end, so a 64 MiB chunk body costs no memory; it counts what it serves.
    private sealed class SyntheticSource : IByteSource
    {
        private readonly List<(long Start, byte[]? Bytes, long Length)> _parts = [];

        public long Length { get; private set; }

        public long Served { get; private set; }

        // Called after each read with its offset and count, once Served includes it.
        public Action<long, int>? OnRead { get; set; }

        public SyntheticSource Bytes(byte[] bytes) => Add(bytes, bytes.Length);

        public SyntheticSource Zeros(long count) => Add(null, count);

        private SyntheticSource Add(byte[]? bytes, long length)
        {
            if (length > 0)
            {
                _parts.Add((Length, bytes, length));
                Length += length;
            }
            return this;
        }

        public int ReadAt(long offset, Span<byte> destination)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            int count = (int)Math.Clamp(Length - offset, 0, destination.Length);
            for (int done = 0; done < count; )
            {
                long at = offset + done;
                var (start, bytes, length) = _parts.Last(p => p.Start <= at);
                int take = (int)Math.Min(count - done, start + length - at);
                if (bytes is null)
                    destination.Slice(done, take).Clear();
                else
                    bytes.AsSpan((int)(at - start), take).CopyTo(destination[done..]);
                done += take;
            }
            Served += count;
            OnRead?.Invoke(offset, count);
            return count;
        }

        public void Dispose() { }
    }
}
