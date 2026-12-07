using System.Buffers.Binary;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// The VP8L encoder above the entropy stage: libwebp's transform choice and the image it hands EncodeImageInternal
// (stages/<case>.vp8l.json and .argb), lossless round trips through WebPCodec, the search's cancellation, and the
// bitstream tools the corpus's lossless stills use.
public sealed class Vp8LEncoderTests
{
    private static readonly string CorpusDirectory = VerificationAssets.Path("conformance/webp-encode");

    private static readonly Lazy<WebPEncodeCorpus> Corpus = new(() => WebPEncodeCorpus.Load(CorpusDirectory));

    public static TheoryData<string> StageCases() => Vp8LEncoderEntropyTests.StageCases();

    [Theory]
    [MemberData(nameof(StageCases))]
    public void Transform_stage_matches_libwebp(string id)
    {
        using JsonDocument fixture = JsonDocument.Parse(File.ReadAllBytes(Vp8LEncoderEntropyTests.StagePath($"{id}.vp8l.json")));
        JsonElement root = fixture.RootElement;
        byte[] words = File.ReadAllBytes(Vp8LEncoderEntropyTests.StagePath($"{id}.vp8l.argb"));
        WebPEncodeCase row = Corpus.Value.Cases.Single(c => c.Id == id);

        Vp8LEncoder.Vp8LTransformStage? stage = null;
        Vp8LEncoder.TransformStageHook = s => stage = s;
        try
        {
            WebPEncodeCorpus.Encode(CorpusDirectory, row);
        }
        finally
        {
            Vp8LEncoder.TransformStageHook = null;
        }

        Assert.NotNull(stage);
        Assert.Equal(root.GetProperty("transforms").EnumerateArray().Select(t => t.GetString()!), stage.Transforms);
        Assert.Equal(root.GetProperty("paletteSize").GetInt32(), stage.PaletteSize);
        Assert.Equal(root.GetProperty("cacheBits").GetInt32(), stage.CacheBits);
        Assert.Equal(root.GetProperty("histoBits").GetInt32(), stage.HistogramBits);
        Assert.Equal(root.GetProperty("transformBits").GetInt32(), stage.PredictorBits);
        Assert.Equal(root.GetProperty("crossColorTransformBits").GetInt32(), stage.CrossColorBits);
        Assert.Equal(root.GetProperty("height").GetInt32(), stage.Height);
        Assert.Equal(words.Length / 4 / stage.Height, stage.Width);
        var argb = new uint[words.Length / 4];
        for (int i = 0; i < argb.Length; i++)
            argb[i] = BinaryPrimitives.ReadUInt32LittleEndian(words.AsSpan(4 * i));
        Assert.Equal(argb, stage.Argb);
    }

    private static readonly string[] RoundTripImages = ["photo-alpha-crop", "two-colours", "size-33x65"];

    public static TheoryData<int, bool, string> RoundTripCases()
    {
        var data = new TheoryData<int, bool, string>();
        for (int effort = 0; effort <= 6; effort++)
        {
            foreach (bool exact in (bool[])[false, true])
            {
                foreach (string image in RoundTripImages)
                    data.Add(effort, exact, image);
            }
        }
        return data;
    }

    // WebPCodec.Encode then Decode gives the input back, except that without Exact a pixel whose alpha is 0 may come
    // back in another colour; the file is RIFF and one VP8L chunk.
    [Theory]
    [MemberData(nameof(RoundTripCases))]
    public void Lossless_round_trip(int effort, bool exact, string image)
    {
        (byte[] rgba, int width, int height) = Image(image);
        byte[] file = EncodeRgba(
            rgba,
            width,
            height,
            new WebPEncoderOptions
            {
                Lossless = true,
                Effort = effort,
                Exact = exact,
            }
        );

        Assert.Equal(["VP8L"], WebPTestReader.List(file).Chunks.Select(c => c.FourCc));
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        new WebPCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        using EnginePixelBuffer decoded = sink.TakeBuffer();
        Assert.Equal(PixelFormat.Rgba8, decoded.Format);
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = decoded.GetRow(0, y)[..(width * 4)];
            for (int x = 0; x < width; x++)
            {
                int o = 4 * (y * width + x);
                Assert.Equal(rgba[o + 3], row[4 * x + 3]);
                if (exact || rgba[o + 3] != 0)
                    Assert.True(rgba.AsSpan(o, 4).SequenceEqual(row.Slice(4 * x, 4)), $"pixel ({x}, {y})");
            }
        }
    }

    // A 1,500 x 1,000 lossless encode at effort 4 that applies the predictor and the cross-colour transform: every
    // sweep over rows checks the token at most 16 rows apart, the rows the sweeps report cover the image with gaps of
    // at most 16, and a token cancelled at any check (the first, and one inside the transform searches) ends the
    // encode with no later check.
    [Fact]
    public void Transform_search_cancellation()
    {
        const int Width = 1500;
        const int Height = 1000;
        byte[] rgba = NoisyGradient(Width, Height);
        var options = new WebPEncoderOptions { Lossless = true, Effort = 4 };
        var checks = new List<(WebPCheckpoint Point, long Value)>();
        Vp8LEncoder.Vp8LTransformStage? stage = null;
        WebPCheckpoints.Hook = (point, value) => checks.Add((point, value));
        Vp8LEncoder.TransformStageHook = s => stage = s;
        try
        {
            EncodeRgba(rgba, Width, Height, options);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
            Vp8LEncoder.TransformStageHook = null;
        }

        Assert.NotNull(stage);
        Assert.Contains("predictor", stage.Transforms);
        Assert.Contains("cross-color", stage.Transforms);
        long[] rows = [.. checks.Where(c => c.Point == WebPCheckpoint.EncodeRows).Select(c => c.Value)];
        for (int i = 1; i < rows.Length; i++)
        {
            if (rows[i] >= rows[i - 1])
                Assert.True(rows[i] - rows[i - 1] <= 16, $"EncodeRows: {rows[i - 1]} then {rows[i]}");
        }
        long[] covered = [.. rows.Where(r => r < Height).Distinct().Order()];
        Assert.Equal(0, covered[0]);
        for (int i = 1; i < covered.Length; i++)
            Assert.True(covered[i] - covered[i - 1] <= 16, $"no check between rows {covered[i - 1]} and {covered[i]}");
        Assert.True(covered[^1] >= Height - 16, $"the last check is at row {covered[^1]}");

        foreach (int stopAt in (int[])[1, checks.Count / 2])
        {
            using var cts = new CancellationTokenSource();
            int seen = 0;
            WebPCheckpoints.Hook = (_, _) =>
            {
                if (++seen == stopAt)
                    cts.Cancel();
            };
            try
            {
                Assert.Throws<OperationCanceledException>(() => EncodeRgba(rgba, Width, Height, options, cts.Token));
            }
            finally
            {
                WebPCheckpoints.Hook = null;
            }
            Assert.Equal(stopAt, seen);
        }
    }

    // Across the managed encodes of the corpus's lossless stills, each of the four transforms, a colour cache and
    // more than one Huffman group appear in some output.
    [Fact]
    public void Corpus_uses_every_tool()
    {
        (int stills, int transforms, int cacheBits, int groups) = CorpusTools.Value;
        Assert.True(stills >= 60, $"{stills} lossless stills");
        Assert.Equal(15, transforms);
        Assert.True(cacheBits > 0, "no output uses a colour cache");
        Assert.True(groups > 1, "no output has more than one Huffman group");
    }

    // The 66 encodes take minutes in Debug: A17 and the fact above share one pass.
    private static readonly Lazy<(int Stills, int Transforms, int CacheBits, int Groups)> CorpusTools = new(() =>
    {
        int transforms = 0;
        int cacheBits = 0;
        int groups = 0;
        int stills = 0;
        foreach (WebPEncodeCase row in Corpus.Value.Cases)
        {
            if (!row.Lossless || row.Sources.Count != 1 || row.Metadata is not null || row.Orientation != 1)
                continue;
            WebPListedFrame frame = WebPTestReader.List(WebPEncodeCorpus.Encode(CorpusDirectory, row)).Frames.Single();
            transforms |= frame.Vp8LTransforms;
            cacheBits = Math.Max(cacheBits, frame.ColorCacheBits);
            groups = Math.Max(groups, frame.HuffmanGroups);
            stills++;
        }
        return (stills, transforms, cacheBits, groups);
    });

    private static byte[] EncodeRgba(
        byte[] rgba,
        int width,
        int height,
        WebPEncoderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        using EnginePixelBuffer buffer = EnginePixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
            rgba.AsSpan(y * width * 4, width * 4).CopyTo(buffer.GetRow(0, y));
        using var output = new MemoryStream();
        new WebPCodec().Encode([new EncodeFrame(buffer, TimeSpan.Zero)], output, options, cancellationToken);
        return output.ToArray();
    }

    // The round-trip images as Rgba8: a 100 x 75 crop of the photograph under its alpha mask, 29 x 17 pixels of two
    // colours (one translucent), and the corpus's 33 x 65 source.
    private static (byte[] Rgba, int Width, int Height) Image(string name)
    {
        switch (name)
        {
            case "photo-alpha-crop":
                return Crop(Source("alpha"), 100, 75);
            case "two-colours":
            {
                const int Width = 29;
                const int Height = 17;
                var rgba = new byte[Width * Height * 4];
                for (int i = 0; i < Width * Height; i++)
                {
                    byte[] colour = (i * 7 / 5 + i / Width) % 3 == 0 ? [0x20, 0x40, 0xc0, 0xff] : [0xff, 0xee, 0x00, 0x80];
                    colour.CopyTo(rgba, 4 * i);
                }
                return (rgba, Width, Height);
            }
            default:
                return Source(name);
        }
    }

    private static (byte[] Rgba, int Width, int Height) Source(string name)
    {
        using EnginePixelBuffer buffer = WebPEncodeCorpus.ReadRgba8(
            Path.Combine(CorpusDirectory, "sources", $"{name}.pam"),
            PixelFormat.Rgba8
        );
        var rgba = new byte[buffer.Width * buffer.Height * 4];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..(buffer.Width * 4)].CopyTo(rgba.AsSpan(y * buffer.Width * 4));
        return (rgba, buffer.Width, buffer.Height);
    }

    private static (byte[] Rgba, int Width, int Height) Crop((byte[] Rgba, int Width, int Height) image, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            image.Rgba.AsSpan(y * image.Width * 4, width * 4).CopyTo(rgba.AsSpan(y * width * 4));
        return (rgba, width, height);
    }

    // Smooth colour gradients with a little noise from a fixed generator: the predictor and the cross-colour
    // transform both pay off.
    private static byte[] NoisyGradient(int width, int height)
    {
        var rgba = new byte[width * height * 4];
        uint state = 12345;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                state = state * 1664525 + 1013904223;
                int noise = (int)(state >> 29) - 4;
                int o = 4 * (y * width + x);
                int g = (x / 6 + y / 4) & 0xff;
                rgba[o] = (byte)Math.Clamp(g + x / 20 + noise, 0, 255);
                rgba[o + 1] = (byte)Math.Clamp(g + noise, 0, 255);
                rgba[o + 2] = (byte)Math.Clamp(g + y / 16 - noise, 0, 255);
                rgba[o + 3] = 255;
            }
        }
        return rgba;
    }
}
