using Darkraise.Imaging.Documents;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// A13: the 2.0 break replaced the old Formats codec seam outright, so none of its types may come back.
public sealed class OldSeamAbsenceTests
{
    private static readonly string[] RemovedTypes =
    [
        "Darkraise.Imaging.Formats.IImageCodecPlugin",
        "Darkraise.Imaging.Formats.IImageCodecBackend",
        "Darkraise.Imaging.Formats.IRasterSink",
        "Darkraise.Imaging.Formats.SystemDecodeResult",
        "Darkraise.Imaging.Formats.MetadataCarry",
        "Darkraise.Imaging.Formats.FileFormat",
        "Darkraise.Imaging.Formats.CodecSource",
        "Darkraise.Imaging.Formats.ProbeResult",
        "Darkraise.Imaging.Formats.CodecDescriptor",
        "Darkraise.Imaging.Formats.StoreCodecStatus",
        "Darkraise.Imaging.Formats.PngImage",
        "Darkraise.Imaging.Formats.Rgba8Image",
        "Darkraise.Imaging.Formats.CodecRegistry",
        "Darkraise.Imaging.Formats.Gif.GifAnimationWriter",
        "Darkraise.Imaging.Formats.Gif.GifLoop",
        "Darkraise.Imaging.Formats.WebP.IWebPEncoder",
    ];

    [Fact]
    public void TheOldSeam_IsGone()
    {
        var core = typeof(ImagingException).Assembly;

        string[] present = [.. RemovedTypes.Where(name => core.GetType(name) is not null)];

        Assert.Equal<string>([], present);
        Assert.Null(typeof(DocumentMetadata).GetProperty("MetadataBlocks"));
    }
}
