using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// Each frame the encoder codes decodes to the encoder's own reconstruction, sample for sample: across the encoder's
// settings matrix (ModeInfoRoundTripTests' cases: speeds, layouts, depths, quantizers, lossless, every forced block,
// transform, mode and skip, mixed mode info, two tiles) and every avif-encode corpus case, colour and alpha, stills
// and sequences.
[Trait("Category", "Conformance")]
public sealed class AvifRoundTripDecodeTests
{
    public static TheoryData<int> SettingsCases => ModeInfoRoundTripTests.CaseIndexes;

    public static IEnumerable<TheoryDataRow<string>> CorpusCases() =>
        AvifEncodeCorpus.CaseIds.Select(id => new TheoryDataRow<string>(id));

    [Theory]
    [MemberData(nameof(SettingsCases))]
    public void Settings_case_decodes_to_the_reconstruction(int index)
    {
        ModeInfoRoundTripTests.Case test = ModeInfoRoundTripTests.Cases[index];
        Av1EncodedFrame encoded = Av1FrameEncoder.Encode(
            ModeInfoRoundTripTests.Pattern(test),
            test.Settings,
            CancellationToken.None
        );
        AssertDecodes(encoded, test.Name);
    }

    [Theory]
    [MemberData(nameof(CorpusCases))]
    public void Corpus_case_decodes_to_the_reconstruction(string id)
    {
        JsonElement row = AvifEncodeCorpus.Case(id);
        AvifEncodeCorpus.SkipOrFail(AvifEncodeCorpus.Files(row));
        var frames = new List<Av1EncodedFrame>();
        Av1FrameEncoder.FrameHook = frames.Add;
        try
        {
            AvifRoundTrip.EncodeCase(row, AvifEncodeCorpus.Root);
        }
        finally
        {
            Av1FrameEncoder.FrameHook = null;
        }

        Assert.NotEmpty(frames);
        for (int i = 0; i < frames.Count; i++)
            AssertDecodes(frames[i], $"{id} frame {i}");
    }

    // Odd sides leave blocks reaching past the picture, and the stripes of 16 samples ask for halved blocks (at qindex 33
    // they lie exactly on speed 9's threshold), so every split a layout allows or forbids is asked for.
    [Theory]
    [InlineData(Av1ChromaLayout.Mono)]
    [InlineData(Av1ChromaLayout.Y420)]
    [InlineData(Av1ChromaLayout.Y422)]
    [InlineData(Av1ChromaLayout.Y444)]
    internal void Small_odd_pictures_decode_to_the_reconstruction(Av1ChromaLayout layout)
    {
        (int Width, int Height)[] sizes = [(1, 1), (7, 33), (31, 17), (33, 47), (65, 63)];
        foreach ((int width, int height) in sizes)
        {
            foreach (int speed in new[] { 6, 9 })
            {
                foreach (int qindex in new[] { 33, 200 })
                {
                    foreach (string content in new[] { "noise", "columns", "rows" })
                    {
                        Av1EncodedFrame encoded = Av1FrameEncoder.Encode(
                            Picture(width, height, layout, content),
                            new Av1EncodeSettings
                            {
                                BaseQIndex = qindex,
                                Layout = layout,
                                Speed = speed,
                            },
                            CancellationToken.None
                        );
                        AssertDecodes(encoded, $"{layout} {width}x{height} speed {speed} qindex {qindex} {content}");
                    }
                }
            }
        }
    }

    private static Av1Picture Picture(int width, int height, Av1ChromaLayout layout, string content)
    {
        var random = new Random(1);
        Av1Plane Plane(int w, int h)
        {
            var plane = new Av1Plane(w, h, 8);
            for (int i = 0; i < plane.Samples.Length; i++)
            {
                plane.Samples[i] = content switch
                {
                    "noise" => (ushort)random.Next(256),
                    "columns" => (ushort)((i % w & 16) == 0 ? 100 : 105),
                    _ => (ushort)((i / w & 16) == 0 ? 100 : 105),
                };
            }

            return plane;
        }

        if (layout == Av1ChromaLayout.Mono)
            return new Av1Picture(Plane(width, height), null, null, layout);
        (int subX, int subY) = Av1SequenceHeader.Subsampling(layout);
        int chromaWidth = (width + subX) >> subX;
        int chromaHeight = (height + subY) >> subY;
        return new Av1Picture(Plane(width, height), Plane(chromaWidth, chromaHeight), Plane(chromaWidth, chromaHeight), layout);
    }

    private static void AssertDecodes(Av1EncodedFrame encoded, string name)
    {
        byte[] unit = [.. encoded.SequenceHeaderObu, .. encoded.FrameObus];
        IReadOnlyList<Av1DecodedFrame> shown = new Av1Decoder().Decode(unit, 0, unit.Length, CancellationToken.None);
        Assert.True(shown.Count == 1, $"{name}: {shown.Count} frames shown");
        AssertSamePicture(encoded.Reconstruction, shown[0].Picture, name);
    }

    internal static void AssertSamePicture(Av1Picture expected, Av1Picture actual, string name)
    {
        Assert.True(expected.Layout == actual.Layout, $"{name}: layout {actual.Layout}, expected {expected.Layout}");
        Av1Plane?[] expectedPlanes = [expected.Y, expected.U, expected.V];
        Av1Plane?[] actualPlanes = [actual.Y, actual.U, actual.V];
        for (int p = 0; p < 3; p++)
        {
            Av1Plane? want = expectedPlanes[p];
            Av1Plane? got = actualPlanes[p];
            if (want is null)
            {
                Assert.Null(got);
                continue;
            }

            Assert.NotNull(got);
            Assert.True(
                want.Width == got.Width && want.Height == got.Height && want.BitDepth == got.BitDepth,
                $"{name}: plane {p} is {got.Width}x{got.Height} at {got.BitDepth} bits, expected {want.Width}x{want.Height} at {want.BitDepth}"
            );
            int mismatch = want.Samples.AsSpan().CommonPrefixLength(got.Samples);
            if (mismatch == want.Samples.Length)
                continue;
            int differing = 0;
            for (int i = mismatch; i < want.Samples.Length; i++)
                differing += want.Samples[i] != got.Samples[i] ? 1 : 0;
            Assert.Fail(
                $"{name}: plane {p} differs at ({mismatch % want.Width}, {mismatch / want.Width}): {got.Samples[mismatch]}, "
                    + $"expected {want.Samples[mismatch]}; {differing} of {want.Samples.Length} samples differ"
            );
        }
    }
}
