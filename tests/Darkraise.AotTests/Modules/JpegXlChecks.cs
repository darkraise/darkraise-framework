using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The JPEG XL codec on three embedded corpus files: Identify's size, displayed frames, delays and synthesised profile,
// and ReadInfo across a split codestream; each phase that decodes a mode adds its decode here (modular since phase 4,
// the palette transform since phase 5, VarDCT since phase 6, LF frames and restoration filters since phase 7, cropped
// frames coalesced over an empty canvas since phase 10, the original JPEG rebuilt from a jbrd box since phase 11).
internal static class JpegXlChecks
{
    private const string Module = "Imaging/Codecs/JpegXl";

    // The 64x48 gray samples of synth-mc-gray8 (its reference_image.npy times 255).
    private const string ModularSha256 = "19f5a9bea8c0071aedd20e98226203c8bcf56bf5ad7ea8de3f82c2fb106af579";

    // The 64x48 RGB samples of synth-mod-palette (its reference_image.npy times 255).
    private const string PaletteSha256 = "858720264e3f19c309c7cb8fadae0809482b40cc8fadae872f42175b9d00c87e";

    // The channel sums of synth-vardct-d4's reference_image.npy as the codec's dithered 8-bit samples (v * 255 plus the
    // ordered dither, rounded), and how far a decode's may stray: the port is within 1e-4 of the reference, so only a
    // sample next to a rounding boundary can move.
    private static readonly long[] VarDctSums = [5172182, 5454819, 5621787];
    private const long VarDctSumTolerance = 64;

    // The same sums of synth-lf-frame-1's reference_image.npy.
    private static readonly long[] LfFrameSums = [5181773, 5449742, 5623951];

    // The three 48x40 RGBA frames of synth-crop-empty-canvas (its reference_image.npy times 255), one after another.
    private const string AnimationFramesSha256 = "3887416de0acb0c75bdb88f1a6b1a79648a9aa8ae60406ca5f9289e669818b94";

    // The original JPEG of jbrd-progressive (its reconstructed.jpg).
    private const string ReconstructedSha256 = "7e79537fa2247e64a88469472695ce4eccb62e1fe099564218dfdd3838dc2edc";

    // The sRGB profile libjxl 0.11.2 synthesises (the corpus's reference.icc).
    private const string SrgbProfileSha256 = "d7f9e32ac2a06a7e3865a828e865dafb7cf1947584d3c06ec97a660c59786b51";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "an animation identifies its displayed frames and delays", Animation));
        checks.Add(new(Module, "a split codestream in a container identifies with its jbrd box", Container));
        checks.Add(new(Module, "an enumerated sRGB encoding synthesises libjxl's profile", Profile));
        checks.Add(new(Module, "a modular image decodes to its stored samples", Modular));
        checks.Add(new(Module, "a palette-coded modular image decodes to its stored samples", PaletteDecode));
        checks.Add(new(Module, "an XYB VarDCT image decodes to djxl's samples", VarDctDecode));
        checks.Add(new(Module, "an image with an LF frame and restoration filters decodes to djxl's samples", LfFrameDecode));
        checks.Add(new(Module, "cropped frames over an empty canvas coalesce to their stored samples", AnimationDecode));
        checks.Add(new(Module, "a recompressed JPEG rebuilds its original from the jbrd box", Reconstruction));
    }

    private static void AnimationDecode(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(JpegXlSamples.Animation);
        var frames = new FrameSinks();
        try
        {
            new JpegXlCodec().DecodeFrames(source, new DecodeRequest(), frames, CancellationToken.None);
            context.Require(frames.Sinks.Count == 3, $"{frames.Sinks.Count} frames");
            using var samples = new MemoryStream();
            foreach (var sink in frames.Sinks)
            {
                using PixelBuffer buffer = sink.TakeBuffer();
                context.Require(buffer.Format == PixelFormat.Rgba8, $"format {buffer.Format}");
                int row = buffer.Width * 4;
                for (int y = 0; y < buffer.Height; y++)
                {
                    samples.Write(buffer.GetRow(0, y)[..row]);
                }
            }

            string sha = Convert.ToHexStringLower(SHA256.HashData(samples.ToArray()));
            context.Require(sha == AnimationFramesSha256, $"sha256 {sha}");
        }
        finally
        {
            foreach (var sink in frames.Sinks)
            {
                sink.Dispose();
            }
        }
    }

    private sealed class FrameSinks : IFrameSink
    {
        public List<BufferSink> Sinks { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Sinks.Add(new BufferSink());
            return Sinks[^1];
        }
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

    private static void Reconstruction(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(JpegXlSamples.Container);
        using var output = new MemoryStream();
        bool rebuilt = new JpegXlCodec().TryReconstructJpeg(source, output, DecodeLimits.Default, CancellationToken.None);
        context.Require(rebuilt, "the jbrd box is found");
        string sha = Convert.ToHexStringLower(SHA256.HashData(output.ToArray()));
        context.Require(sha == ReconstructedSha256, $"{output.Length} bytes, sha256 {sha}");
    }

    private static void Profile(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(JpegXlSamples.Palette);
        ImageInfo info = new JpegXlCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
        string sha = info.IccProfile is { } icc ? Convert.ToHexStringLower(SHA256.HashData(icc)) : "none";
        context.Require(sha == SrgbProfileSha256, $"profile sha256 {sha}");
    }

    private static void Modular(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(JpegXlSamples.Modular);
        using var sink = new BufferSink();
        new JpegXlCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        using PixelBuffer buffer = sink.TakeBuffer();
        context.Require(buffer.Format == PixelFormat.Gray8, $"format {buffer.Format}");
        byte[] samples = new byte[buffer.Width * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
        {
            buffer.GetRow(0, y)[..buffer.Width].CopyTo(samples.AsSpan(y * buffer.Width));
        }

        string sha = Convert.ToHexStringLower(SHA256.HashData(samples));
        context.Require(
            buffer.Width == 64 && buffer.Height == 48 && sha == ModularSha256,
            $"{buffer.Width}x{buffer.Height}, sha256 {sha}"
        );
    }

    private static void PaletteDecode(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(JpegXlSamples.Palette);
        using var sink = new BufferSink();
        new JpegXlCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        using PixelBuffer buffer = sink.TakeBuffer();
        context.Require(buffer.Format == PixelFormat.Rgb8, $"format {buffer.Format}");
        int row = buffer.Width * 3;
        byte[] samples = new byte[row * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
        {
            buffer.GetRow(0, y)[..row].CopyTo(samples.AsSpan(y * row));
        }

        string sha = Convert.ToHexStringLower(SHA256.HashData(samples));
        context.Require(
            buffer.Width == 64 && buffer.Height == 48 && sha == PaletteSha256,
            $"{buffer.Width}x{buffer.Height}, sha256 {sha}"
        );
    }

    private static void VarDctDecode(CheckContext context) => DecodeNear(context, JpegXlSamples.VarDct, VarDctSums);

    private static void LfFrameDecode(CheckContext context) => DecodeNear(context, JpegXlSamples.LfFrame, LfFrameSums);

    // A 256x192 RGB sample decoded to 8 bits, its channel sums within VarDctSumTolerance of expected.
    private static void DecodeNear(CheckContext context, byte[] sample, long[] expected)
    {
        using IByteSource source = ByteSource.FromMemory(sample);
        using var sink = new BufferSink();
        new JpegXlCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        using PixelBuffer buffer = sink.TakeBuffer();
        context.Require(buffer.Format == PixelFormat.Rgb8, $"format {buffer.Format}");
        long[] sums = new long[3];
        for (int y = 0; y < buffer.Height; y++)
        {
            ReadOnlySpan<byte> row = buffer.GetRow(0, y)[..(buffer.Width * 3)];
            for (int i = 0; i < row.Length; i++)
            {
                sums[i % 3] += row[i];
            }
        }

        bool near = Enumerable.Range(0, 3).All(c => Math.Abs(sums[c] - expected[c]) <= VarDctSumTolerance);
        context.Require(
            buffer.Width == 256 && buffer.Height == 192 && near,
            $"{buffer.Width}x{buffer.Height}, channel sums {string.Join(", ", sums)}"
        );
    }
}
