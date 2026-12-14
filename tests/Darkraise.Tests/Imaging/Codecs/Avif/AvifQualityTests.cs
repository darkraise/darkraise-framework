using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// quality-map.json: the base qindex libaom codes for each libavif quality 0-100 at tune=psnr, read back from the file
// libavif writes. Lossless and high-bit-depth stills through the codec's options.
public sealed class AvifQualityTests
{
    private const int Width = 64;
    private const int Height = 48;

    public static TheoryData<int> QualityCases => Av1Vectors.Indexes("quality-map");

    [Theory]
    [MemberData(nameof(QualityCases))]
    public void Quality_maps_like_libavif(int index)
    {
        JsonElement vector = Av1Vectors.Load("quality-map")[index];
        int quality = vector.GetProperty("in").GetProperty("quality").GetInt32();
        int expected = vector.GetProperty("out").GetProperty("base_qindex").GetInt32();

        Assert.Equal(expected, AvifQuality.QIndex(quality));
        Av1EncodeSettings settings = AvifCodec.Settings(PixelFormat.Rgb8, new AvifEncoderOptions { Quality = quality });
        Assert.Equal(expected, settings.BaseQIndex);
        Assert.Equal(expected == 0, settings.Lossless);
        Assert.Equal(6, settings.MatrixCoefficients);
    }

    [Fact]
    public void Quality_mapping_names_its_origin()
    {
        string root = Darkraise.Tests.Testing.Census.CallSiteCensus.RepositoryRoot();
        string[] lines = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", "Avif", "AvifQuality.cs"));

        Assert.Equal("// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/codec_aom.c", lines[0]);
        Assert.Contains(lines, line => line.Contains("aomQualityToQuantizer", StringComparison.Ordinal));
    }

    // A20: the identity matrix codes G, B and R as Y, Cb and Cr at qindex 0, so the reconstruction, and dav1d's decode
    // where the references are built, converts back to the source exactly.
    [Theory]
    [InlineData(6)]
    [InlineData(9)]
    public void Lossless_rgb_exact(int speed)
    {
        using PixelBuffer source = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgb8);
        Photograph(source);
        var options = new AvifEncoderOptions { Lossless = true, Speed = speed };

        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(source)], options, CancellationToken.None);

        Av1Picture colour = result.Colour[0];
        Assert.Equal(Av1ChromaLayout.Y444, colour.Layout);
        Assert.Equal(8, colour.Y.BitDepth);
        AssertIdentity(source, colour.Y.Samples, colour.U!.Samples, colour.V!.Samples);

        string? tool = AvifContainerTests.ReferenceTool();
        if (tool is null)
            Assert.Skip("the AVIF references are not built (python3 tools/conformance/avif_build.py)");
        string directory = Directory.CreateTempSubdirectory("darkraise-avif-lossless-").FullName;
        try
        {
            string avif = Path.Combine(directory, "lossless.avif");
            string y4m = Path.Combine(directory, "lossless.y4m");
            File.WriteAllBytes(avif, result.File);
            AvifContainerTests.Run(tool, ["decode", avif, "--decoder", "dav1d", "--out", y4m]);
            byte[] decoded = File.ReadAllBytes(y4m);
            int header = Array.IndexOf(decoded, (byte)'\n') + 1;
            Assert.StartsWith("YUV4MPEG2 W64 H48 ", Encoding.ASCII.GetString(decoded, 0, header), StringComparison.Ordinal);
            Assert.Equal("FRAME\n", Encoding.ASCII.GetString(decoded, header, 6));
            int plane = Width * Height;
            ReadOnlySpan<byte> samples = decoded.AsSpan(header + 6, 3 * plane);
            AssertIdentity(source, Widen(samples[..plane]), Widen(samples.Slice(plane, plane)), Widen(samples[(2 * plane)..]));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // 16-bit input codes BitDepth bits in each layout, and its reconstruction keeps the source's detail: every plane is
    // within 32 dB of the converted source at quality 70. The round trip's hbd cases hold both decoders to it.
    [Theory]
    [InlineData(10, "420")]
    [InlineData(10, "422")]
    [InlineData(10, "444")]
    [InlineData(10, "mono")]
    [InlineData(12, "420")]
    [InlineData(12, "422")]
    [InlineData(12, "444")]
    [InlineData(12, "mono")]
    public void High_bit_depth(int depth, string layout)
    {
        bool gray = layout == "mono";
        using PixelBuffer source = PixelBuffer.Allocate(Width, Height, gray ? PixelFormat.Gray16 : PixelFormat.Rgb16);
        Photograph(source);
        var options = new AvifEncoderOptions
        {
            Quality = 70,
            BitDepth = depth,
            Subsampling = layout switch
            {
                "420" => ChromaSubsampling.Y420,
                "422" => ChromaSubsampling.Y422,
                _ => ChromaSubsampling.Y444,
            },
        };

        (Av1Picture converted, _, _) = AvifColourInput.ToPicture(source, options);
        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(source)], options, CancellationToken.None);

        Av1Picture colour = result.Colour[0];
        Assert.Equal(converted.Layout, colour.Layout);
        Assert.Equal(
            layout switch
            {
                "mono" => Av1ChromaLayout.Mono,
                "420" => Av1ChromaLayout.Y420,
                "422" => Av1ChromaLayout.Y422,
                _ => Av1ChromaLayout.Y444,
            },
            colour.Layout
        );
        foreach (
            (Av1Plane? expected, Av1Plane? actual) in new[]
            {
                (converted.Y, colour.Y),
                (converted.U, colour.U),
                (converted.V, colour.V),
            }
        )
        {
            if (expected is null)
            {
                Assert.Null(actual);
                continue;
            }

            Assert.Equal(depth, actual!.BitDepth);
            double psnr = Psnr(expected.Samples, actual.Samples, depth);
            Assert.True(psnr >= 32, $"{depth}-bit {layout}: a plane's PSNR is {psnr:F2} dB.");
        }
    }

    private static void AssertIdentity(PixelBuffer source, ReadOnlySpan<ushort> y, ReadOnlySpan<ushort> u, ReadOnlySpan<ushort> v)
    {
        for (int j = 0; j < Height; j++)
        {
            ReadOnlySpan<byte> row = source.GetRow(0, j);
            for (int i = 0; i < Width; i++)
            {
                int at = j * Width + i;
                Assert.True(
                    v[at] == row[3 * i] && y[at] == row[3 * i + 1] && u[at] == row[3 * i + 2],
                    $"pixel ({i}, {j}) differs from the source"
                );
            }
        }
    }

    private static ushort[] Widen(ReadOnlySpan<byte> samples)
    {
        var wide = new ushort[samples.Length];
        for (int i = 0; i < samples.Length; i++)
            wide[i] = samples[i];
        return wide;
    }

    private static double Psnr(ushort[] expected, ushort[] actual, int depth)
    {
        double sum = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            double d = expected[i] - actual[i];
            sum += d * d;
        }

        double peak = (1 << depth) - 1;
        return sum == 0 ? double.PositiveInfinity : 10 * Math.Log10(peak * peak * expected.Length / sum);
    }

    // Smooth shading with a hard-edged window and seeded grain, at the buffer's depth.
    private static void Photograph(PixelBuffer image)
    {
        var random = new Random(7);
        int channels = image.Format.ChannelCount;
        bool wide = image.Format.SampleType == SampleType.UInt16;
        double maximum = wide ? ushort.MaxValue : byte.MaxValue;
        for (int y = 0; y < image.Height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            Span<ushort> wideRow = MemoryMarshal.Cast<byte, ushort>(row);
            for (int x = 0; x < image.Width; x++)
            {
                bool window = x is > 30 and < 48 && y is > 8 and < 30;
                for (int c = 0; c < channels; c++)
                {
                    double shade = window ? 0.8 - c * 0.1 : 0.5 + 0.3 * Math.Sin((x + c * 9) / 11.0) * Math.Cos(y / 13.0);
                    int value = (int)Math.Clamp(Math.Round(shade * maximum + random.Next(-6, 7) * (maximum / 255)), 0, maximum);
                    if (wide)
                        wideRow[x * channels + c] = (ushort)value;
                    else
                        row[x * channels + c] = (byte)value;
                }
            }
        }
    }
}
