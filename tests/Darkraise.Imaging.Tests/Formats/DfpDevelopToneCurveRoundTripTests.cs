using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Tests.Develop;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DfpDevelopToneCurveRoundTripTests
{
    private static DevelopCurve Curve(params (double X, double Y)[] points) =>
        new([.. points.Select(p => new PointD(p.X, p.Y))]);

    private static DevelopParameters Styled =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.5 },
            ToneCurve = new ToneCurveSettings
            {
                Lights = 30,
                Shadows = -20,
                MidtoneSplit = 45,
                Composite = Curve((0, 0), (0.3, 0.25), (0.7, 0.8), (1, 1)),
                Blue = Curve((0, 0.05), (1, 0.95)),
            },
            Hsl = new HslSettings
            {
                Blue = new HslBand { Saturation = -40, Luminance = -25 },
                Orange = new HslBand { Hue = 15 },
            },
        };

    private static DevelopParameters Plain =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = -0.75 },
        };

    private static async Task<JsonElement> SavedParametersAsync(string path)
    {
        string section =
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
            ?? throw new InvalidOperationException("no develop section was written");
        using var doc = JsonDocument.Parse(section);
        return doc.RootElement.GetProperty("parameters").Clone();
    }

    [Fact]
    public async Task CurveAndHsl_SurviveASaveAndOpen()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Styled);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var reopened = await h.OpenAsync(path);

        Assert.Equal(Styled, reopened.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task AMovedSplitAlone_SurvivesASaveAndOpen()
    {
        var split = DevelopParameters.Defaults with
        {
            ToneCurve = new ToneCurveSettings { HighlightSplit = 70 },
        };
        Assert.True(split.IsIdentity); // renders as identity, and must still be saved

        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(split with { Tone = new ToneSettings { ExposureEv = 0.1 } });
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        var reopened = await h.OpenAsync(path);

        Assert.Equal(70, reopened.CurrentRevision.Develop!.Parameters.ToneCurve.HighlightSplit);
    }

    /// <summary>What v0.29 writes for a document with no curve and no HSL: the new members must not
    /// appear, and the ones that do must keep their order, so an untouched document saves the same
    /// develop JSON it did before.</summary>
    [Fact]
    public async Task AnUntouchedDocument_WritesExactlyTheV029ParameterMembers()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Plain);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var names = (await SavedParametersAsync(path)).EnumerateObject().Select(m => m.Name);

        Assert.Equal(["whiteBalance", "tone", "presence", "isIdentity"], names);
    }

    [Fact]
    public async Task ResettingCurveAndHsl_AfterAReopen_RemovesThemFromTheFile()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Styled);
        string first = h.TempDfpPath();
        await h.SaveAsync(first);

        // Reopened, so the document carries the PersistedSection the unknown-member splice reads.
        var reopened = await h.OpenAsync(first);
        await DevelopTestHarness.CommitDevelopOnAsync(reopened, Plain);
        string second = h.TempDfpPath();
        await h.SaveAsync(reopened, second);

        var parameters = await SavedParametersAsync(second);
        Assert.False(parameters.TryGetProperty("toneCurve", out _));
        Assert.False(parameters.TryGetProperty("hsl", out _));
        var again = await h.OpenAsync(second);
        Assert.Equal(Plain, again.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task AnUnknownMember_SurvivesBesideACurve()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Styled);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        await DevelopTestHarness.InjectUnknownDevelopFieldAsync(path, "futureGroup", "42");

        var reopened = await h.OpenAsync(path);
        string resaved = h.TempDfpPath();
        await h.SaveAsync(reopened, resaved);

        string section = (await DevelopTestHarness.ReadManifestDevelopAsync(resaved))!;
        Assert.Contains("futureGroup", section, StringComparison.Ordinal);
        Assert.True((await SavedParametersAsync(resaved)).TryGetProperty("toneCurve", out _));
    }

    public static TheoryData<string, string, string> Hostile =>
        new()
        {
            { "null points", "toneCurve", """{"composite":{"points":null}}""" },
            { "numeric points", "toneCurve", """{"red":{"points":3}}""" },
            {
                "seventeen points",
                "toneCurve",
                "{\"green\":{\"points\":["
                    + string.Join(
                        ",",
                        Enumerable
                            .Range(0, 17)
                            .Select(i =>
                                string.Create(
                                    System.Globalization.CultureInfo.InvariantCulture,
                                    $"{{\"x\":{i / 16.0},\"y\":0.5}}"
                                )
                            )
                    )
                    + "]}}"
            },
            { "slider out of range", "toneCurve", """{"highlights":250}""" },
            {
                "infinite coordinate",
                "toneCurve",
                """{"blue":{"points":[{"x":0,"y":0},{"x":1e400,"y":1}]}}"""
            },
            { "infinite hsl", "hsl", """{"red":{"hue":1e400}}""" },
        };

    [Theory]
    [MemberData(nameof(Hostile))]
    public async Task AHostileToneCurveOrHsl_WarnsAndOpens(string why, string member, string json)
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Plain);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var section = JsonNode.Parse((await DevelopTestHarness.ReadManifestDevelopAsync(path))!)!;
        section["parameters"]![member] = JsonNode.Parse(json);
        await DevelopTestHarness.SetManifestDevelopAsync(path, section.ToJsonString());

        var opened = await h.OpenWithWarningsAsync(path);

        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Contains(opened.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceMissing);
        Assert.NotEmpty(opened.Document.CurrentRevision.Root.Children);
        Assert.False(string.IsNullOrEmpty(why));
    }
}
