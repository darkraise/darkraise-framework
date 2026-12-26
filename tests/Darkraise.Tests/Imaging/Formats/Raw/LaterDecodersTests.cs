using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// A build without Formats/Raw/LibRaw: each compression of that folder is refused by its name.
public class LaterDecodersTests
{
    [Theory]
    [InlineData("libraw", "canon-powershot-sx70-hs", "Canon CR3 (CRX)")]
    [InlineData("libraw", "fujifilm-x-t3", "compressed Fujifilm RAF")]
    [InlineData("libraw", "panasonic-dc-gh5s", "Panasonic raw format 5")]
    [InlineData("libraw", "panasonic-dc-s5", "Panasonic raw format 6")]
    [InlineData("libraw", "panasonic-dc-s5--format-7-14-bits", "Panasonic raw format 7")]
    [InlineData("libraw", "panasonic-dc-s5m2", "Panasonic raw format 8")]
    [InlineData("libraw", "nikon-d4s", "Nikon small raw")]
    [InlineData("libraw", "phase-one-iq180", "Phase One IIQ Sv2")]
    [InlineData("libraw", "om-system-3", "14-bit Olympus ORF")]
    public void A_compression_that_is_left_out_is_refused_by_name(string part, string id, string name)
    {
        Assert.SkipWhen(LaterFolder.IsPresent, "The build has the decoders.");
        using IByteSource source = Assert.Single(VendorCase.Load(part), item => item.Id == id).Open();

        var failure = Assert.Throws<RawDecodeException>(() =>
            new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, new CountingSink(), CancellationToken.None)
        );

        Assert.IsType<UnsupportedFormatException>(failure.InnerException);
        Assert.Contains(name, failure.Message, StringComparison.Ordinal);

        // What the header says is read all the same.
        Assert.True(RawFormats.Resolve(source).ReadSize(source, CameraStream.Context()).Width > 0);
    }
}
