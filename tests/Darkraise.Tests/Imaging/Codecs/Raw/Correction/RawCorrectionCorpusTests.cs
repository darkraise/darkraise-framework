using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Correction;

public class RawCorrectionCorpusTests
{
    public static TheoryData<string> Linear => Cases("linear", "levels-", "opcode-");

    public static TheoryData<string> Pictures => Cases("picture", "opcode3-");

    [Theory]
    [MemberData(nameof(Linear))]
    public void A_frame_is_linearized_as_dng_validate_does(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        using RawFrame frame = CorrectionFrames.FromCase(sample);

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context(workers: 3));

        AssertClose(sample, "linear", picture);
    }

    [Theory]
    [MemberData(nameof(Pictures))]
    public void A_third_list_changes_the_picture_as_dng_validate_does(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        using RawFrame frame = CorrectionFrames.FromCase(sample);
        RawPicture linear = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        using RawPicture picture = Finish(linear, frame, RawCorpusCase.Context());

        AssertClose(sample, "picture", picture);
    }

    [Fact]
    public void Every_case_of_both_stages_is_compared()
    {
        Assert.Equal(20, Linear.Count);
        Assert.Equal(6, Pictures.Count);
    }

    [Theory]
    [InlineData("levels-black-pattern")]
    [InlineData("levels-float32")]
    [InlineData("opcode-bad-list")]
    [InlineData("opcode-gain-map")]
    [InlineData("opcode3-warp-lateral")]
    public void The_samples_do_not_depend_on_the_workers(string id)
    {
        ushort[] one = Decode(id, 1);

        Assert.Equal(one, Decode(id, 8));
    }

    [Fact]
    public void An_unknown_mandatory_opcode_refuses_the_file()
    {
        RawCorpusCase sample = RawCorpusCase.Get("refuse-mandatory-opcode");

        Assert.Throws<UnsupportedFormatException>(() => CorrectionFrames.FromCase(sample));
    }

    private static ushort[] Decode(string id, int workers)
    {
        using RawFrame frame = CorrectionFrames.FromCase(RawCorpusCase.Get(id));
        RawPicture linear = RawLinearizer.Linearize(frame, RawCorpusCase.Context(workers));
        using RawPicture picture = Finish(linear, frame, RawCorpusCase.Context(workers));
        return CorrectionFrames.Samples(picture);
    }

    private static RawPicture Finish(RawPicture linear, RawFrame frame, RawDecodeContext context) =>
        RawLinearizer.Apply(linear, frame.Facts.PictureCorrections, context, RawLinearizer.BufferBytes(frame));

    private static void AssertClose(RawCorpusCase sample, string stage, RawPicture picture)
    {
        RawStage reference = sample.Read(stage);
        Assert.Equal((reference.Width, reference.Height, reference.Channels), (picture.Width, picture.Height, picture.Channels));
        ushort[] samples = CorrectionFrames.Samples(picture);
        double tolerance = sample.References.Single(entry => entry.Stage == stage).Tolerance;
        int over = 0;
        int worst = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            int difference = Math.Abs(samples[i] - reference.Integers[i]);
            over += difference > tolerance ? 1 : 0;
            worst = Math.Max(worst, difference);
        }

        Assert.True(
            over == 0,
            $"{sample.Id}: {over} of {samples.Length} samples differ by more than {tolerance}, at most by {worst}"
        );
    }

    private static TheoryData<string> Cases(string stage, params string[] prefixes) =>
        [
            .. RawCorpusCase
                .All.Where(sample => prefixes.Any(prefix => sample.Id.StartsWith(prefix, StringComparison.Ordinal)))
                .Where(sample => sample.References.Any(reference => reference.Stage == stage))
                .Select(sample => sample.Id),
        ];
}
