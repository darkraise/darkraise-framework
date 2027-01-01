using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class LosslessDecodeTests
{
    // Every difference category 0-16 has a five-bit code.
    private static readonly JpegHuffmanSpec Table = new(
        [0, 0, 0, 0, 17, .. new byte[11]],
        [.. Enumerable.Range(0, 17).Select(v => (byte)v)]
    );

    private static JpegStreamBuilder Frame(
        int precision,
        int width,
        int height,
        params (int Id, int H, int V, int Q)[] components
    ) => new JpegStreamBuilder().Soi().Sof(0xC3, precision, width, height, components).Dht(0, 0, Table);

    private static byte[] Gray(int precision, int width, int height, int predictor, int pt, int[] differences) =>
        Frame(precision, width, height, (1, 1, 1, 0))
            .Sos([(1, 0, 0)], ss: predictor, se: 0, al: pt)
            .LosslessDifferences(Table, 0, differences)
            .Eoi()
            .ToArray();

    // Raised limits let the size through, but no array holds the plane.
    [Fact]
    public void A_plane_that_no_array_holds_is_a_limit()
    {
        var limits = new DecodeLimits { MaxPixels = long.MaxValue, MaxDecompressedBytes = long.MaxValue };
        using var source = ByteSource.FromMemory(Gray(16, 50_000, 50_000, 1, 0, [0]));

        Assert.Throws<ImageLimitExceededException>(() =>
            new JpegCodec().Decode(source, new DecodeRequest { Limits = limits }, new NativeSink(), CancellationToken.None)
        );
    }

    // jdlossls.c: the first row predicts from the left, starting at 2^(P-Pt-1); every later row starts from the sample
    // above; the rest use the scan's predictor over Ra (left), Rb (above) and Rc (above left).
    private static int[] Undifference(int predictor, int width, int height, int precision, int pt, int[] differences)
    {
        var s = new int[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int prediction;
                if (y == 0)
                    prediction = x == 0 ? 1 << (precision - pt - 1) : s[x - 1];
                else if (x == 0)
                    prediction = s[(y - 1) * width];
                else
                {
                    int ra = s[(y * width) + x - 1];
                    int rb = s[((y - 1) * width) + x];
                    int rc = s[((y - 1) * width) + x - 1];
                    prediction = predictor switch
                    {
                        1 => ra,
                        2 => rb,
                        3 => rc,
                        4 => ra + rb - rc,
                        5 => ra + ((rb - rc) >> 1),
                        6 => rb + ((ra - rc) >> 1),
                        _ => (ra + rb) >> 1,
                    };
                }
                s[(y * width) + x] = (prediction + differences[(y * width) + x]) & 0xFFFF;
            }
        }
        return s;
    }

    private static NativeSink Decode(byte[] file, DecodeRequest? request = null, CancellationToken ct = default)
    {
        var sink = new NativeSink();
        new JpegCodec().Decode(ByteSource.FromMemory(file), request ?? new DecodeRequest(), sink, ct);
        return sink;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Predictors(int predictor)
    {
        // Mixed signs and sizes, so Ra, Rb and Rc differ and every predictor gives a different image.
        int[] differences = [.. Enumerable.Range(0, 16).Select(i => ((i * 37) % 23) - 11)];
        Assert.Equal(
            7,
            Enumerable.Range(1, 7).Select(p => string.Join(',', Undifference(p, 4, 4, 8, 0, differences))).Distinct().Count()
        );
        byte[] file = Gray(8, 4, 4, predictor, 0, differences);

        NativeSink sink = Decode(file);

        Assert.Equal(PixelFormat.Gray8, sink.Header!.Format);
        int[] expected = Undifference(predictor, 4, 4, 8, 0, differences);
        Assert.Equal(expected, sink.Pixels.Select(b => (int)b));
    }

    [Fact]
    public void Point_transform()
    {
        byte[] file = Gray(8, 3, 3, 4, 2, [.. Enumerable.Repeat(1, 9)]);

        NativeSink sink = Decode(file);

        int[] expected = [.. Undifference(4, 3, 3, 8, 2, [.. Enumerable.Repeat(1, 9)]).Select(v => v << 2)];
        Assert.Equal(expected, sink.Pixels.Select(b => (int)b));
        Assert.Equal(132, sink.Pixels[0]);
    }

    [Theory]
    [InlineData(2, 1, 0x55)]
    [InlineData(12, 0xABC, 0xABCA)]
    [InlineData(16, 0xABCD, 0xABCD)]
    public void Precision_widening(int precision, int sample, int expected)
    {
        byte[] file = Gray(precision, 1, 1, 1, 0, [sample - (1 << (precision - 1))]);

        var sink = new NativeSink();
        ImageInfo info = new JpegCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);

        Assert.Equal(precision, info.BitsPerSample);
        if (precision <= 8)
        {
            Assert.Equal(PixelFormat.Gray8, sink.Header!.Format);
            Assert.Equal([(byte)expected], sink.Pixels);
        }
        else
        {
            Assert.Equal(PixelFormat.Gray16, sink.Header!.Format);
            Assert.Equal([(ushort)expected], MemoryMarshal.Cast<byte, ushort>(sink.Pixels.ToArray()).ToArray());
        }
    }

    [Fact]
    public void Refuses_converted_high_precision()
    {
        byte[] jfif = [(byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 2, 0, 0, 1, 0, 1, 0, 0];
        var builder = new JpegStreamBuilder().Soi().App(0, jfif);
        int sofOffset = builder.LastOffset + 4 + jfif.Length;
        byte[] ycc = builder
            .Sof(0xC3, 16, 1, 1, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0))
            .Dht(0, 0, Table)
            .Sos([(1, 0, 0), (2, 0, 0), (3, 0, 0)], ss: 1, se: 0)
            .LosslessDifferences(Table, 0, 0, 0, 0)
            .Eoi()
            .ToArray();

        var ex = Assert.Throws<UnsupportedFormatException>(() => Decode(ycc));
        Assert.StartsWith($"SOF3 at offset {sofOffset}:", ex.Message);

        // Adobe APP14 with transform 0: RGB, which needs no conversion.
        byte[] adobe = [(byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, 0];
        byte[] rgb = new JpegStreamBuilder()
            .Soi()
            .App(14, adobe)
            .Sof(0xC3, 16, 1, 1, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0))
            .Dht(0, 0, Table)
            .Sos([(1, 0, 0), (2, 0, 0), (3, 0, 0)], ss: 1, se: 0)
            .LosslessDifferences(Table, 0, 1, 2, 3)
            .Eoi()
            .ToArray();

        NativeSink sink = Decode(rgb);
        Assert.Equal(PixelFormat.Rgb16, sink.Header!.Format);
        Assert.Equal(new ushort[] { 0x8001, 0x8002, 0x8003 }, MemoryMarshal.Cast<byte, ushort>(sink.Pixels.ToArray()).ToArray());
    }

    [Fact]
    public void Ignores_TargetSize()
    {
        byte[] file = Gray(8, 16, 16, 1, 0, new int[256]);

        NativeSink sink = Decode(file, new DecodeRequest { TargetSize = new SizeI(1, 1) });

        Assert.Equal(new SizeI(16, 16), sink.Header!.Size);
        Assert.Equal(256, sink.Pixels.Count);
    }

    [Fact]
    public void Cancels_per_mcu_row()
    {
        byte[] file = Gray(8, 16, 64, 1, 0, new int[16 * 64]);
        using var cts = new CancellationTokenSource();
        var calls = new List<string>();
        JpegTestHooks.OnMcuRow = stage =>
        {
            calls.Add(stage);
            if (stage == "lossless")
                cts.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => Decode(file, ct: cts.Token));
        }
        finally
        {
            JpegTestHooks.OnMcuRow = null;
        }

        Assert.Equal(["lossless"], calls);
    }

    [Fact]
    public void Restart_starts_a_first_row()
    {
        byte[] file = Frame(8, 3, 3, (1, 1, 1, 0))
            .Dri(3)
            .Sos([(1, 0, 0)], ss: 1, se: 0)
            .LosslessDifferences(Table, 3, [.. Enumerable.Repeat(1, 9)])
            .Eoi()
            .ToArray();

        NativeSink sink = Decode(file);

        // Each MCU row is its own restart interval, so every row predicts from the left starting at 128.
        Assert.Equal(new byte[] { 129, 130, 131, 129, 130, 131, 129, 130, 131 }, sink.Pixels);
    }

    [Fact]
    public void Refuses_restart_interval_inside_an_mcu_row()
    {
        var builder = Frame(8, 3, 1, (1, 1, 1, 0)).Dri(2);
        int sosOffset = builder.LastOffset + 6;
        byte[] file = builder.Sos([(1, 0, 0)], ss: 1, se: 0).LosslessDifferences(Table, 2, 1, 1, 1).Eoi().ToArray();

        var ex = Assert.Throws<MalformedFileException>(() => Decode(file));
        Assert.StartsWith($"SOS at offset {sosOffset}:", ex.Message);
    }

    [Fact]
    public void Box_upsamples_subsampled_components()
    {
        // Component ids 1, 2, 3 with no JFIF or Adobe marker are RGB in a lossless frame.
        byte[] file = Frame(8, 2, 2, (1, 2, 2, 0), (2, 1, 1, 0), (3, 1, 1, 0))
            .Sos([(1, 0, 0), (2, 0, 0), (3, 0, 0)], ss: 1, se: 0)
            .LosslessDifferences(Table, 0, 1, 2, 3, 4, 10, -10)
            .Eoi()
            .ToArray();

        NativeSink sink = Decode(file);

        Assert.Equal(PixelFormat.Rgb8, sink.Header!.Format);
        Assert.Equal(new byte[] { 129, 138, 118, 131, 138, 118, 132, 138, 118, 136, 138, 118 }, sink.Pixels);
    }

    [Fact]
    public void Decodes_one_scan_per_component()
    {
        byte[] file = Frame(8, 2, 1, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0))
            .Sos([(1, 0, 0)], ss: 1, se: 0)
            .LosslessDifferences(Table, 0, 1, 1)
            .Sos([(2, 0, 0)], ss: 1, se: 0)
            .LosslessDifferences(Table, 0, 2, 2)
            .Sos([(3, 0, 0)], ss: 1, se: 0)
            .LosslessDifferences(Table, 0, 3, 3)
            .Eoi()
            .ToArray();

        NativeSink sink = Decode(file);

        Assert.Equal(new byte[] { 129, 130, 131, 130, 132, 134 }, sink.Pixels);
    }

    [Fact]
    public void Refuses_arithmetic_lossless()
    {
        // libjpeg-turbo 3.1.4.1 has no arithmetic lossless decoder (jdmaster.c, JERR_ARITH_NOTIMPL).
        var builder = new JpegStreamBuilder().Soi().Sof(0xCB, 8, 4, 4, (1, 1, 1, 0));
        int sofOffset = builder.LastOffset;
        byte[] file = builder.Sos([(1, 0, 0)], ss: 1, se: 0).Raw(0x00, 0x00).Eoi().ToArray();

        var ex = Assert.Throws<UnsupportedFormatException>(() => Decode(file));
        Assert.Equal($"SOF11 at offset {sofOffset}: arithmetic lossless decoding is not supported.", ex.Message);
    }

    private sealed class NativeSink : IPixelSink
    {
        public ImageHeader? Header { get; private set; }
        public List<byte> Pixels { get; } = [];

        public void Begin(ImageHeader header) => Header = header;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            int rowBytes = Header!.Format.MinStride(0, Header.Extent.Width);
            for (int r = 0; r < rowCount; r++)
                Pixels.AddRange(rows.Slice(r * stride, rowBytes));
        }
    }
}
