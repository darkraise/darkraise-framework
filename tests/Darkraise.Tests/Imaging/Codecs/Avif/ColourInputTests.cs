using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

public sealed class ColourInputTests
{
    public static TheoryData<string, string, int, string> Rgb2YuvCases
    {
        get
        {
            var data = new TheoryData<string, string, int, string>();
            foreach (JsonElement vector in Av1Vectors.Load("rgb2yuv"))
            {
                JsonElement input = vector.GetProperty("in");
                // The encoder codes the identity matrix in full range whatever FullRange says (AvifItemsTests'
                // Lossless_and_identity_stay_full_range), so libavif's limited-range identity rows are never reached.
                if (
                    MatrixName(input.GetProperty("matrix").GetInt32()) == "Identity"
                    && input.GetProperty("range").GetString() == "limited"
                )
                    continue;
                data.Add(
                    MatrixName(input.GetProperty("matrix").GetInt32()),
                    input.GetProperty("range").GetString()!,
                    input.GetProperty("depth").GetInt32(),
                    input.GetProperty("layout").GetString()!
                );
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Rgb2YuvCases))]
    public void Matches_libavif_rgb_to_yuv(string matrix, string range, int depth, string layout)
    {
        JsonElement vector = Av1Vectors
            .Load("rgb2yuv")
            .Single(v =>
            {
                JsonElement input = v.GetProperty("in");
                return MatrixName(input.GetProperty("matrix").GetInt32()) == matrix
                    && input.GetProperty("range").GetString() == range
                    && input.GetProperty("depth").GetInt32() == depth
                    && input.GetProperty("layout").GetString() == layout;
            });
        JsonElement input = vector.GetProperty("in");
        bool mono = layout == "mono";
        bool wide = input.GetProperty("rgb_depth").GetInt32() == 16;
        PixelFormat format =
            mono ? (wide ? PixelFormat.Gray16 : PixelFormat.Gray8)
            : wide ? PixelFormat.Rgba16
            : PixelFormat.Rgba8;
        using PixelBuffer buffer = Fill(
            input.GetProperty("width").GetInt32(),
            input.GetProperty("height").GetInt32(),
            format,
            Ints(input.GetProperty("pixels"))
        );
        var options = new AvifEncoderOptions
        {
            Matrix = Enum.Parse<AvifMatrix>(matrix),
            FullRange = range == "full",
            BitDepth = wide ? depth : null,
            Subsampling = layout switch
            {
                "420" => ChromaSubsampling.Y420,
                "422" => ChromaSubsampling.Y422,
                _ => ChromaSubsampling.Y444,
            },
        };

        (Av1Picture colour, Av1Plane? alpha, Av1EncodeSettings settings) = AvifColourInput.ToPicture(buffer, options);

        JsonElement output = vector.GetProperty("out");
        Assert.Equal(depth, settings.BitDepth);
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
        Assert.Equal(Ints(output.GetProperty("y")), colour.Y.Samples.Select(s => (int)s));
        if (mono)
        {
            Assert.Null(colour.U);
            Assert.Null(alpha);
            return;
        }

        Assert.Equal(Ints(output.GetProperty("u")), colour.U!.Samples.Select(s => (int)s));
        Assert.Equal(Ints(output.GetProperty("v")), colour.V!.Samples.Select(s => (int)s));
        Assert.NotNull(alpha);
        Assert.Equal(Ints(output.GetProperty("a")), alpha.Samples.Select(s => (int)s));
    }

    [Fact]
    public void Gray_is_monochrome()
    {
        foreach (PixelFormat format in new[] { PixelFormat.Gray8, PixelFormat.Gray16 })
        {
            using PixelBuffer gray = PixelBuffer.Allocate(5, 3, format);
            foreach (ChromaSubsampling subsampling in Enum.GetValues<ChromaSubsampling>())
            {
                (Av1Picture picture, Av1Plane? alpha, Av1EncodeSettings settings) = AvifColourInput.ToPicture(
                    gray,
                    new AvifEncoderOptions { Subsampling = subsampling }
                );
                Assert.Equal(Av1ChromaLayout.Mono, picture.Layout);
                Assert.Equal(Av1ChromaLayout.Mono, settings.Layout);
                Assert.Null(picture.U);
                Assert.Null(picture.V);
                Assert.Null(alpha);
            }
        }

        using PixelBuffer rgb = PixelBuffer.Allocate(5, 3, PixelFormat.Rgb8);
        (Av1Picture lossless, _, Av1EncodeSettings losslessSettings) = AvifColourInput.ToPicture(
            rgb,
            new AvifEncoderOptions
            {
                Lossless = true,
                Matrix = AvifMatrix.Bt709,
                Subsampling = ChromaSubsampling.Y420,
            }
        );
        Assert.Equal(0, losslessSettings.MatrixCoefficients);
        Assert.Equal(Av1ChromaLayout.Y444, lossless.Layout);
        Assert.Equal(5, lossless.U!.Width);

        (Av1Picture identity, _, Av1EncodeSettings identitySettings) = AvifColourInput.ToPicture(
            rgb,
            new AvifEncoderOptions { Matrix = AvifMatrix.Identity, Subsampling = ChromaSubsampling.Y420 }
        );
        Assert.Equal(0, identitySettings.MatrixCoefficients);
        Assert.Equal(Av1ChromaLayout.Y444, identity.Layout);
    }

    // AV1 refuses the identity matrix with subsampled (here absent) chroma; avifenc resets it to BT.601 for 4:0:0.
    [Theory]
    [InlineData("Gray8", false)]
    [InlineData("Gray16", false)]
    [InlineData("Gray16", true)]
    public void Gray_input_codes_the_identity_matrix_as_bt601(string format, bool lossless)
    {
        var options = new AvifEncoderOptions { Matrix = AvifMatrix.Identity, Lossless = lossless };
        PixelFormat pixelFormat = format == "Gray8" ? PixelFormat.Gray8 : PixelFormat.Gray16;
        Av1EncodeSettings settings = AvifCodec.Settings(pixelFormat, options);
        Assert.Equal(6, settings.MatrixCoefficients);
        Assert.Equal(Av1ChromaLayout.Mono, settings.Layout);

        PixelBuffer gray = PixelBuffer.Allocate(9, 5, pixelFormat);
        using var output = new MemoryStream();
        new AvifCodec().Encode([new Darkraise.Imaging.Codecs.EncodeFrame(gray, TimeSpan.Zero)], output, options, default);
        Assert.True(output.Length > 0);
    }

    [Theory]
    [InlineData("Rgb8", null, 8)]
    [InlineData("Rgb8", 10, 8)]
    [InlineData("Rgba8", 12, 8)]
    [InlineData("Gray8", 12, 8)]
    [InlineData("Rgb16", null, 10)]
    [InlineData("Rgba16", 10, 10)]
    [InlineData("Rgb16", 12, 12)]
    [InlineData("Rgb16", 8, 8)]
    [InlineData("Gray16", null, 10)]
    [InlineData("Gray16", 12, 12)]
    public void Depth_selection(string formatName, int? bitDepth, int expected)
    {
        PixelFormat format = formatName switch
        {
            "Rgb8" => PixelFormat.Rgb8,
            "Rgba8" => PixelFormat.Rgba8,
            "Gray8" => PixelFormat.Gray8,
            "Rgb16" => PixelFormat.Rgb16,
            "Rgba16" => PixelFormat.Rgba16,
            _ => PixelFormat.Gray16,
        };
        using PixelBuffer buffer = PixelBuffer.Allocate(3, 2, format);

        (Av1Picture picture, Av1Plane? alpha, Av1EncodeSettings settings) = AvifColourInput.ToPicture(
            buffer,
            new AvifEncoderOptions { BitDepth = bitDepth }
        );

        Assert.Equal(expected, settings.BitDepth);
        Assert.Equal(expected, picture.Y.BitDepth);
        Assert.Equal(expected, picture.U?.BitDepth ?? expected);
        Assert.Equal(expected, alpha?.BitDepth ?? expected);
    }

    private static string MatrixName(int cicp) =>
        cicp switch
        {
            6 => nameof(AvifMatrix.Bt601),
            1 => nameof(AvifMatrix.Bt709),
            9 => nameof(AvifMatrix.Bt2020Ncl),
            _ => nameof(AvifMatrix.Identity),
        };

    private static int[] Ints(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetInt32())];

    private static PixelBuffer Fill(int width, int height, PixelFormat format, int[] samples)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(width, height, format);
        int perRow = width * format.ChannelCount;
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int i = 0; i < perRow; i++)
            {
                if (format.SampleType == SampleType.UInt16)
                    MemoryMarshal.Cast<byte, ushort>(row)[i] = (ushort)samples[y * perRow + i];
                else
                    row[i] = (byte)samples[y * perRow + i];
            }
        }

        return buffer;
    }
}
