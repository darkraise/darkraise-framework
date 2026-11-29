using System.IO.Compression;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class RegionDecodeTests
{
    private const int W = 37;
    private const int H = 29;

    private static readonly IImageCodec Codec = new PngCodec();

    public static TheoryData<string, int, int, int, int> Cases()
    {
        var data = new TheoryData<string, int, int, int, int>();
        foreach (string image in new[] { "rgba8", "gray16-interlaced", "palette" })
        {
            data.Add(image, 0, 0, 1, 1);
            data.Add(image, 36, 28, 1, 1);
            data.Add(image, 0, 0, 37, 29);
            data.Add(image, 0, 10, 37, 1);
            data.Add(image, 20, 0, 1, 29);
            data.Add(image, 5, 7, 13, 11);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void PngRegion_EqualsTheSameRectangleOfAFullDecode(string image, int x, int y, int width, int height)
    {
        byte[] file = Small(image);
        using var full = new BufferSink();
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), full, CancellationToken.None);
        using PixelBuffer whole = full.TakeBuffer();

        using PixelBuffer region = Codec.DecodeRegion(
            ByteSource.FromMemory(file),
            0,
            new RectI(x, y, width, height),
            DecodeLimits.Default,
            CancellationToken.None
        );

        Assert.Equal(width, region.Width);
        Assert.Equal(height, region.Height);
        Assert.Equal(whole.Format, region.Format);
        int bpp = whole.Format.BytesPerPixel(0);
        for (int r = 0; r < height; r++)
            Assert.Equal(whole.GetRow(0, y + r).Slice(x * bpp, width * bpp).ToArray(), region.GetRow(0, r).ToArray());
    }

    [Fact]
    public void RegionOutsideTheImage_Throws()
    {
        byte[] file = Small("rgba8");

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.DecodeRegion(
                ByteSource.FromMemory(file),
                0,
                new RectI(30, 20, 10, 10),
                DecodeLimits.Default,
                CancellationToken.None
            )
        );
        Assert.Throws<ArgumentException>(() =>
            Codec.DecodeRegion(
                ByteSource.FromMemory(file),
                0,
                new RectI(3, 3, 0, 5),
                DecodeLimits.Default,
                CancellationToken.None
            )
        );
    }

    [Fact]
    public void RegionOfALargePng_StaysInABand()
    {
        const int Size = 8000;
        byte[] file = LargeRgba8(Size);
        var region = new RectI(3950, 3950, 100, 100);
        int largest = 0;
        long sum = 0;
        PixelBuffer result;
        CodecBuffers.AcquiredForTests = length =>
        {
            largest = Math.Max(largest, length);
            sum += length;
        };
        try
        {
            result = Codec.DecodeRegion(ByteSource.FromMemory(file), 0, region, DecodeLimits.Default, CancellationToken.None);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        using (result)
        {
            Assert.True(largest <= 8_388_608, $"The largest buffer was {largest} bytes.");
            Assert.True(sum < 16_777_216, $"The buffers summed to {sum} bytes.");
            for (int r = 0; r < region.Height; r++)
            {
                Span<byte> row = result.GetRow(0, r);
                for (int c = 0; c < region.Width; c++)
                {
                    for (int channel = 0; channel < 4; channel++)
                        Assert.Equal(Sample(region.X + c, region.Y + r, channel), row[(c * 4) + channel]);
                }
            }
        }
    }

    private static byte[] Small(string image) =>
        image switch
        {
            "rgba8" => PngFixture.Encode(W, H, 8, 6, false, PngFixture.Samples(W, H, 8, 6)),
            "gray16-interlaced" => PngFixture.Encode(W, H, 16, 0, true, PngFixture.Samples(W, H, 16, 0)),
            _ => PngFixture.Encode(W, H, 8, 3, false, PngFixture.Samples(W, H, 8, 3), palette: PngFixture.PaletteFor(3, 8)),
        };

    private static byte Sample(int x, int y, int channel) => (byte)((x * 3) + (y * 5) + (channel * 64));

    // Streamed row by row (filter 0) so the test never holds the 256 MB of raw scanlines, and split into 64 KiB IDAT
    // chunks as real encoders write them.
    private static byte[] LargeRgba8(int size)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] row = new byte[1 + (size * 4)];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    for (int channel = 0; channel < 4; channel++)
                        row[1 + (x * 4) + channel] = Sample(x, y, channel);
                }
                zlib.Write(row);
            }
        }
        byte[] data = compressed.ToArray();
        var chunks = new List<byte[]> { PngFixture.Ihdr(size, size, 8, 6) };
        for (int offset = 0; offset < data.Length; offset += 65536)
            chunks.Add(PngFixture.Chunk("IDAT", data[offset..Math.Min(data.Length, offset + 65536)]));
        chunks.Add(PngFixture.Iend());
        return PngFixture.File([.. chunks]);
    }
}
