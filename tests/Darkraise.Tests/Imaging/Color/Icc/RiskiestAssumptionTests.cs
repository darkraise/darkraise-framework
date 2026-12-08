using System.Text.Json;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color.Icc;

// The epic's riskiest assumption, measured before anything is built on it: a CMYK table profile linked to sRGB lands
// inside the corpus tolerance of LittleCMS on the precise path, and the 17-point fast table inside two 8-bit levels.
[Trait("Category", "Conformance")]
public sealed class RiskiestAssumptionTests
{
    private const int SliceSamples = 10_657;

    private static readonly Lazy<IccCorpus> Corpus = new(IccCorpus.Load);

    public static IEnumerable<TheoryDataRow<string>> PreciseCases() => SliceCases("precise");

    public static IEnumerable<TheoryDataRow<string>> FastCases() => SliceCases("fast8");

    [Theory]
    [MemberData(nameof(PreciseCases))]
    public void The_precise_path_is_within_32_of_littlecms(string id)
    {
        IccCase row = Require(id);
        ushort[] samples = IccCorpus.ReadSamples(row);
        ushort[] expected = IccCorpus.ReadExpected(row);
        Assert.Equal(SliceSamples * 4, samples.Length);
        Assert.Equal(SliceSamples * 3, expected.Length);

        var device = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++)
            device[i] = samples[i] / 65535f;
        var result = new float[expected.Length];
        Link(row).Evaluate(device, result, SliceSamples);

        var actual = new int[expected.Length];
        for (int i = 0; i < actual.Length; i++)
            actual[i] = ToWord(result[i]);
        AssertWithin(id, actual, [.. expected.Select(v => (int)v)], samples, (int)Corpus.Value.Tolerance("precise", "u16"));
    }

    [Theory]
    [MemberData(nameof(FastCases))]
    public void The_fast_table_is_within_two_levels(string id)
    {
        IccCase row = Require(id);
        ushort[] samples = IccCorpus.ReadSamples(row);
        ushort[] expected = IccCorpus.ReadExpected(row);
        Assert.Equal(SliceSamples * 4, samples.Length);

        FastTable8 table = FastTable8.Build(Link(row));
        Assert.Equal(17 * 17 * 17 * 17 * 3, table.Nodes.Length);

        var source = new byte[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            Assert.Equal(0, samples[i] % 257);
            source[i] = (byte)(samples[i] / 257);
        }
        var result = new byte[expected.Length];
        table.Transform(source, result, SliceSamples);

        AssertWithin(
            id,
            [.. result.Select(v => (int)v)],
            [.. expected.Select(v => (v + 128) / 257)],
            samples,
            (int)Corpus.Value.Tolerance("fast8", "u8")
        );
    }

    [Fact]
    public void The_detected_black_point_is_littlecms_s()
    {
        string profile;
        var recorded = new Dictionary<RenderingIntent, double[]>();
        using (JsonDocument source = JsonDocument.Parse(File.ReadAllBytes(IccCorpus.Path("source.json"))))
        {
            JsonElement slice = source.RootElement.GetProperty("slice");
            profile = slice.GetProperty("profile").GetString()!;
            foreach (JsonProperty point in slice.GetProperty("blackPoints").EnumerateObject())
                recorded[Enum.Parse<RenderingIntent>(point.Name)] = [.. point.Value.EnumerateArray().Select(v => v.GetDouble())];
        }
        Assert.Equal(4, recorded.Count);
        Apply(Corpus.Value.Availability(profile));

        var cmyk = new ColorProfile(IccReader.Read(IccCorpus.ReadFile(profile), CancellationToken.None));
        foreach (var (intent, expected) in recorded)
        {
            var (x, y, z) = IccBlackPoint.Detect(cmyk, intent);
            Assert.True(
                Math.Abs(x - expected[0]) <= 1e-4 && Math.Abs(y - expected[1]) <= 1e-4 && Math.Abs(z - expected[2]) <= 1e-4,
                $"{intent}: detected ({x:F6}, {y:F6}, {z:F6}), LittleCMS records ({string.Join(", ", expected)})"
            );
        }
    }

    private static IEnumerable<TheoryDataRow<string>> SliceCases(string path) =>
        Corpus
            .Value.Cases.Where(c => c.Id.StartsWith("slice-", StringComparison.Ordinal) && c.Path == path)
            .Select(c => new TheoryDataRow<string>(c.Id));

    private static IccCase Require(string id)
    {
        IccCase row = Corpus.Value.Cases.Single(c => c.Id == id);
        Apply(Corpus.Value.Availability(row));
        return row;
    }

    private static void Apply(ConformanceVerdict? verdict)
    {
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }

    private static IccPipeline Link(IccCase row)
    {
        var source = new ColorProfile(IccReader.Read(IccCorpus.ReadFile(row.Source), CancellationToken.None));
        ColorProfile target = IccProfileReader.Read(IccCorpus.ReadFile(row.Target));
        return IccLink.Build(source, target, row.Intent, row.BlackPointCompensation);
    }

    // LittleCMS's rounding of a float to a 16-bit word: half up, saturated.
    private static int ToWord(float value)
    {
        double d = (value * 65535.0) + 0.5;
        return d <= 0 ? 0
            : d >= 65535.0 ? 65535
            : (int)Math.Floor(d);
    }

    private static void AssertWithin(string id, int[] actual, int[] expected, ushort[] samples, int tolerance)
    {
        int worst = 0,
            at = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            int error = Math.Abs(actual[i] - expected[i]);
            if (error > worst)
            {
                worst = error;
                at = i;
            }
        }
        int sample = at / 3;
        Assert.True(
            worst <= tolerance,
            $"{id}: the worst error is {worst} (allowed {tolerance}) at sample {sample}, channel {at % 3}: CMYK "
                + $"({samples[sample * 4]}, {samples[(sample * 4) + 1]}, {samples[(sample * 4) + 2]}, {samples[(sample * 4) + 3]}) "
                + $"gives {actual[at]}, LittleCMS {expected[at]}"
        );
    }
}
