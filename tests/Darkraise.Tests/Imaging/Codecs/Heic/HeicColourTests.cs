using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D5, D9, ruling 5: the colour every decoded file resolves to (a colr nclx, else the SPS VUI, else BT.601 with the
// stream's range and a warning), where libheif may differ, and the ICC, Exif and XMP the file carries.
public sealed class HeicColourTests
{
    public static TheoryData<string> Decoded() => HeicCorpus.Decoded();

    [Theory]
    [MemberData(nameof(Decoded))]
    public void The_colour_is_the_rulings(string id)
    {
        JsonElement row = HeicCorpus.Row(id);
        ImageInfo info = new HeicCodec().Identify(
            ByteSource.FromMemory(HeicCorpus.File(row)),
            new DecodeLimits(),
            CancellationToken.None
        );

        JsonElement colour = row.GetProperty("colour");
        Assert.Equal(
            new CicpColour(
                colour.GetProperty("primaries").GetInt32(),
                colour.GetProperty("transfer").GetInt32(),
                colour.GetProperty("matrix").GetInt32(),
                colour.GetProperty("fullRange").GetBoolean()
            ),
            info.Cicp
        );
        bool warned = info.Warnings.Any(w => w.Code == "heif.colour-unspecified");
        Assert.Equal(colour.TryGetProperty("warning", out _), warned);
        Assert.Equal("heic", info.FormatId);
        Assert.Equal(1, info.FrameCount);
    }

    [Theory]
    [InlineData("icc", true, false, false)]
    [InlineData("exif", false, true, false)]
    [InlineData("xmp", false, false, true)]
    [InlineData("single-8bit", false, false, false)]
    public void Metadata_is_reported(string id, bool icc, bool exif, bool xmp)
    {
        ImageInfo info = new HeicCodec().Identify(
            ByteSource.FromMemory(HeicCorpus.File(HeicCorpus.Row(id))),
            new DecodeLimits(),
            CancellationToken.None
        );

        Assert.Equal(icc, info.IccProfile is { Length: > 0 });
        Assert.Equal(exif, info.Exif is { Length: > 0 });
        Assert.Equal(xmp, info.Xmp is { Length: > 0 });
        if (exif)
            Assert.True(info.Exif.AsSpan().StartsWith("MM\0*"u8));
        if (xmp)
            Assert.Contains("image/heic", System.Text.Encoding.UTF8.GetString(info.Xmp!), StringComparison.Ordinal);
    }
}
