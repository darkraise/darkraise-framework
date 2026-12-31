using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Tiff;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Dng;

public class DngColorTests
{
    // The reciprocal row sums of the two matrices times linear sRGB to XYZ, by exact fractions.
    private static readonly double[] s_daylight = [2.1251654502, 0.9439765408, 1.3386053150];
    private static readonly double[] s_tungsten = [2.0965113066, 0.9357647071, 1.1257777243];

    public static TheoryData<string> WithFacts =>
        [
            .. RawCorpusCase
                .All.Where(sample => sample.References.Any(reference => reference.Stage == "facts"))
                .Select(sample => sample.Id),
        ];

    [Fact]
    public void Ten_cases_have_facts() => Assert.Equal(10, WithFacts.Count);

    // To the last bit: the X-Trans interpolation gives other samples for a matrix that differs there.
    [Theory]
    [MemberData(nameof(WithFacts))]
    public void The_colour_facts_are_those_of_libraw(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        RawReference reference = sample.References.Single(reference => reference.Stage == "facts");
        using JsonDocument facts = JsonDocument.Parse(
            File.ReadAllBytes(VerificationAssets.Path(RawCorpusCase.Root + reference.File))
        );

        RawCameraColor color = DngTestFile.Color(File.ReadAllBytes(sample.FilePath));

        Assert.Equal(("Darkraise", "Synthetic"), (color.Make, color.Model));
        Assert.Equal(Floats(facts, "preMul"), color.PreMul);
        Assert.Equal(Floats(facts, "rgbCam"), color.RgbCam);

        // LibRaw does not read AsShotWhiteXY. These are the reciprocals of the matrix times (x / y, 1, (1 - x - y) / y).
        if (id == "colour-white-xy")
            Close([2.1253072086, 0.9439301205, 1.3383717946, 0], color.CamMul, reference.Tolerance);
        else
            Assert.Equal(Floats(facts, "camMul"), color.CamMul);
    }

    // LibRaw's numbers for the neutral of a Sigma fp, whose first reciprocal is 1.97265625 in doubles.
    [Fact]
    public void The_gains_are_reciprocals_of_a_neutral_in_floats()
    {
        RawCameraColor color = DngTestFile.Color(
            DngTestFile.Build(raw => raw.Set(50728, 5, 256 | 505UL << 32, 512 | 512UL << 32, 256 | 428UL << 32))
        );

        Assert.Equal([1.97265613f, 1, 1.671875f, 0], color.CamMul);
    }

    [Theory]
    [InlineData(17, 21, true)]
    [InlineData(17, 20, true)]
    [InlineData(20, 17, false)]
    [InlineData(20, 22, true)]
    [InlineData(23, 17, false)]
    [InlineData(10, 20, false)]
    [InlineData(17, 0, true)]
    [InlineData(0, 21, true)]
    [InlineData(21, 255, false)]
    [InlineData(0, 0, true)]
    [InlineData(21, 21, true)]
    public void The_matrix_calibrated_nearest_daylight_is_taken(int first, int second, bool takesSecond)
    {
        RawCameraColor color = DngTestFile.Color(
            DngTestFile.Build(raw =>
                raw.Rationals(50721, DngTestFile.MatrixA)
                    .Rationals(50722, DngTestFile.MatrixD65)
                    .Short(50778, first)
                    .Short(50779, second)
            )
        );

        Close(takesSecond ? s_daylight : s_tungsten, color.PreMul[..3], 1e-6);
    }

    [Fact]
    public void A_third_calibration_is_taken_when_it_is_the_nearest()
    {
        RawCameraColor color = DngTestFile.Color(
            DngTestFile.Build(raw =>
                raw.Rationals(50721, DngTestFile.MatrixA)
                    .Rationals(50722, DngTestFile.MatrixA)
                    .Rationals(52531, DngTestFile.MatrixD65)
                    .Short(50778, 17)
                    .Short(50779, 23)
                    .Short(52529, 21)
            )
        );

        Close(s_daylight, color.PreMul[..3], 1e-6);
    }

    // DNG specification, chapter 6: with other signatures the calibration was made against another reference camera.
    [Theory]
    [InlineData("a", "a", 2)]
    [InlineData("a", "b", 1)]
    [InlineData("a", null, 1)]
    [InlineData(null, null, 2)]
    public void A_camera_calibration_counts_only_for_its_own_profile(string? camera, string? profile, double divisor)
    {
        RawCameraColor color = DngTestFile.Color(
            DngTestFile.Build(raw =>
            {
                raw.Rationals(50723, 20000, 0, 0, 0, 20000, 0, 0, 0, 20000);
                if (camera is not null)
                    raw.Ascii(50931, camera);
                if (profile is not null)
                    raw.Ascii(50932, profile);
            })
        );

        Close([.. s_daylight.Select(gain => gain / divisor)], color.PreMul[..3], 1e-6);
    }

    [Theory]
    [InlineData(5000, 10000, 6250, new[] { 2, 1, 1.6, 0 })]
    [InlineData(0, 0, 0, new double[] { 0, 0, 0, 0 })]
    [InlineData(5000, 10000, 0, new double[] { 0, 0, 0, 0 })]
    public void A_neutral_with_a_zero_counts_as_none(int red, int green, int blue, double[] gains) =>
        Close(gains, DngTestFile.Color(DngTestFile.Build(raw => raw.Rationals(50728, red, green, blue))).CamMul, 1e-6);

    [Fact]
    public void A_file_without_colour_tags_has_unit_colours()
    {
        RawCameraColor grey = DngTestFile.Color(File.ReadAllBytes(RawCorpusCase.Get("none-linear-gray16").FilePath));
        RawCameraColor mosaic = DngTestFile.Color(DngTestFile.Build(raw => raw.Remove(50721)));

        foreach (RawCameraColor color in new[] { grey, mosaic })
        {
            Assert.Equal([0, 0, 0, 0], color.CamMul);
            Assert.Equal([1, 1, 1, 0], color.PreMul);
            Assert.Equal([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], color.RgbCam);
        }
    }

    [Fact]
    public void A_file_without_make_and_model_is_named_by_its_unique_model()
    {
        RawCameraColor color = DngTestFile.Color(DngTestFile.Build(raw => raw.Ascii(50708, "Blackmagic URSA 4K  ")));

        Assert.Equal(("", "Blackmagic URSA 4K"), (color.Make, color.Model));
    }

    [Theory]
    [InlineData(new double[] { 1, 0, 0, 0, 1, 0, 1, 1, 0 })]
    [InlineData(new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
    [InlineData(new double[] { double.NaN, 0, 0, 0, 1, 0, 0, 0, 1 })]
    [InlineData(new double[] { double.PositiveInfinity, 0, 0, 0, 1, 0, 0, 0, 1 })]
    [InlineData(new double[] { 1e-300, 0, 0, 0, 1, 0, 0, 0, 1 })]
    public void A_matrix_without_a_finite_inverse_is_refused(double[] matrix) =>
        Assert.Throws<MalformedFileException>(() => CameraColorBuilder.Create(matrix, [], "", ""));

    private static float[] Floats(JsonDocument facts, string name) =>
        [.. facts.RootElement.GetProperty(name).EnumerateArray().Select(number => number.GetSingle())];

    private static void Close(double[] expected, float[] actual, double tolerance)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, tolerance);
    }
}
