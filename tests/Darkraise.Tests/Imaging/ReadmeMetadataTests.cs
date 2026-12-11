using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Metadata;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests;

public sealed class ReadmeMetadataTests
{
    [Fact]
    public void Metadata_sample()
    {
        ReadmeResamplingColourTests.AssertTheReadmeShows("## Metadata", "metadata", "ReadmeMetadataTests.cs");
        byte[] jpeg = TaggedJpeg();
        // README:metadata
        using IByteSource source = ByteSource.FromMemory(jpeg);
        MetadataSet set = MetadataReader.Read(source);
        string? title = set.Properties.Title;
        GpsPosition? gps = set.Properties.Gps;
        string[] notes = [.. set.Warnings.Select(warning => $"{warning.Kind} at {warning.Offset}: {warning.Message}")];

        var edit = new MetadataEdit().SetDescription("Harbour at dawn").SetKeywords(["harbour", "dawn"]).RemoveGps();
        using var output = new MemoryStream();
        MetadataWriteResult result = MetadataWriter.Rewrite(source, output, edit);

        ImageMetadata shared = MetadataFilter.Apply(set.ToBlocks(), MetadataScope.NoLocation);
        // README:end

        Assert.Equal("Quay", title);
        Assert.NotNull(gps);
        Assert.Empty(notes);
        Assert.True(result.BlocksWritten.HasFlag(MetadataKinds.Exif), $"blocks written: {result.BlocksWritten}");

        MetadataProperties edited = MetadataReader.Read(ByteSource.FromMemory(output.ToArray())).Properties;
        Assert.Equal("Harbour at dawn", edited.Description);
        Assert.Equal(["harbour", "dawn"], edited.Keywords);
        Assert.Equal("Quay", edited.Title);
        Assert.Null(edited.Gps);

        MetadataProperties kept = MetadataReader.Parse(shared).Properties;
        Assert.Equal("Quay", kept.Title);
        Assert.Null(kept.Gps);
    }

    // A plain JPEG given a title and a GPS position.
    private static byte[] TaggedJpeg()
    {
        using PixelBuffer image = PixelBuffer.Allocate(16, 16, PixelFormat.Rgb8);
        using var plain = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("jpeg", [new EncodeFrame(image)], plain, new JpegEncoderOptions());

        using var tagged = new MemoryStream();
        MetadataWriter.Rewrite(
            ByteSource.FromMemory(plain.ToArray()),
            tagged,
            new MetadataEdit().SetTitle("Quay").SetGps(59.91, 10.75, 4.0)
        );
        return tagged.ToArray();
    }
}
