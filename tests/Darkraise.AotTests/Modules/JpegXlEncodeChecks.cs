using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The JPEG XL encoder through its codec: a lossless picture comes back sample for sample and a lossy one near its source,
// and a recompressed JPEG comes back. The encoder promises the same bytes on every processor, so the files of pictures are
// pinned: the app runs at each vector width, and a width that took another choice would write another file. The recompressed
// file is not, because the runtime's Brotli encoder, whose output may change, writes its reconstruction data.
internal static class JpegXlEncodeChecks
{
    private const string Module = "Imaging/Codecs/JpegXl/Encoding";
    private const string JpegModule = "Imaging/Codecs/JpegXl/Encoding/Jpeg";
    private const int Width = 300;
    private const int Height = 140;

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "a lossless animation of two groups a frame comes back exactly", Lossless));
        checks.Add(new(Module, "a lossy picture with alpha comes back near its source, and a textured one is its file", Lossy));
        checks.Add(new(JpegModule, "a JPEG recompresses and comes back byte for byte", Recompress));
    }

    private static void Lossless(CheckContext context)
    {
        foreach (
            var (effort, sha256) in ((int, string)[])
                [
                    (3, "70dd77eba4a2c8dcef841c8aa60b247470a59158e980e3cdf37271df74d9226a"),
                    (7, "cd5942a693c3c7c5e9c02b76962cfa325694f370b809e28768b75dd8f36cc3b6"),
                ]
        )
        {
            using PixelBuffer first = Picture(PixelFormat.Rgba16, seed: 1);
            using PixelBuffer second = Picture(PixelFormat.Rgba16, seed: 2);
            using var file = new MemoryStream();
            new JpegXlCodec().Encode(
                [new EncodeFrame(first, TimeSpan.FromMilliseconds(40)), new EncodeFrame(second, TimeSpan.FromMilliseconds(250))],
                file,
                new JpegXlEncoderOptions
                {
                    Lossless = true,
                    Effort = effort,
                    LoopCount = 3,
                },
                CancellationToken.None
            );
            RequireFile(context, $"effort {effort}", file, sha256);
            using IByteSource source = ByteSource.FromMemory(file.ToArray());
            ImageInfo info = new JpegXlCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
            context.Require(
                info.Animation is { LoopCount: 3 } animation
                    && animation.FrameDelays.SequenceEqual([TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(250)]),
                $"effort {effort}: the loop count or the delays differ"
            );
            var frames = new Frames();
            new JpegXlCodec().DecodeFrames(source, new DecodeRequest(), frames, CancellationToken.None);
            context.Require(frames.Sinks.Count == 2, $"effort {effort}: {frames.Sinks.Count} frames");
            foreach ((PixelBuffer expected, BufferSink sink) in new[] { first, second }.Zip(frames.Sinks))
            {
                using (sink)
                using (PixelBuffer actual = sink.TakeBuffer())
                {
                    bool same = actual.Format == expected.Format;
                    for (int y = 0; same && y < Height; y++)
                    {
                        same = actual.GetRow(0, y)[..(Width * 8)].SequenceEqual(expected.GetRow(0, y)[..(Width * 8)]);
                    }

                    context.Require(same, $"effort {effort}: the samples differ");
                }
            }
        }
    }

    private static void Lossy(CheckContext context)
    {
        using PixelBuffer picture = Picture(PixelFormat.Rgba8, seed: 3);
        using var file = new MemoryStream();
        new JpegXlCodec().Encode([new EncodeFrame(picture)], file, new JpegXlEncoderOptions(), CancellationToken.None);
        RequireFile(context, "effort 7", file, "03702607e0536bc9683ee743833a277f0fb18b0b6709f9ed857dfb43878d41f7");
        using IByteSource source = ByteSource.FromMemory(file.ToArray());
        using var sink = new BufferSink();
        new JpegXlCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        using PixelBuffer decoded = sink.TakeBuffer();
        context.Require(decoded.Format == PixelFormat.Rgba8, $"format {decoded.Format}");
        // The colour of a transparent pixel is not kept.
        long difference = 0;
        int samples = 0;
        for (int y = 0; y < Height; y++)
        {
            ReadOnlySpan<byte> expected = picture.GetRow(0, y)[..(Width * 4)];
            ReadOnlySpan<byte> actual = decoded.GetRow(0, y)[..(Width * 4)];
            for (int i = 0; i < expected.Length; i++)
            {
                context.Require(i % 4 != 3 || expected[i] == actual[i], $"the alpha at {i / 4},{y} differs");
                if (i % 4 != 3 && expected[i | 3] != 0)
                {
                    difference += Math.Abs(expected[i] - actual[i]);
                    samples++;
                }
            }
        }

        double mean = difference / (double)samples;
        context.Require(mean is > 0 and < 3, $"a mean difference of {mean}");
        context.Require(file.Length < Width * Height, $"{file.Length} bytes");
        RequireTexturedFiles(context);
    }

    // Efforts 5 and 7 search the transforms, the quantisers and the histograms' clusters.
    private static void RequireTexturedFiles(CheckContext context)
    {
        using PixelBuffer picture = TexturedPicture();
        foreach (
            var (effort, sha256) in ((int, string)[])
                [
                    (5, "626b5d882fec0b28a770b092719609081acd709e1ea025fa3340e062f21a103a"),
                    (7, "f9fd47374ff147bdd8edb8f16debc599eaeea665103a50d5159c73c7cc28f3a5"),
                ]
        )
        {
            using var file = new MemoryStream();
            var options = new JpegXlEncoderOptions { Effort = effort };
            new JpegXlCodec().Encode([new EncodeFrame(picture)], file, options, CancellationToken.None);
            RequireFile(context, $"effort {effort}", file, sha256);
        }
    }

    private static void RequireFile(CheckContext context, string label, MemoryStream file, string sha256)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(file.ToArray()));
        context.Require(hash == sha256, $"{label}: the file of {file.Length} bytes hashes {hash}, not {sha256}");
    }

    // The JPEG that JpegXlSamples.Container rebuilds.
    private static void Recompress(CheckContext context)
    {
        using IByteSource container = ByteSource.FromMemory(JpegXlSamples.Container);
        using var jpeg = new MemoryStream();
        var codec = new JpegXlCodec();
        codec.TryReconstructJpeg(container, jpeg, DecodeLimits.Default, CancellationToken.None);

        using IByteSource original = ByteSource.FromMemory(jpeg.ToArray());
        using var file = new MemoryStream();
        bool written = codec.TryRecompressJpeg(original, file, null, DecodeLimits.Default, CancellationToken.None);
        context.Require(written, "the JPEG was refused");

        using IByteSource recompressed = ByteSource.FromMemory(file.ToArray());
        using var rebuilt = new MemoryStream();
        bool back = codec.TryReconstructJpeg(recompressed, rebuilt, DecodeLimits.Default, CancellationToken.None);
        context.Require(back && rebuilt.ToArray().SequenceEqual(jpeg.ToArray()), "the JPEG did not come back");
    }

    // Ramps with a little noise, and an alpha that is 0, partial and full in turn along a row.
    private static PixelBuffer Picture(PixelFormat format, uint seed)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(Width, Height, format);
        int bytes = format.BytesPerPixel(0) / 4;
        for (int y = 0; y < Height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < Width; x++)
            {
                seed = (seed * 1664525) + 1013904223;
                int noise = (int)(seed >> 29);
                int[] samples = [x * 230 / Width, (y * 230 / Height) + noise, (x + y) / 2, Math.Clamp(x - 20, 0, 255)];
                for (int c = 0; c < 4; c++)
                {
                    row.Slice(((x * 4) + c) * bytes, bytes).Fill((byte)samples[c]);
                }
            }
        }

        return buffer;
    }

    // Tiles of 32 by 32, each a slope under noise, stripes, a checkerboard or edges of its own strength and direction, so that
    // the encoder has transforms, quantisers and histograms to choose between.
    private static PixelBuffer TexturedPicture()
    {
        const int Side = 384;
        PixelBuffer buffer = PixelBuffer.Allocate(Side, Side, PixelFormat.Rgb8);
        uint seed = 7;
        for (int y = 0; y < Side; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < Side; x++)
            {
                seed = (seed * 1664525) + 1013904223;
                int tile = ((y / 32) * 12) + (x / 32);
                int strength = 3 + (tile * 13 % 60);
                int along = (x * (1 + (tile % 3))) + (y * (tile % 5));
                int texture = (tile % 6) switch
                {
                    0 => (int)(seed >> 24) * strength / 256,
                    1 => Math.Abs((along % 24) - 12) * strength / 12,
                    2 => ((x / 3) + (y / 3)) % 2 * strength,
                    3 => along % 32 < 16 ? strength : 0,
                    4 => (along % 7 == 0 ? strength : 0) + (int)(seed >> 30),
                    _ => 0,
                };
                int slope = (x + (2 * y)) / 8;
                row[x * 3] = (byte)(40 + slope + texture);
                row[(x * 3) + 1] = (byte)(50 + slope + (texture * 3 / 4));
                row[(x * 3) + 2] = (byte)(90 + (slope / 2) + (tile % 4 == 0 ? strength - texture : texture / 2));
            }
        }

        return buffer;
    }

    private sealed class Frames : IFrameSink
    {
        public List<BufferSink> Sinks { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Sinks.Add(new BufferSink());
            return Sinks[^1];
        }
    }
}
