using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The HEIC encoder: the planes of four heic-encode cases give Kvazaar's slices with the kernels forced to each width, and
// two whole files, one of them a grid, are the bytes the JIT run gave and are read back.
internal static class HeicEncodeChecks
{
    private const string SliceModule = "Imaging/Codecs/Heic/Hevc/Encoding";
    private const string FileModule = "Imaging/Codecs/Heic/Encoding";
    private const string GridModule = "Imaging/Codecs/Heif/Writing";

    // HeicSampleTests holds the planes and the hashes to the corpus.
    internal static IReadOnlyList<HeicSlice> Slices { get; } =
    [
        new(
            "graphic-8-420-q32-slow",
            () => HeicSamples.Graphic8,
            128,
            96,
            HasChroma: true,
            new HevcEncoderSettings(8, 32, HevcSearchEffort.Slow),
            "9391001cb3ef714b765250a86a39b04328b0e3c32cab94c48c7ca0e3936c0901"
        ),
        new(
            "graphic-10-420-q20-fast",
            () => HeicSamples.Graphic10,
            128,
            96,
            HasChroma: true,
            new HevcEncoderSettings(10, 20, HevcSearchEffort.Fast),
            "077f9ee11bb307f2a506ca1f8350a3255717d5d3949980af3cf7b60c2c2bfd4e"
        ),
        new(
            "odd-8-400-q0-slow",
            () => HeicSamples.OddGray,
            68,
            46,
            HasChroma: false,
            new HevcEncoderSettings(8, 0, HevcSearchEffort.Slow),
            "de9c2721e9a564abf161baebb5b56bac77be04852d6e57a6ad1b6a3ac1be93ec"
        ),
        new(
            "smooth-10-420-q25-fast",
            () => HeicSamples.Smooth10,
            192,
            128,
            HasChroma: true,
            new HevcEncoderSettings(10, 25, HevcSearchEffort.Fast),
            "8b0ebe10dadd6dd8cd4efa1daa0db538dd802f184054bb61707f5a1539399b94"
        ),
    ];

    internal static void Register(List<Check> checks)
    {
        foreach (HeicSlice slice in Slices)
            checks.Add(new(SliceModule, $"{slice.Case} encodes to Kvazaar's slice", c => Slice(c, slice)));
        checks.Add(
            new(
                FileModule,
                "an odd RGBA picture with metadata encodes to its pinned file",
                c => File(c, "ab738cac5cc6b5699c00e6fad3821d74611692f7314be3fc52d4d1d4ee249d03")
            )
        );
        checks.Add(
            new(
                GridModule,
                "a row past every level is a grid of its pinned bytes",
                c => Grid(c, "1171e1375e3beeab7a34fb45b8a1ee4967522b16ac5e23c239c9ef6a796f1b90")
            )
        );
    }

    private static void Slice(CheckContext context, HeicSlice slice)
    {
        byte[] bytes = slice.Planes();
        ushort[] samples =
            slice.Settings.BitDepth == 8
                ? Array.ConvertAll(bytes, b => (ushort)b)
                : MemoryMarshal.Cast<byte, ushort>(bytes).ToArray();
        int luma = slice.Width * slice.Height;
        HevcEncoderInput input = HevcEncoderInput.Whole(
            slice.Width,
            slice.Height,
            samples[..luma],
            slice.HasChroma ? samples[luma..(luma * 5 / 4)] : null,
            slice.HasChroma ? samples[(luma * 5 / 4)..] : null
        );
        foreach (SimdWidth width in (SimdWidth[])[SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256])
        {
            using (HevcSimd.Force(width))
            {
                byte[] coded = HevcPictureEncoder.Encode(input, slice.Settings, CancellationToken.None).Slice;
                Pinned(context, $"the {width} slice", coded, slice.Sha256);
            }
        }
    }

    // An odd size, a straight alpha channel, an orientation and every metadata block the format holds.
    private static void File(CheckContext context, string expected)
    {
        using PixelBuffer image = Picture(33, 21, PixelFormat.Rgba8, orientation: 6);
        var metadata = new ImageMetadata(
            IccProfile: [.. Enumerable.Range(0, 200).Select(i => (byte)((i * 37) + 11))],
            Exif: [.. "MM\0*"u8, 0, 0, 0, 8, 0, 0, 0, 0, 0, 0],
            Xmp: "<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"u8.ToArray()
        );
        (byte[] file, ImageInfo info) = RoundTrip(context, image, new HeicEncoderOptions { Quality = 70, Metadata = metadata });

        Pinned(context, "the file", file, expected);
        context.Require(info.Orientation == 6, $"the orientation reads back as {info.Orientation}, not 6");
        context.Require(info.IccProfile is { } icc && icc.AsSpan().SequenceEqual(metadata.IccProfile), "the profile changed");
        context.Require(info.Xmp is { } xmp && xmp.AsSpan().SequenceEqual(metadata.Xmp), "the XMP packet changed");
        context.Require(info.Exif is not null, "the EXIF block is missing");
    }

    // 16,897 samples a row are past HEVC's highest level: five tiles, cut to the odd size by a clean aperture.
    private static void Grid(CheckContext context, string expected)
    {
        using PixelBuffer image = Picture(16_897, 3, PixelFormat.Rgb8, orientation: 1);
        (byte[] file, _) = RoundTrip(context, image, new HeicEncoderOptions { Fast = true });
        Pinned(context, "the grid's file", file, expected);
    }

    private static (byte[] File, ImageInfo Info) RoundTrip(CheckContext context, PixelBuffer image, HeicEncoderOptions options)
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var output = new MemoryStream();
        registry.Encode("heic", [new EncodeFrame(image)], output, options);
        byte[] file = output.ToArray();
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        ImageInfo info = registry.Decode(source, new DecodeRequest(), sink);
        using PixelBuffer decoded = sink.TakeBuffer();
        context.Require(
            (decoded.Width, decoded.Height, decoded.Format) == (image.Width, image.Height, image.Format),
            $"the file decodes to {decoded.Width}x{decoded.Height} {decoded.Format}"
        );
        int worst = 0;
        for (int y = 0; y < image.Height; y++)
        {
            ReadOnlySpan<byte> want = image.GetRow(0, y);
            ReadOnlySpan<byte> got = decoded.GetRow(0, y);
            for (int x = 0; x < image.Width * image.Format.ChannelCount; x++)
                worst = Math.Max(worst, Math.Abs(want[x] - got[x]));
        }

        context.Require(worst <= 12, $"a decoded sample is {worst} levels off its source");
        return (file, info);
    }

    // Slow gradients, which a lossy encode keeps within a few levels.
    private static PixelBuffer Picture(int width, int height, PixelFormat format, int orientation)
    {
        var image = PixelBuffer.Allocate(width, height, format);
        image.Orientation = orientation;
        int channels = format.ChannelCount;
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                int ramp = x / 4 % 256;
                int wave = ramp < 128 ? ramp : 255 - ramp;
                for (int c = 0; c < channels; c++)
                    row[(x * channels) + c] = (byte)(c == 3 ? 250 - (4 * y) : 60 + (20 * c) + wave / (c + 1) + y);
            }
        }

        return image;
    }

    private static void Pinned(CheckContext context, string what, byte[] bytes, string expected)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        context.Require(hash == expected, $"{what} of {bytes.Length} bytes hashes to {hash}, not {expected}");
    }
}

// Planes, the settings they are coded with and the SHA-256 of the slice NAL unit they give.
internal sealed record HeicSlice(
    string Case,
    Func<byte[]> Planes,
    int Width,
    int Height,
    bool HasChroma,
    HevcEncoderSettings Settings,
    string Sha256
);
