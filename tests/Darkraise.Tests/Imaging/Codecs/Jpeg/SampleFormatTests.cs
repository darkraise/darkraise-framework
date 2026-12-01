using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class SampleFormatTests
{
    // DC categories 0-15 (every 12-bit difference) as five-bit codes; the all-ones code stays unused.
    private static readonly JpegHuffmanSpec Dc = new(
        [0, 0, 0, 0, 16, .. new byte[11]],
        [.. Enumerable.Range(0, 16).Select(v => (byte)v)]
    );

    private static readonly JpegHuffmanSpec Ac = JpegHuffmanSpec.AcLuminance;

    private static readonly byte[] AdobeCmyk = Adobe(0);

    private static byte[] Adobe(int transform) =>
        [(byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, (byte)transform];

    // One 8x8 MCU of 1x1 components, each block flat at its sample: with every quantizer 1, the IDCT gives
    // centre + DC / 8, so a DC of (sample - centre) * 8 is exact.
    private static byte[] Flat(int precision, byte[]? app14, params int[] samples)
    {
        int centre = 1 << (precision - 1);
        var builder = new JpegStreamBuilder().Soi();
        if (app14 is not null)
            builder.App(14, app14);
        return builder
            .Dqt(0)
            .Sof(
                precision == 8 ? 0xC0 : 0xC1,
                precision,
                8,
                8,
                [.. Enumerable.Range(1, samples.Length).Select(id => (id, 1, 1, 0))]
            )
            .Dht(0, 0, Dc)
            .Dht(1, 0, Ac)
            .Sos([.. Enumerable.Range(1, samples.Length).Select(id => (id, 0, 0))])
            .HuffmanBlocks(Dc, Ac, [.. samples.Select(s => DcBlock((s - centre) * 8))])
            .Eoi()
            .ToArray();
    }

    private static short[] DcBlock(int dc)
    {
        var block = new short[64];
        block[0] = (short)dc;
        return block;
    }

    private static (NativeSink Sink, ImageInfo Info) Decode(byte[] file)
    {
        var sink = new NativeSink();
        ImageInfo info = new JpegCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);
        return (sink, info);
    }

    private static ushort[] Wide(NativeSink sink) => MemoryMarshal.Cast<byte, ushort>(sink.Pixels.ToArray()).ToArray();

    private static ushort Replicate12(int v) => (ushort)((v << 4) | (v >> 8));

    [Theory]
    [InlineData(0x800, 0x8008)]
    [InlineData(0x900, 0x9009)]
    public void Twelve_bit_widened(int sample, int expected)
    {
        (NativeSink sink, ImageInfo info) = Decode(Flat(12, null, sample));

        Assert.Equal(12, info.BitsPerSample);
        Assert.Equal(PixelFormat.Gray16, sink.Header!.Format);
        Assert.All(Wide(sink), v => Assert.Equal((ushort)expected, v));
        Assert.Equal(64, Wide(sink).Length);
    }

    [Fact]
    public void Twelve_bit_ycbcr_converted()
    {
        int[] stored = [0x900, 0x700, 0xA00];

        (NativeSink sink, _) = Decode(Flat(12, null, stored));

        Assert.Equal(PixelFormat.Rgb16, sink.Header!.Format);
        var rgb = new ushort[3];
        JpegColor.YCbCrToRgb([(ushort)stored[0]], [(ushort)stored[1]], [(ushort)stored[2]], rgb, 1, RgbLayout.Rgb, 12);
        ushort[] pixels = Wide(sink);
        Assert.Equal([Replicate12(rgb[0]), Replicate12(rgb[1]), Replicate12(rgb[2])], pixels[..3]);
        Assert.NotEqual(Replicate12(stored[0]), pixels[0]);
    }

    [Fact]
    public void Cmyk_with_app14_inverted()
    {
        (NativeSink sink, _) = Decode(Flat(8, AdobeCmyk, 10, 20, 30, 40));

        Assert.Equal(ColorModel.Cmyk, sink.Header!.Format.ColorModel);
        Assert.Equal(SampleType.UInt8, sink.Header.Format.SampleType);
        Assert.True(sink.Header.Format.Inverted);
        Assert.Equal(64 * 4, sink.Pixels.Count);
        for (int i = 0; i < 64; i++)
            Assert.Equal(new byte[] { 10, 20, 30, 40 }, sink.Pixels.GetRange(i * 4, 4));
    }

    [Fact]
    public void Cmyk_without_app14()
    {
        (NativeSink sink, _) = Decode(Flat(8, null, 10, 20, 30, 40));

        Assert.Equal(PixelFormat.Cmyk8, sink.Header!.Format);
        Assert.False(sink.Header.Format.Inverted);
        Assert.Equal(new byte[] { 10, 20, 30, 40 }, sink.Pixels.GetRange(0, 4));
        Assert.Equal(new byte[] { 10, 20, 30, 40 }, sink.Pixels.GetRange(63 * 4, 4));
    }

    [Fact]
    public void Ycck_converted()
    {
        byte[] stored = [100, 150, 90, 40];

        (NativeSink sink, _) = Decode(Flat(8, Adobe(2), [.. stored.Select(b => (int)b)]));

        Assert.True(sink.Header!.Format.Inverted);
        var expected = new byte[4];
        JpegColor.YcckToCmyk([stored[0]], [stored[1]], [stored[2]], [stored[3]], expected, 1);
        Assert.NotEqual(stored, expected);
        Assert.Equal(expected, sink.Pixels.GetRange(0, 4));
        Assert.Equal(expected, sink.Pixels.GetRange(63 * 4, 4));
    }

    [Fact]
    public void Twelve_bit_cmyk_is_cmyk16()
    {
        int[] stored = [0x100, 0x800, 0xABC, 0xFFF];

        (NativeSink sink, ImageInfo info) = Decode(Flat(12, null, stored));

        Assert.Equal(PixelFormat.Cmyk16, sink.Header!.Format);
        Assert.Equal(12, info.BitsPerSample);
        Assert.Equal([.. stored.Select(Replicate12)], Wide(sink)[..4]);
    }

    [Fact]
    public void Refuses_lossless_ycck()
    {
        byte[] lossless = [0, 0, 0, 0, 17, .. new byte[11]];
        var table = new JpegHuffmanSpec(lossless, [.. Enumerable.Range(0, 17).Select(v => (byte)v)]);
        var builder = new JpegStreamBuilder().Soi().App(14, Adobe(2));
        int sofOffset = builder.Length;
        byte[] file = builder
            .Sof(0xC3, 8, 1, 1, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0), (4, 1, 1, 0))
            .Dht(0, 0, table)
            .Sos([(1, 0, 0), (2, 0, 0), (3, 0, 0), (4, 0, 0)], ss: 1, se: 0)
            .LosslessDifferences(table, 0, 0, 0, 0, 0)
            .Eoi()
            .ToArray();

        var ex = Assert.Throws<UnsupportedFormatException>(() => Decode(file));
        Assert.StartsWith($"SOF3 at offset {sofOffset}:", ex.Message);
        Assert.Contains("YCCK needs a colour conversion", ex.Message);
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
