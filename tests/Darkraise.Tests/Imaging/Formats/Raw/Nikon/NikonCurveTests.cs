using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Nikon;

public class NikonCurveTests
{
    private const string FirstSamples = "0100 0200 0300 0400";

    // Five entries over 4096 numbers, 1024 apart, or over the 1024 of the later mark, 256 apart. The last two of the 4096
    // give the same sample.
    [Theory]
    [InlineData("4420", 1024, 4095)]
    [InlineData("4440", 256, 1024)]
    public void A_stepped_curve_is_a_line_between_its_entries(string mark, int step, int range)
    {
        NikonCurve curve = Read($"{mark} {FirstSamples} 0500 0000 6400 2C01 5802 E803" + new string('0', 1080) + "0700");

        Assert.Equal([1, 2, 3, 4], curve.FirstSamples);
        Assert.Equal((7, false), (curve.Split, curve.IsLossless));
        Assert.Equal(range, curve.Range);
        Assert.Equal(
            [0, 50, 100, 200, 300, 600, 900],
            ((int[])[0, step / 2, step, step * 3 / 2, step * 2, step * 3, step * 15 / 4]).Select(at => (int)curve.Samples[at])
        );
    }

    [Fact]
    public void Numbers_that_give_the_last_sample_again_are_out_of_range()
    {
        NikonCurve curve = Read($"4410 {FirstSamples} 0600 0000 0100 0400 0900 0900 0900");

        Assert.Equal(4, curve.Range);
        Assert.Equal([0, 1, 4, 9, 9, 9], curve.Samples[..6].Select(sample => (int)sample));
        Assert.Equal(0, curve.Split);
    }

    [Fact]
    public void Lossless_samples_are_their_numbers()
    {
        NikonCurve curve = Read($"4630 {FirstSamples}");

        Assert.Equal((4096, 0, true), (curve.Range, curve.Split, curve.IsLossless));
        Assert.Equal(1234, curve.Samples[1234]);
    }

    // The first cameras leave 2110 bytes before the numbers.
    [Theory]
    [InlineData("4458")]
    [InlineData("4910")]
    public void An_early_entry_has_its_numbers_further_on(string mark)
    {
        NikonCurve curve = Read(mark + new string('0', 4220) + $"{FirstSamples} 0300 0000 0200 0500");

        Assert.Equal([1, 2, 3, 4], curve.FirstSamples);
        Assert.Equal(3, curve.Range);
        Assert.Equal(5, curve.Samples[2]);
    }

    [Theory]
    [InlineData("44")]
    [InlineData("4420 0100")]
    [InlineData("4410 0100 0200 0300 0400 0000")]
    [InlineData("4410 0100 0200 0300 0400 0100 0000")]
    [InlineData("4410 0100 0200 0300 0400 0240 0000")]
    [InlineData("4410 0100 0200 0300 0400 0300 0000 0100")]
    [InlineData("4420 0100 0200 0300 0400 0220 0000")]
    [InlineData("4440 0100 0200 0300 0400 0208 0000")]
    [InlineData("4420 0100 0200 0300 0400 0200 0000 0010")]
    public void A_damaged_entry_fails_with_a_format_exception(string entry) =>
        Assert.Throws<MalformedFileException>(() => Read(entry));

    [Fact]
    public void A_file_without_the_entry_fails_with_a_format_exception()
    {
        using IByteSource source = Source([0]);

        Assert.Throws<MalformedFileException>(() => NikonCurve.Read(source, null, 12));
    }

    private static NikonCurve Read(string entry)
    {
        using IByteSource source = Source(
            new NikonTestFile
            {
                Width = 1,
                Height = 1,
                Strips =
                [
                    [0],
                ],
            }
                .Note(0x96, 7, entry)
                .Build()
        );
        return NikonCurve.Read(source, VendorTiff.Open(source, 0, Context()).OpenMakerNote(), 12);
    }
}
