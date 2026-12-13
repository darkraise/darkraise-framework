using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Serving;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// A30: the README's Serving and AVIF samples are these bodies, and they run.
public sealed class ServingDocumentationTests
{
    private const string TestFile = "Architecture/ServingDocumentationTests.cs";

    [Fact]
    public void Readme_samples_compile_and_run()
    {
        ReadmeResamplingColourTests.AssertTheReadmeShows("## Serving", "serving", TestFile);
        ReadmeResamplingColourTests.AssertTheReadmeShows("## AVIF", "avif", TestFile);
        byte[] jpeg = Jpeg(1200, 900);

        // README:serving
        using IByteSource source = ByteSource.FromMemory(jpeg);
        using var large = new MemoryStream();
        using var medium = new MemoryStream();
        using var square = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs =
            [
                new ServeOutput
                {
                    Destination = large,
                    FormatId = "webp",
                    Size = new SizeI(1024, 1024),
                },
                new ServeOutput
                {
                    Destination = medium,
                    FormatId = "webp",
                    Size = new SizeI(512, 512),
                },
                new ServeOutput
                {
                    Destination = square,
                    FormatId = "jpeg",
                    Size = new SizeI(128, 128),
                    Mode = ResizeMode.Cover,
                },
            ],
        };
        ServeResult result = ImageServer.Serve(source, request);
        // README:end

        Assert.Equal([new SizeI(1024, 768), new SizeI(512, 384), new SizeI(128, 128)], result.Outputs.Select(o => o.Size));
        Assert.All([large, medium, square], stream => Assert.True(stream.Length > 0));

        using PixelBuffer image = Gradient(64, 48);
        // README:avif
        using var avif = new MemoryStream();
        var options = new AvifEncoderOptions { Quality = 70, Speed = 9 };
        CodecRegistry.CreateDefault().Encode("avif", [new EncodeFrame(image)], avif, options);
        // README:end

        Assert.Equal("ftyp"u8.ToArray(), avif.ToArray()[4..8]);
        Assert.Equal("avif"u8.ToArray(), avif.ToArray()[8..12]);
    }

    [Fact]
    public void Notices_name_libaom_and_libavif_with_their_licences()
    {
        // A Windows checkout gives the Markdown file CRLF line endings.
        string notices = File.ReadAllText(
                Path.Combine(ResamplingColourDocumentationTests.RepositoryRoot(), "THIRD-PARTY-NOTICES.md")
            )
            .ReplaceLineEndings("\n");
        int libaom = notices.IndexOf("\n## libaom\n", StringComparison.Ordinal);
        int libavif = notices.IndexOf("\n## libavif\n", StringComparison.Ordinal);
        Assert.True(libaom >= 0 && libavif > libaom, "THIRD-PARTY-NOTICES.md needs a libaom section and then a libavif one");
        string aom = notices[libaom..libavif];
        int next = notices.IndexOf("\n## ", libavif + 1, StringComparison.Ordinal);
        string avifSection = notices[libavif..(next < 0 ? notices.Length : next)];

        Assert.Contains("3.14.1", aom, StringComparison.Ordinal);
        Assert.Contains("Redistribution and use in source and binary forms", aom, StringComparison.Ordinal);
        Assert.Contains("Alliance for Open Media Patent License 1.0", aom, StringComparison.Ordinal);
        Assert.Contains("1.4.2", avifSection, StringComparison.Ordinal);
        Assert.Contains("Redistribution and use in source and binary forms", avifSection, StringComparison.Ordinal);
    }

    private static PixelBuffer Gradient(int width, int height)
    {
        var image = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row[x * 3] = (byte)(x * 255 / width);
                row[(x * 3) + 1] = (byte)(y * 255 / height);
                row[(x * 3) + 2] = (byte)((x * 7) ^ (y * 5));
            }
        }
        return image;
    }

    private static byte[] Jpeg(int width, int height)
    {
        using PixelBuffer image = Gradient(width, height);
        using var stream = new MemoryStream();
        new JpegCodec().Encode([new EncodeFrame(image)], stream, new JpegEncoderOptions(), CancellationToken.None);
        return stream.ToArray();
    }
}
