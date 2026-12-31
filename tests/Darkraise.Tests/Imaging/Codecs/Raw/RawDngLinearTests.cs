using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Correction;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

// Every reference of the linear stage from the file's own bytes: the reader decides how a sample is kept until the levels
// apply, and what a frame drops of it shows only after them.
public class RawDngLinearTests
{
    public static TheoryData<string> Linear =>
        [
            .. RawCorpusCase
                .All.Where(sample => sample.References.Any(reference => reference.Stage == "linear"))
                .Select(sample => sample.Id),
        ];

    [Theory]
    [MemberData(nameof(Linear))]
    public void A_file_is_read_and_linearized_as_dng_validate_does(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        RawStage expected = sample.Read("linear");
        double tolerance = sample.References.Single(reference => reference.Stage == "linear").Tolerance;
        IByteSource source = ByteSource.FromMemory(File.ReadAllBytes(sample.FilePath));
        using RawFrame frame = new DngReader().ReadFrame(source, RawCorpusCase.Context());

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        Assert.Equal((expected.Width, expected.Height, expected.Channels), (picture.Width, picture.Height, picture.Channels));
        ushort[] samples = CorrectionFrames.Samples(picture);
        int worst = 0;
        for (int i = 0; i < samples.Length; i++)
            worst = Math.Max(worst, Math.Abs(samples[i] - expected.Integers[i]));
        Assert.InRange(worst, 0, tolerance);
    }

    [Fact]
    public void Every_linear_reference_is_compared() => Assert.Equal(25, Linear.Count);
}
