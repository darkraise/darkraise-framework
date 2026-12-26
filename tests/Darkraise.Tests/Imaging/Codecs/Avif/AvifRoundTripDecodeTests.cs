using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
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
