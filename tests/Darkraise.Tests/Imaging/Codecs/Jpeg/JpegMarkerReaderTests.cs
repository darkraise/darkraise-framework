using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class JpegMarkerReaderTests
{
    private static readonly (int Id, int H, int V, int Q)[] Ycc420 = [(1, 2, 2, 0), (2, 1, 1, 0), (3, 1, 1, 0)];
    private static readonly (int Id, int Dc, int Ac)[] YccScan = [(1, 0, 0), (2, 0, 0), (3, 0, 0)];

    // Annex K.3 as jstdhuff.c spells it.
    private static readonly byte[] DcLuminanceBits = [0, 0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] DcChrominanceBits = [0, 0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0];
    private static readonly byte[] AcLuminanceBits = [0, 0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7d];
    private static readonly byte[] AcChrominanceBits = [0, 0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77];
    private static readonly byte[] DcValues = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];

    private static JpegHeaders Read(byte[] file, bool stopAtFirstSos = false, DecodeLimits? limits = null) =>
        JpegMarkerReader.ReadHeaders(new JpegInput(file), limits ?? DecodeLimits.Default, stopAtFirstSos, default);

    private static JpegStreamBuilder Baseline() =>
        new JpegStreamBuilder().Soi().Dqt(0).Sof(0xC0, 8, 17, 9, Ycc420).Dht(0, 0).Dht(1, 0);

    [Fact]
    public void Parses_baseline_headers()
    {
        var builder = Baseline().Sos(YccScan);
        int sos = builder.LastOffset;

        JpegHeaders headers = Read(builder.Raw(0x12, 0x34).Eoi().ToArray());

        JpegFrame frame = headers.Frame;
        Assert.Equal((0xC0, 8, 17, 9), (frame.Marker, frame.Precision, frame.Width, frame.Height));
        Assert.Equal((2, 2, 2, 1), (frame.MaxH, frame.MaxV, frame.McusPerLine, frame.McuRows));
        Assert.Equal((3, 2), (frame.Components[0].BlocksPerLine, frame.Components[0].BlockRows));
        Assert.Equal((2, 1), (frame.Components[1].BlocksPerLine, frame.Components[1].BlockRows));
        Assert.False(frame.Progressive || frame.Arithmetic || frame.Lossless);
        Assert.NotNull(headers.QuantTables[0]);
        Assert.Equal(sos, headers.FirstSosOffset);
        Assert.Equal(sos + 2 + 12, headers.FirstScan.DataOffset);
        Assert.Equal((0, 63, 0, 0), (headers.FirstScan.Ss, headers.FirstScan.Se, headers.FirstScan.Ah, headers.FirstScan.Al));
        Assert.Equal([1, 2, 3], headers.FirstScan.Components.Select(c => c.Id));
    }

    // The shape of the MS04-028 exploit: antivirus software deletes such a file, so no corpus holds one.
    [Theory]
    [InlineData(0xFE, 0)]
    [InlineData(0xFE, 1)]
    [InlineData(0xE1, 0)]
    [InlineData(0xE1, 1)]
    [InlineData(0xE2, 0)]
    [InlineData(0xE2, 1)]
    [InlineData(0xED, 0)]
    [InlineData(0xED, 1)]
    public void A_segment_length_below_2_skips_nothing(int marker, int length)
    {
        var builder = new JpegStreamBuilder()
            .Soi()
            .Raw(0xFF, (byte)marker, 0, (byte)length)
            .Dqt(0)
            .Sof(0xC0, 8, 17, 9, Ycc420)
            .Dht(0, 0)
            .Dht(1, 0)
            .Sos(YccScan);
        int sos = builder.LastOffset;

        JpegHeaders headers = Read(builder.Raw(0x12, 0x34).Eoi().ToArray());

        Assert.Equal((17, 9, sos), (headers.Frame.Width, headers.Frame.Height, headers.FirstSosOffset));
        Assert.NotNull(headers.QuantTables[0]);
    }

    public static TheoryData<string, Type, string> Malformed() =>
        new()
        {
            { "dqt-index-4", typeof(MalformedFileException), "DQT" },
            { "dht-257-values", typeof(MalformedFileException), "DHT" },
            { "dht-class-2", typeof(MalformedFileException), "DHT" },
            { "sof-no-components", typeof(MalformedFileException), "SOF0" },
            { "sof-height-0", typeof(UnsupportedFormatException), "DNL" },
            { "sof-sampling-5", typeof(MalformedFileException), "SOF0" },
            { "sos-unknown-component", typeof(MalformedFileException), "SOS" },
            { "sos-progressive-range", typeof(MalformedFileException), "SOS" },
            { "sos-lossless-range", typeof(MalformedFileException), "SOS" },
            { "sos-undefined-table-2", typeof(MalformedFileException), "SOS" },
            { "sos-undefined-table-3", typeof(MalformedFileException), "SOS" },
            { "sos-progressive-undefined-table-0", typeof(MalformedFileException), "SOS" },
            { "sos-lossless-predictor-8", typeof(MalformedFileException), "SOS" },
            { "sos-lossless-al-at-precision", typeof(MalformedFileException), "SOS" },
            { "sos-progressive-se-64", typeof(MalformedFileException), "SOS" },
            { "sos-progressive-ac-two-components", typeof(MalformedFileException), "SOS" },
            { "sos-progressive-refinement-gap", typeof(MalformedFileException), "SOS" },
            { "sos-progressive-al-14", typeof(MalformedFileException), "SOS" },
            { "sos-mcu-over-10-blocks", typeof(MalformedFileException), "SOS" },
            { "segment-past-end", typeof(MalformedFileException), "DQT" },
            { "sof5", typeof(UnsupportedFormatException), "SOF5" },
            { "two-components", typeof(UnsupportedFormatException), "SOF0" },
            { "five-components", typeof(UnsupportedFormatException), "SOF0" },
            { "no-soi", typeof(MalformedFileException), "SOI" },
            { "cut-before-sos", typeof(MalformedFileException), "SOS" },
        };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Malformed_segments_throw(string row, Type expected, string marker)
    {
        var b = new JpegStreamBuilder().Soi();
        int offset;
        switch (row)
        {
            case "dqt-index-4":
                b.Dqt(4);
                offset = b.LastOffset;
                break;
            case "dht-257-values":
                b.Dht(0, 0, [.. new int[14], 255, 2], new byte[257]);
                offset = b.LastOffset;
                break;
            case "dht-class-2":
                b.Dqt(0).Segment(0xC4, [0x20, 1, .. new byte[15], 0]);
                offset = b.LastOffset;
                break;
            case "sof-no-components":
                b.Sof(0xC0, 8, 8, 8);
                offset = b.LastOffset;
                break;
            case "sof-height-0":
                b.Sof(0xC0, 8, 8, 0, (1, 1, 1, 0));
                offset = b.LastOffset;
                break;
            case "sof-sampling-5":
                b.Sof(0xC0, 8, 8, 8, (1, 5, 1, 0));
                offset = b.LastOffset;
                break;
            case "sos-unknown-component":
                b = Baseline().Sos([(4, 0, 0)]);
                offset = b.LastOffset;
                break;
            case "sos-progressive-range":
                b.Dqt(0).Sof(0xC2, 8, 8, 8, (1, 1, 1, 0)).Dht(0, 0).Sos([(1, 0, 0)], ss: 0, se: 5);
                offset = b.LastOffset;
                break;
            case "sos-lossless-range":
                b.Sof(0xC3, 8, 8, 8, (1, 1, 1, 0)).Dht(0, 0).Sos([(1, 0, 0)], ss: 0, se: 0);
                offset = b.LastOffset;
                break;
            case "sos-undefined-table-2":
                b = Baseline().Sos([(1, 2, 0), (2, 0, 0), (3, 0, 0)]);
                offset = b.LastOffset;
                break;
            case "sos-undefined-table-3":
                b = Baseline().Sos([(1, 0, 3), (2, 0, 0), (3, 0, 0)]);
                offset = b.LastOffset;
                break;
            case "sos-progressive-undefined-table-0":
                b.Dqt(0).Sof(0xC2, 8, 8, 8, (1, 1, 1, 0)).Sos([(1, 0, 0)], ss: 0, se: 0);
                offset = b.LastOffset;
                break;
            case "sos-lossless-predictor-8":
                b.Sof(0xC3, 8, 8, 8, (1, 1, 1, 0)).Dht(0, 0).Sos([(1, 0, 0)], ss: 8, se: 0);
                offset = b.LastOffset;
                break;
            case "sos-lossless-al-at-precision":
                b.Sof(0xC3, 8, 8, 8, (1, 1, 1, 0)).Dht(0, 0).Sos([(1, 0, 0)], ss: 1, se: 0, al: 8);
                offset = b.LastOffset;
                break;
            case "sos-progressive-se-64":
                b.Dqt(0).Sof(0xC2, 8, 8, 8, (1, 1, 1, 0)).Dht(1, 0).Sos([(1, 0, 0)], ss: 1, se: 64);
                offset = b.LastOffset;
                break;
            case "sos-progressive-ac-two-components":
                b.Dqt(0)
                    .Sof(0xC2, 8, 8, 8, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0))
                    .Dht(1, 0)
                    .Sos([(1, 0, 0), (2, 0, 0)], ss: 1, se: 5);
                offset = b.LastOffset;
                break;
            case "sos-progressive-refinement-gap":
                b.Dqt(0).Sof(0xC2, 8, 8, 8, (1, 1, 1, 0)).Dht(0, 0).Sos([(1, 0, 0)], ss: 0, se: 0, ah: 2, al: 0);
                offset = b.LastOffset;
                break;
            case "sos-progressive-al-14":
                b.Dqt(0).Sof(0xC2, 8, 8, 8, (1, 1, 1, 0)).Dht(0, 0).Sos([(1, 0, 0)], ss: 0, se: 0, al: 14);
                offset = b.LastOffset;
                break;
            case "sos-mcu-over-10-blocks":
                b.Dqt(0)
                    .Sof(0xC0, 8, 16, 16, (1, 2, 2, 0), (2, 2, 2, 0), (3, 2, 2, 0))
                    .Dht(0, 0)
                    .Dht(1, 0)
                    .Sos([(1, 0, 0), (2, 0, 0), (3, 0, 0)]);
                offset = b.LastOffset;
                break;
            case "segment-past-end":
                b.Segment(0xDB, [0, 1, 2, 3]);
                offset = b.LastOffset;
                byte[] cut = b.ToArray();
                cut[offset + 3] = 200;
                AssertRefused(cut, expected, marker, offset);
                return;
            case "sof5":
                b.Sof(0xC5, 8, 8, 8, (1, 1, 1, 0));
                offset = b.LastOffset;
                break;
            case "two-components":
                b.Sof(0xC0, 8, 8, 8, (1, 1, 1, 0), (2, 1, 1, 0));
                offset = b.LastOffset;
                break;
            case "five-components":
                b.Sof(0xC0, 8, 8, 8, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0), (4, 1, 1, 0), (5, 1, 1, 0));
                offset = b.LastOffset;
                break;
            case "no-soi":
                AssertRefused([0xFF, 0xD9, 0xFF, 0xD8], expected, marker, 0);
                return;
            case "cut-before-sos":
                byte[] file = Baseline().ToArray();
                AssertRefused(file, expected, marker, file.Length);
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(row), row, null);
        }
        AssertRefused(b.Raw(0, 0).Eoi().ToArray(), expected, marker, offset);
    }

    [Theory]
    [InlineData("second-sof", "SOF0")]
    [InlineData("second-soi", "SOI")]
    [InlineData("unknown", "marker 0x02")]
    public void Markers_after_a_scan_throw(string row, string marker)
    {
        var b = new JpegStreamBuilder().Soi().Dqt(0).Sof(0xC2, 8, 8, 8, (1, 1, 1, 0)).Dht(0, 0).Sos([(1, 0, 0)], ss: 0, se: 0);
        int offset = b.ToArray().Length;
        switch (row)
        {
            case "second-sof":
                b.Sof(0xC0, 8, 8, 8, (1, 1, 1, 0));
                break;
            case "second-soi":
                b.Soi();
                break;
            case "unknown":
                b.Raw(0xFF, 0x02);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row), row, null);
        }
        byte[] file = b.Eoi().ToArray();
        JpegHeaders headers = Read(file, stopAtFirstSos: true);
        var input = new JpegInput(file) { Position = headers.FirstScan.DataOffset };

        var ex = Assert.Throws<MalformedFileException>(() =>
            JpegMarkerReader.ReadNextScan(input, headers, new JpegWarnings(), default, out _)
        );
        Assert.Contains(marker, ex.Message, StringComparison.Ordinal);
        Assert.Contains($"at offset {offset}", ex.Message, StringComparison.Ordinal);
    }

    private static void AssertRefused(byte[] file, Type expected, string marker, int offset)
    {
        var ex = Assert.Throws(expected, () => Read(file));
        Assert.Contains(marker, ex.Message, StringComparison.Ordinal);
        Assert.Contains($"at offset {offset}", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dqt_16bit_in_an_8bit_frame_is_accepted()
    {
        int[] zigzag = [.. Enumerable.Range(0, 64).Select(i => 256 + i)];
        var file = new JpegStreamBuilder()
            .Soi()
            .Dqt(0, precision: 1, zigzag)
            .Sof(0xC0, 8, 8, 8, (1, 1, 1, 0))
            .Dht(0, 0)
            .Dht(1, 0)
            .Sos([(1, 0, 0)])
            .Eoi()
            .ToArray();

        ushort[] table = Read(file).QuantTables[0]!;

        Assert.Equal(256, table[0]);
        Assert.Equal(257, table[1]);
        Assert.Equal(258, table[8]);
        Assert.Equal(256 + 63, table[63]);
    }

    [Fact]
    public void Undefined_tables_0_and_1_get_the_standard_tables()
    {
        var file = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, 8, 8, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0))
            .Sos([(1, 0, 0), (2, 1, 1), (3, 1, 1)])
            .Eoi()
            .ToArray();

        JpegHeaders headers = Read(file);

        Assert.Equal(DcLuminanceBits, headers.HuffmanDc[0]!.Bits);
        Assert.Equal(DcValues, headers.HuffmanDc[0]!.Values);
        Assert.Equal(DcChrominanceBits, headers.HuffmanDc[1]!.Bits);
        Assert.Equal(DcValues, headers.HuffmanDc[1]!.Values);
        Assert.Equal(AcLuminanceBits, headers.HuffmanAc[0]!.Bits);
        Assert.Equal(162, headers.HuffmanAc[0]!.Values.Length);
        Assert.Equal((byte)0x01, headers.HuffmanAc[0]!.Values[0]);
        Assert.Equal((byte)0xfa, headers.HuffmanAc[0]!.Values[^1]);
        Assert.Equal(AcChrominanceBits, headers.HuffmanAc[1]!.Bits);
        Assert.Equal(162, headers.HuffmanAc[1]!.Values.Length);
        Assert.Equal((byte)0x00, headers.HuffmanAc[1]!.Values[0]);
        Assert.Null(headers.HuffmanDc[2]);
        Assert.Null(Read(file, stopAtFirstSos: true).HuffmanDc[0]);
    }

    [Fact]
    public void Checks_dimensions_before_allocation()
    {
        var narrow = new DecodeLimits { MaxWidth = 1_000, MaxHeight = 1_000 };
        foreach (
            var (width, height, limits) in new[]
            {
                (1_001, 1, narrow),
                (1, 1_001, narrow),
                (60_000, 60_000, DecodeLimits.Default),
            }
        )
        {
            // The tables come first so the reader's own segment buffers reach the hook before the frame header does.
            var file = new JpegStreamBuilder()
                .Soi()
                .Dqt(0)
                .Dht(0, 0)
                .Dht(1, 0)
                .Sof(0xC0, 8, width, height, (1, 1, 1, 0))
                .Sos([(1, 0, 0)])
                .Eoi()
                .ToArray();
            var requests = new List<long>();
            AllocationHook.Requested = requests.Add;
            try
            {
                Assert.Throws<ImageLimitExceededException>(() =>
                    JpegMarkerReader.ReadHeaders(new JpegInput(new CountingSource(file)), limits, stopAtFirstSos: false, default)
                );
            }
            finally
            {
                AllocationHook.Requested = null;
            }
            Assert.NotEmpty(requests);
            Assert.True(requests.Max() <= 64 * 1024, $"largest allocation {requests.Max()}");
        }
    }

    [Fact]
    public void Cancels_per_segment()
    {
        using var cts = new CancellationTokenSource();
        var builder = new JpegStreamBuilder().Soi().Dqt(0);
        int afterDqt = builder.Length;
        byte[] file = builder.Sof(0xC0, 8, 17, 9, Ycc420).Dht(0, 0).Dht(1, 0).Sos(YccScan).Eoi().ToArray();
        // Cancelled by the first read after the SOI: the walk ends before the segment after the DQT.
        var source = new CountingSource(
            file,
            onRead: offset =>
            {
                if (offset >= 2)
                    cts.Cancel();
            }
        );

        Assert.Throws<OperationCanceledException>(() =>
            JpegMarkerReader.ReadHeaders(new JpegInput(source), DecodeLimits.Default, stopAtFirstSos: true, cts.Token)
        );
        Assert.True(source.Furthest <= afterDqt, $"read to {source.Furthest}, past the DQT ending at {afterDqt}");
    }

    [Theory]
    [InlineData("zeros")]
    [InlineData("fill")]
    [InlineData("stuffed-pairs")]
    public void Cancels_while_skipping_bytes_before_a_marker(string payload)
    {
        using var cts = new CancellationTokenSource();
        byte[] skipped = new byte[200_000];
        if (payload == "fill")
            skipped.AsSpan().Fill(0xFF);
        else if (payload == "stuffed-pairs")
            for (int i = 0; i < skipped.Length; i += 2)
                skipped[i] = 0xFF;
        var builder = new JpegStreamBuilder().Soi().Dqt(0).Raw(skipped);
        byte[] file = builder.Sof(0xC0, 8, 17, 9, Ycc420).Dht(0, 0).Dht(1, 0).Sos(YccScan).Eoi().ToArray();
        var source = new CountingSource(
            file,
            onRead: offset =>
            {
                if (offset >= 10_000)
                    cts.Cancel();
            }
        );

        Assert.Throws<OperationCanceledException>(() =>
            JpegMarkerReader.ReadHeaders(new JpegInput(source), DecodeLimits.Default, stopAtFirstSos: true, cts.Token)
        );
        Assert.True(source.Furthest < 20_000, $"the skip ran on to {source.Furthest} after the cancel");
    }

    [Fact]
    public void Stops_at_first_sos_for_identify()
    {
        var builder = Baseline().Com("comment").Sos(YccScan);
        int sosEnd = builder.Length;
        var source = new CountingSource(builder.Raw(1, 2, 3, 4, 5, 6, 7, 8).Eoi().ToArray());

        var input = new JpegInput(source);
        JpegMarkerReader.ReadHeaders(input, DecodeLimits.Default, stopAtFirstSos: true, default);

        Assert.Equal(sosEnd, source.Furthest);
        Assert.Equal(sosEnd, input.BytesRead);
    }

    [Fact]
    public void Restart_interval_and_dac()
    {
        var file = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC9, 8, 8, 8, (1, 1, 1, 0))
            .Dri(7)
            .Dac((0, 1, 0x21), (1, 0, 5), (1, 15, 9))
            .Sos([(1, 0, 0)])
            .Eoi()
            .ToArray();

        JpegHeaders headers = Read(file);

        Assert.Equal(7, headers.RestartInterval);
        Assert.Equal((1, 2), (headers.ArithmeticConditioning.DcL[1], headers.ArithmeticConditioning.DcU[1]));
        Assert.Equal((0, 1), (headers.ArithmeticConditioning.DcL[0], headers.ArithmeticConditioning.DcU[0]));
        Assert.Equal(5, headers.ArithmeticConditioning.AcK[0]);
        Assert.Equal(9, headers.ArithmeticConditioning.AcK[15]);
        Assert.Equal(5, headers.ArithmeticConditioning.AcK[1]);
        Assert.True(headers.Frame.Arithmetic);
    }

    // Counts ReadAt calls and the furthest byte any of them read.
    private sealed class CountingSource(byte[] data, Action<long>? onRead = null) : IByteSource
    {
        public int Reads { get; private set; }
        public long Furthest { get; private set; }
        public long Length => data.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            Reads++;
            onRead?.Invoke(offset);
            int count = (int)Math.Max(0, Math.Min(destination.Length, data.Length - offset));
            data.AsSpan((int)offset, count).CopyTo(destination);
            Furthest = Math.Max(Furthest, offset + count);
            return count;
        }

        public void Dispose() { }
    }
}
