using System.Text.Json;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.GoPro;

// Small pictures of camera files' own coefficients against GoPro's decoder (conformance/raw-vendor-gopro).
public class GoProCorpusTests
{
    private static readonly IReadOnlyList<VendorCase> s_cases = VendorCase.Load("gopro");

    public static TheoryData<string> Cases => [.. s_cases.Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_sample_is_the_references_on_any_number_of_workers(string id)
    {
        VendorCase item = GprFile.Case(id);
        foreach (int workers in (int[])[1, 3, 8])
        {
            using IByteSource source = item.Open();
            using RawFrame frame = new DngReader().ReadFrame(source, Context(workers));
            item.AssertSamples(frame);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_facts_are_the_files_tags(string id)
    {
        VendorCase item = GprFile.Case(id);
        using IByteSource source = item.Open();
        using RawFrame frame = new DngReader().ReadFrame(source, Context());
        RawFrameFacts facts = frame.Facts;

        Assert.Equal(new RectI(0, 0, frame.Width, frame.Height), facts.ActiveArea);
        Assert.Equal(new RectI(0, 0, frame.Width, frame.Height), facts.Crop);
        Assert.Equal(Numbers(item, "pattern"), facts.Mosaic!.Colors.Select(color => (double)color));
        Assert.Equal(Numbers(item, "black"), facts.Levels.Black);
        Assert.Equal(Numbers(item, "white"), facts.Levels.White);
    }

    private static double[] Numbers(VendorCase item, string fact) =>
        [.. item.Facts.GetProperty(fact).EnumerateArray().Select(value => value.GetDouble())];
}
