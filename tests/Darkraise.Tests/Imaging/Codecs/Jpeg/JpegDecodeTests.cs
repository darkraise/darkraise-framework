using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class JpegDecodeTests
{
    private static readonly JpegHuffmanSpec Dc = JpegHuffmanSpec.DcLuminance;
    private static readonly JpegHuffmanSpec Ac = JpegHuffmanSpec.AcLuminance;
    private static readonly string[] DerivedKinds = ["-trunc-", "-bad-restart", "-garbage-before-marker", "-flip-"];

    // A baseline 8x8 file of one block per component, every coefficient 0.
    private static byte[] Baseline(int width, int height, int components)
    {
        (int, int, int, int)[] frame = [.. Enumerable.Range(1, components).Select(id => (id, 1, 1, 0))];
        int blocks = components * ((width + 7) / 8) * ((height + 7) / 8);
        return new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, width, height, frame)
            .Dht(0, 0, Dc)
            .Dht(1, 0, Ac)
            .Sos([.. Enumerable.Range(1, components).Select(id => (id, 0, 0))])
            .HuffmanBlocks(Dc, Ac, [.. Enumerable.Range(0, blocks).Select(_ => new short[64])])
            .Eoi()
            .ToArray();
    }

    [Fact]
    public void Decode_checks_input_and_output_size()
    {
        var codec = new JpegCodec();
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            var tooLong = new DecodeRequest { Limits = new DecodeLimits { MaxInputBytes = 100 } };
            Assert.Throws<ImageLimitExceededException>(() =>
                codec.Decode(ByteSource.FromMemory(new byte[101]), tooLong, new MemoryPixelSink(), CancellationToken.None)
            );
            Assert.True(largest < 101, $"{largest} bytes were allocated before the input check");

            largest = 0;
            byte[] file = Baseline(64, 64, 3);
            var tooBig = new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = 12_287 } };
            var sink = new MemoryPixelSink();
            Assert.Throws<ImageLimitExceededException>(() =>
                codec.Decode(ByteSource.FromMemory(file), tooBig, sink, CancellationToken.None)
            );
            Assert.Null(sink.Header);
            Assert.True(largest < 12_288, $"{largest} bytes were allocated before the output check");

            var atLimits = new DecodeRequest
            {
                Limits = new DecodeLimits { MaxInputBytes = file.Length, MaxDecompressedBytes = 12_288 },
            };
            var accepted = new MemoryPixelSink();
            codec.Decode(ByteSource.FromMemory(file), atLimits, accepted, CancellationToken.None);
            Assert.Equal(64, accepted.Header?.Extent.Height);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Theory]
    [InlineData(3, "Rgb8")]
    [InlineData(1, "Gray8")]
    public void Format_choosing_sink_offered_native_only(int components, string native)
    {
        var sink = new ChoosingSink();

        ImageInfo info = new JpegCodec().Decode(
            ByteSource.FromMemory(Baseline(8, 8, components)),
            new DecodeRequest(),
            sink,
            CancellationToken.None
        );

        PixelFormat expected = native == "Rgb8" ? PixelFormat.Rgb8 : PixelFormat.Gray8;
        Assert.Equal([expected], sink.Offered);
        Assert.Equal(expected, sink.Header?.Format);
        Assert.Equal(expected, info.PixelFormat);
        Assert.Equal(8, sink.Rows);
    }

    [Fact]
    public void Baseline_without_dht_decodes_with_standard_tables()
    {
        // No DHT segment: libjpeg's jinit_huff_decoder installs the standard tables the stream is coded with.
        byte[] file = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, 8, 8, [(1, 1, 1, 0)])
            .Sos([(1, 0, 0)])
            .HuffmanBlocks(Dc, Ac, [new short[64]])
            .Eoi()
            .ToArray();
        var sink = new ChoosingSink();

        ImageInfo info = new JpegCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None);

        Assert.Equal(8, sink.Rows);
        Assert.Empty(info.Warnings);
        Assert.All(sink.Pixels, sample => Assert.Equal(128, sample));
    }

    [Fact]
    public void Sampling_factors_that_do_not_divide_the_maximum_are_refused_before_the_sink_begins()
    {
        var builder = new JpegStreamBuilder().Soi().Dqt(0);
        builder.Sof(0xC0, 8, 32, 8, (1, 3, 1, 0), (2, 4, 1, 0), (3, 1, 1, 0));
        int sof = builder.LastOffset;
        byte[] file = builder.Dht(0, 0).Dht(1, 0).Sos([(1, 0, 0), (2, 0, 0), (3, 0, 0)]).Raw(0, 0).Eoi().ToArray();
        var sink = new ChoosingSink();

        var ex = Assert.Throws<UnsupportedFormatException>(() =>
            new JpegCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None)
        );

        Assert.StartsWith($"SOF0 at offset {sof}: component 1 has sampling factors 3x1", ex.Message, StringComparison.Ordinal);
        Assert.Null(sink.Header);
    }

    [Fact]
    public void A_second_scan_after_a_complete_single_scan_is_refused()
    {
        var builder = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, 8, 8, (1, 1, 1, 0))
            .Dht(0, 0, Dc)
            .Dht(1, 0, Ac)
            .Sos([(1, 0, 0)])
            .HuffmanBlocks(Dc, Ac, [new short[64]])
            .Com("between")
            .Sos([(1, 0, 0)]);
        int second = builder.LastOffset;
        byte[] file = builder.HuffmanBlocks(Dc, Ac, [new short[64]]).Eoi().ToArray();

        var ex = Assert.Throws<MalformedFileException>(() =>
            new JpegCodec().Decode(
                ByteSource.FromMemory(file),
                new DecodeRequest(),
                new MemoryPixelSink(),
                CancellationToken.None
            )
        );

        Assert.StartsWith($"SOS at offset {second}:", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parallel_decodes_match_serial()
    {
        string cases = VerificationAssets.Path("conformance/jpeg/cases");
        string[] files = Directory.Exists(cases)
            ?
            [
                .. Directory
                    .GetFiles(cases, "*-huff-base-*.jpg")
                    .Where(f => !IsDerivedCopy(f) && !IsPointer(f))
                    .Order(StringComparer.Ordinal)
                    .Take(8),
            ]
            : [];
        Assert.SkipWhen(files.Length < 8, "the conformance/jpeg LFS objects are not fetched");
        var codec = new JpegCodec();
        byte[][] serial = [.. files.Select(f => DecodeFile(codec, f))];

        var parallel = new byte[files.Length][];
        using var barrier = new Barrier(files.Length);
        Parallel.For(
            0,
            files.Length,
            new ParallelOptions { MaxDegreeOfParallelism = files.Length },
            i =>
            {
                barrier.SignalAndWait();
                parallel[i] = DecodeFile(codec, files[i]);
            }
        );

        for (int i = 0; i < files.Length; i++)
            Assert.True(serial[i].AsSpan().SequenceEqual(parallel[i]), Path.GetFileName(files[i]));
    }

    private static byte[] DecodeFile(JpegCodec codec, string path)
    {
        var sink = new ChoosingSink();
        codec.Decode(ByteSource.FromMemory(File.ReadAllBytes(path)), new DecodeRequest(), sink, CancellationToken.None);
        return [.. sink.Pixels];
    }

    // generate.py's truncated and corrupted copies decode only through the recovery paths of a later task.
    private static bool IsDerivedCopy(string path) =>
        DerivedKinds.Any(kind => Path.GetFileNameWithoutExtension(path).Contains(kind, StringComparison.Ordinal));

    private static bool IsPointer(string path)
    {
        ReadOnlySpan<byte> prefix = "version https://git-lfs.github.com/spec/v1"u8;
        using FileStream stream = File.OpenRead(path);
        var head = new byte[prefix.Length];
        return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && prefix.SequenceEqual(head);
    }

    [Fact]
    public void Decode_cancels_between_reads_of_a_slow_source()
    {
        using var cts = new CancellationTokenSource();
        var source = new TricklingSource(new byte[1_000_000], onRead: cts.Cancel);

        Assert.Throws<OperationCanceledException>(() =>
            new JpegCodec().Decode(source, new DecodeRequest(), new MemoryPixelSink(), cts.Token)
        );
        Assert.Equal(1, source.Reads);
    }

    // Returns at most 1024 bytes a read, as a slow stream may.
    private sealed class TricklingSource(byte[] data, Action onRead) : IByteSource
    {
        public int Reads { get; private set; }

        public long Length => data.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int n = (int)Math.Min(Math.Min(destination.Length, 1024), data.Length - offset);
            data.AsSpan((int)offset, n).CopyTo(destination);
            Reads++;
            onRead();
            return n;
        }

        public void Dispose() { }
    }

    private sealed class ChoosingSink : IFormatChoosingSink
    {
        public List<PixelFormat> Offered { get; } = [];
        public ImageHeader? Header { get; private set; }
        public List<byte> Pixels { get; } = [];
        public int Rows { get; private set; }

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
        {
            Offered.AddRange(available);
            return native;
        }

        public void Begin(ImageHeader header) => Header = header;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Assert.Equal(Rows, y);
            int rowBytes = Header!.Format.MinStride(0, Header.Extent.Width);
            for (int r = 0; r < rowCount; r++)
                Pixels.AddRange(rows.Slice(r * stride, rowBytes));
            Rows += rowCount;
        }
    }
}
