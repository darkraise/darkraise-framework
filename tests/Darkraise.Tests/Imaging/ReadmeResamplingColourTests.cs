using System.Xml.Linq;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests;

public sealed class ReadmeResamplingColourTests
{
    [Fact]
    public void Resampling_sample()
    {
        AssertTheReadmeShows("## Resampling", "resampling");
        byte[] png = Encoded("png", 320, 240, PixelFormat.Rgba8, new PngEncoderOptions());
        // README:resampling
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var buffer = new BufferSink();
        var options = new ResampleOptions { Filter = ResampleFilter.Lanczos3, LinearLight = true };
        using var sink = new ResamplingSink(buffer, new SizeI(64, 48), options);
        registry.Decode(ByteSource.FromMemory(png), new DecodeRequest(), sink);
        using PixelBuffer thumbnail = buffer.TakeBuffer();
        // README:end

        Assert.Equal((64, 48), (thumbnail.Width, thumbnail.Height));
    }

    [Fact]
    public void Colour_sample()
    {
        AssertTheReadmeShows("## Colour management", "colour");
        byte[] plain = Encoded("jpeg", 48, 32, PixelFormat.Rgb8, new JpegEncoderOptions());
        byte[] jpeg = JpegIccFixture.WithProfile(plain, ColorProfile.AdobeRgbCompatible.ToIcc().Span);
        // README:colour
        CodecRegistry registry = CodecRegistry.CreateDefault();
        var options = new ColorConversionOptions { Intent = RenderingIntent.Perceptual };
        using PixelBuffer srgb = registry.DecodeToProfile(
            ByteSource.FromMemory(jpeg),
            ColorProfile.SRgb,
            out ColorConversionOutcome outcome,
            options: options
        );
        // README:end

        Assert.Null(srgb.IccProfile);
        Assert.Equal(ColorConversionOutcome.Converted, outcome);
    }

    [Fact]
    public void The_records_are_written()
    {
        string root = ResamplingColourDocumentationTests.RepositoryRoot();

        string changelog = File.ReadAllText(Path.Combine(root, "CHANGELOG.md"));
        string[] names =
        [
            "ResampleFilter",
            "Darkraise.Imaging.Resampling",
            "ColorTransformKey",
            "PixelLayout",
            "Resampler",
            "ColorConvertingSink",
            "DecodeToProfile",
        ];
        foreach (string name in names)
            Assert.True(changelog.Contains($"`{name}`", StringComparison.Ordinal), $"CHANGELOG.md does not name {name}");

        string[] claude = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Imaging", "CLAUDE.md"));
        string principle = Assert.Single(claude, line => line.StartsWith("1a. ", StringComparison.Ordinal));
        string module = Assert.Single(
            claude,
            line => line.StartsWith("- **Imaging/** - the image engine", StringComparison.Ordinal)
        );
        foreach (string line in (string[])[principle, module])
        {
            Assert.Contains("Imaging/Resampling", line, StringComparison.Ordinal);
            Assert.Contains("Imaging/Color", line, StringComparison.Ordinal);
        }

        string notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("Little CMS", notices, StringComparison.Ordinal);
        Assert.DoesNotContain("stb_image_resize2", notices, StringComparison.Ordinal);

        XElement linearLight = XDocument
            .Load(Path.ChangeExtension(typeof(Resampler).Assembly.Location, ".xml"))
            .Descendants("member")
            .Single(member => (string)member.Attribute("name")! == "P:Darkraise.Imaging.Resampling.ResampleOptions.LinearLight");
        Assert.Contains("sRGB", linearLight.Value, StringComparison.Ordinal);
        Assert.Contains("premultiplied", linearLight.Value, StringComparison.Ordinal);
    }

    private static byte[] Encoded(string format, int width, int height, PixelFormat pixels, EncoderOptions options)
    {
        using PixelBuffer image = PixelBuffer.Allocate(width, height, pixels);
        int channels = pixels == PixelFormat.Rgba8 ? 4 : 3;
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row[(x * channels) + 0] = (byte)(x * 255 / width);
                row[(x * channels) + 1] = (byte)(y * 255 / height);
                row[(x * channels) + 2] = (byte)((x + y) & 0xFF);
                if (channels == 4)
                    row[(x * 4) + 3] = 255;
            }
        }
        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode(format, [new EncodeFrame(image)], stream, options);
        return stream.ToArray();
    }

    // The fenced C# block under the heading equals, line by line with the indentation trimmed, the lines between the
    // marker and "// README:end" in the test file of that name under tests/Darkraise.Tests/Imaging.
    internal static void AssertTheReadmeShows(string heading, string marker, string testFile = "ReadmeResamplingColourTests.cs")
    {
        string root = ResamplingColourDocumentationTests.RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Imaging", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```csharp", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(Path.Combine(root, "tests", "Darkraise.Tests", "Imaging", testFile));
        int start = Array.FindIndex(source, line => line.Trim() == $"// README:{marker}");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }
}
