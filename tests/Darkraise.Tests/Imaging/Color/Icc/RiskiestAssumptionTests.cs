using System.Text.Json;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color.Icc;

// The epic's riskiest assumption, measured before anything is built on it: the 17-point fast table of a CMYK table
// profile linked to sRGB lands inside two 8-bit levels of LittleCMS. IccConformanceTests holds the precise path of the
// same slice to its tolerance.
[Trait("Category", "Conformance")]
public sealed class RiskiestAssumptionTests
{
    private const int SliceSamples = 10_657;

    private static readonly Lazy<IccCorpus> Corpus = new(IccCorpus.Load);

    public static IEnumerable<TheoryDataRow<string>> FastCases() => SliceCases("fast8");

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

        var cmyk = ColorProfile.Parse(IccCorpus.ReadFile(profile));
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
        var source = ColorProfile.Parse(IccCorpus.ReadFile(row.Source));
        var target = ColorProfile.Parse(IccCorpus.ReadFile(row.Target));
        return IccLink.Build(source, target, row.Intent, row.BlackPointCompensation);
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
