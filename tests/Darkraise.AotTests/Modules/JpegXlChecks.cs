using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The JPEG XL codec on three embedded corpus files: Identify's size, displayed frames, delays and synthesised profile,
// and ReadInfo across a split codestream; each phase that decodes a mode adds its decode here.
internal static class JpegXlChecks
{
    private const string Module = "Imaging/Codecs/JpegXl";

    // The sRGB profile libjxl 0.11.2 synthesises (the corpus's reference.icc).
    private const string SrgbProfileSha256 = "d7f9e32ac2a06a7e3865a828e865dafb7cf1947584d3c06ec97a660c59786b51";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "an animation identifies its displayed frames and delays", Animation));
        checks.Add(new(Module, "a split codestream in a container identifies with its jbrd box", Container));
        checks.Add(new(Module, "an enumerated sRGB encoding synthesises libjxl's profile", Profile));
    }

    private static void Animation(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(JpegXlSamples.Animation);
        ImageInfo info = CodecRegistry.CreateDefault().Identify(source);
        context.Require(info.FormatId == "jxl" && info.Width == 48 && info.Height == 40, $"size {info.Width}x{info.Height}");
        context.Require(info.PixelFormat == PixelFormat.Rgba8, $"native format {info.PixelFormat}");
        context.Require(info.FrameCount == 3, $"{info.FrameCount} frames");
        context.Require(
            info.Animation is { } animation && animation.FrameDelays.All(delay => delay == TimeSpan.FromMilliseconds(100)),
            "three 100 ms delays"
        );
    }

    private static void Container(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(JpegXlSamples.Container);
        JpegXlInfo info = new JpegXlCodec().ReadInfo(source, DecodeLimits.Default, CancellationToken.None);
        context.Require(info.Width == 32 && info.Height == 32, $"size {info.Width}x{info.Height}");
        context.Require(info.HasJpegReconstruction, "the jbrd box is found");
        context.Require(info.FrameNames.Count == 1 && info.BitsPerSample == 8, $"{info.FrameNames.Count} frames");
    }

    private static void Profile(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(JpegXlSamples.Palette);
        ImageInfo info = new JpegXlCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
        string sha = info.IccProfile is { } icc ? Convert.ToHexStringLower(SHA256.HashData(icc)) : "none";
        context.Require(sha == SrgbProfileSha256, $"profile sha256 {sha}");
    }
}
