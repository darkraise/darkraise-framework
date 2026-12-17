using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Container;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// Every avif-decode case through the codec. A refusal fails with its expected type. A decode gives the expected frame
// count and warnings; each frame's planes (assembled for a grid, alpha before rescaling) equal libavif's, with the
// facts libavif parsed (depth, frame delays, loop count); a single coded item without grain equals dav1d's noGrain
// planes; and every frame the codec delivers equals YuvToRgb over those planes (C12), so the wiring from planes to sink
// is held. A case libavif refuses and the ruling decodes has no facts to compare beyond decoding.
[Trait("Category", "Conformance")]
public sealed class AvifConformanceTests
{
    private const string Corpus = "avif-decode";

    // The commit rows and the nightly avif-decode-full rows.
    public static TheoryData<string, string> Cases() => AvifCorpus.Rows(Corpus, _ => true);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decodes_as_the_reference_rules(string corpusName, string id)
    {
        using var corpus = AvifCorpus.Load(corpusName);
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        byte[] file = AvifCorpus.ReadFile(corpusName, corpus, row);
        JsonElement expected = row.GetProperty("expected");
        var codec = new AvifCodec();
        if (expected.GetProperty("outcome").GetString() == "exception")
        {
            Exception error = Assert.ThrowsAny<Exception>(() =>
                codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), new Frames(), CancellationToken.None)
            );
            Assert.True(
                expected.GetProperty("exception").GetString() == error.GetType().Name,
                $"{id}: {error.GetType().Name}: {error.Message}"
            );
            return;
        }

        var frames = new Frames();
        ImageInfo info = codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, CancellationToken.None);
        int count = expected.GetProperty("frames").GetInt32();
        Assert.Equal(count, info.FrameCount);
        Assert.Equal(count, frames.Sinks.Count);
        Assert.Equal(
            expected.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()),
            info.Warnings.Select(w => w.Code)
        );
        ImageInfo identified = codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);
        Assert.Equal(Plain(info), Plain(identified));
        Assert.Equal(info.IccProfile, identified.IccProfile);
        Assert.Equal(info.Exif, identified.Exif);
        Assert.Equal(info.Xmp, identified.Xmp);

        AvifImage image = AvifImage.Open(
            ByteSource.FromMemory(file),
            new HeifDecodeBudget(DecodeLimits.Default),
            applyFilmGrain: true,
            CancellationToken.None
        );
        image.Identify(CancellationToken.None);
        JsonElement facts = row.GetProperty("facts");
        bool hasFacts = facts.ValueKind == JsonValueKind.Object && !facts.TryGetProperty("error", out _);
        if (hasFacts)
        {
            Assert.Equal(facts.GetProperty("depth").GetInt32(), info.BitsPerSample);
            if (image.Animated)
            {
                uint timescale = facts.GetProperty("timescale").GetUInt32();
                Assert.Equal(
                    facts.GetProperty("durations").EnumerateArray().Select(d => AvifImage.Delay(d.GetInt64(), timescale)),
                    info.Animation!.FrameDelays
                );
                Assert.Equal(AvifImage.LoopCount(facts.GetProperty("repetition_count").GetInt32()), info.Animation.LoopCount);
            }
        }

        for (int frame = 0; frame < count; frame++)
        {
            (YuvPlanes colour, YuvPlanes? alpha, bool premultiplied, HeifTransforms transforms) = Planes(image, frame);
            if (hasFacts)
            {
                JsonElement planes = facts.GetProperty("planes")[frame];
                string where = $"{id} frame {frame}";
                Assert.Equal(
                    (planes.GetProperty("width").GetInt32(), planes.GetProperty("height").GetInt32()),
                    (colour.Width, colour.Height)
                );
                Assert.True(Md5(colour.Y, colour.LumaDepth) == planes.GetProperty("y").GetString(), $"{where}: Y differs");
                Assert.True(Md5(colour.U, colour.ChromaDepth) == Text(planes, "u"), $"{where}: U differs");
                Assert.True(Md5(colour.V, colour.ChromaDepth) == Text(planes, "v"), $"{where}: V differs");
                Assert.True(Md5(alpha?.Y, alpha?.LumaDepth ?? 8) == Text(planes, "a"), $"{where}: alpha differs");
            }

            var converted = new MemoryPixelSink();
            YuvToRgb.Convert(
                colour,
                alpha,
                premultiplied,
                info.Cicp!,
                transforms,
                null,
                info.IccProfile,
                converted,
                CancellationToken.None
            );
            Assert.Equal(converted.Header, frames.Sinks[frame].Header);
            Assert.True(
                converted.Pixels.AsSpan().SequenceEqual(frames.Sinks[frame].Pixels),
                $"{id} frame {frame}: the delivered pixels differ from YuvToRgb's"
            );
        }

        // The payload's own planes are dav1d's at operating point 0, since a bare OBU stream carries no a1op.
        if (
            image.Description?.Primary is HeifCodedNode coded
            && AvifReader.OperatingPoint(coded.Properties) == 0
            && Primary(row) is { } primary
        )
        {
            AvifImage plain = AvifImage.Open(
                ByteSource.FromMemory(file),
                new HeifDecodeBudget(DecodeLimits.Default),
                applyFilmGrain: false,
                CancellationToken.None
            );
            YuvPlanes planes = plain.Composer!.ComposePlanes(plain.Description!.Primary, null, CancellationToken.None).Planes;
            JsonElement noGrain = primary.GetProperty("frames")[0].GetProperty("noGrain");
            Assert.True(
                Md5(planes.Y, planes.LumaDepth) == noGrain.GetProperty("y").GetString(),
                $"{id}: Y without grain differs"
            );
            Assert.True(Md5(planes.U, planes.ChromaDepth) == Text(noGrain, "u"), $"{id}: U without grain differs");
            Assert.True(Md5(planes.V, planes.ChromaDepth) == Text(noGrain, "v"), $"{id}: V without grain differs");
        }
    }

    // libavif decodes no iden (it is not among read.c's derived items), so an iden's oracle is its source item's own
    // payload: the assembled planes, with grain and without, equal dav1d's planes of that item.
    [Theory]
    [InlineData("gen-iden")]
    [InlineData("gen-iden-irot")]
    public void An_iden_composes_its_source_items_reference_planes(string id)
    {
        using var corpus = AvifCorpus.Load(Corpus);
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        byte[] file = AvifCorpus.ReadFile(Corpus, corpus, row);
        JsonElement source = Assert.Single(row.GetProperty("payloads").EnumerateArray());
        JsonElement reference = Assert.Single(source.GetProperty("frames").EnumerateArray());
        foreach ((bool grain, string name) in new[] { (true, "grain"), (false, "noGrain") })
        {
            AvifImage image = AvifImage.Open(
                ByteSource.FromMemory(file),
                new HeifDecodeBudget(DecodeLimits.Default),
                applyFilmGrain: grain,
                CancellationToken.None
            );
            HeifIdentityNode iden = Assert.IsType<HeifIdentityNode>(image.Description!.Primary);
            YuvPlanes planes = image.Composer!.ComposePlanes(iden, null, CancellationToken.None).Planes;
            JsonElement expected = reference.GetProperty(name);
            Assert.True(Md5(planes.Y, planes.LumaDepth) == expected.GetProperty("y").GetString(), $"{id}: Y ({name}) differs");
            Assert.True(Md5(planes.U, planes.ChromaDepth) == Text(expected, "u"), $"{id}: U ({name}) differs");
            Assert.True(Md5(planes.V, planes.ChromaDepth) == Text(expected, "v"), $"{id}: V ({name}) differs");
        }
    }

    // An ImageInfo without the members record equality compares by reference.
    private static ImageInfo Plain(ImageInfo info) => info with { Warnings = [], IccProfile = null, Exif = null, Xmp = null };

    // The planes a frame converts: the primary's and its alpha's for an item, the samples' for a track.
    private static (YuvPlanes Colour, YuvPlanes? Alpha, bool Premultiplied, HeifTransforms Transforms) Planes(
        AvifImage image,
        int frame
    )
    {
        if (image.Composer is { } composer)
        {
            HeifImageDescription description = image.Description!;
            YuvPlanes colour = composer.ComposePlanes(description.Primary, null, CancellationToken.None).Planes;
            YuvPlanes? alpha = description.Alpha is { } a
                ? composer.ComposePlanes(a.Image, null, CancellationToken.None).Planes
                : null;
            return (colour, alpha, description.Alpha?.Premultiplied ?? false, description.Transforms);
        }

        (YuvPlanes trackColour, YuvPlanes? trackAlpha) = image.TrackPlanes(frame, CancellationToken.None);
        bool premultiplied = image.Colour!.PremultipliedById != 0 && image.Colour.PremultipliedById == image.Alpha?.Id;
        return (trackColour, trackAlpha, premultiplied, image.TrackTransforms!);
    }

    // The payload row of the primary item when it shows one frame.
    private static JsonElement? Primary(JsonElement row)
    {
        foreach (JsonElement payload in row.GetProperty("payloads").EnumerateArray())
        {
            if (payload.GetProperty("role").GetString() == "primary" && payload.GetProperty("frames").GetArrayLength() == 1)
            {
                return payload;
            }
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // avif_reference's plane MD5: the samples row by row, one byte each at 8 bits, two little-endian bytes above.
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The corpus references are MD5s, as libavif's and dav1d's tools print them."
    )]
    private static string? Md5(ushort[]? samples, int depth)
    {
        if (samples is null)
        {
            return null;
        }

        int bytes = depth > 8 ? 2 : 1;
        var data = new byte[samples.Length * bytes];
        for (int i = 0; i < samples.Length; i++)
        {
            data[i * bytes] = (byte)samples[i];
            if (bytes == 2)
            {
                data[(i * bytes) + 1] = (byte)(samples[i] >> 8);
            }
        }

        return Convert.ToHexStringLower(MD5.HashData(data));
    }

    // Accepts every frame into a sink of its own.
    private sealed class Frames : IFrameSink
    {
        public List<MemoryPixelSink> Sinks { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Assert.Equal(Sinks.Count, index);
            var sink = new MemoryPixelSink();
            Sinks.Add(sink);
            return sink;
        }
    }
}
