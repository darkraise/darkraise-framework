using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Demosaic;

public class DemosaicReferenceTests
{
    public static TheoryData<string, string> References()
    {
        var data = new TheoryData<string, string>();
        foreach (
            RawCorpusCase sample in RawCorpusCase.All.Where(sample => sample.Id.StartsWith("demosaic-", StringComparison.Ordinal))
        )
        {
            foreach (RawReference reference in sample.References)
                data.Add(sample.Id, reference.File);
        }

        return data;
    }

    // Exact everywhere, the seams between X-Trans tiles included, but for the corner ClearLoneCorners names.
    [Theory]
    [MemberData(nameof(References))]
    public void A_picture_equals_LibRaws(string id, string file)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        RawReference reference = sample.References.Single(reference => reference.File == file);
        RawStage expected = reference.Read();
        var pattern = new RawMosaic(
            (int)sample.Values(33421)[1],
            (int)sample.Values(33421)[0],
            [.. sample.Values(33422).Select(color => (byte)color)]
        );
        ushort[] samples = sample.StoredSamples();
        bool shot = reference.Gains == "shot";
        ushort[] actual = DemosaicRun.Interpolate(
            samples,
            expected.Width,
            expected.Height,
            pattern,
            reference.Method is "ahd" or "xtrans3" ? DemosaicMethod.Best : DemosaicMethod.Fast,
            shot ? DemosaicRun.ShotGains : DemosaicRun.UnityGains,
            workers: 3,
            rgbCam: new DngReader()
                .ReadColor(ByteSource.FromMemory(File.ReadAllBytes(sample.FilePath)), RawCorpusCase.Context())
                .RgbCam
        );

        DemosaicRun.ClearLoneCorners(actual, expected.Width, expected.Height, pattern);
        AssertSame(
            shot ? DemosaicRun.WithoutShotGains(expected.Integers, samples, expected.Width, pattern) : expected.Integers,
            actual,
            expected.Width
        );
    }

    private static void AssertSame(ReadOnlySpan<ushort> wanted, ReadOnlySpan<ushort> actual, int width)
    {
        Assert.Equal(wanted.Length, actual.Length);
        int differing = 0;
        string first = "";
        for (int i = 0; i < wanted.Length; i++)
        {
            if (wanted[i] == actual[i])
                continue;

            if (differing++ == 0)
                first = $"x {i / 3 % width} y {i / 3 / width} channel {i % 3}: {actual[i]}, not {wanted[i]}";
        }

        Assert.True(differing == 0, $"{differing} of {wanted.Length} samples differ, the first at {first}");
    }
}
