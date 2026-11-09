using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DfpDevelopGeometryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Brighter => DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 0.5 } };

    private static async Task<JsonDocument> SectionAsync(string path) =>
        JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
                ?? throw new InvalidOperationException("no develop section was written")
        );

    private static async Task StripBaseShapeAsync(string path)
    {
        using var section = await SectionAsync(path);
        var kept = new Dictionary<string, JsonElement>();
        foreach (var member in section.RootElement.EnumerateObject())
            if (member.Name != "baseShape")
                kept[member.Name] = member.Value.Clone();
        await DevelopTestHarness.SetManifestDevelopAsync(path, JsonSerializer.Serialize(kept));
    }

    [Fact]
    public async Task Capture_RecordsTheBaseLayersShape()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var state = h.Document.CurrentRevision.Develop!;
        Assert.Equal(new DevelopBaseShape(new PointI(0, 0), new SizeI(512, 384), TileFormat.Bgra8), state.BaseShape);
        Assert.True(state.Geometry.IsIdentity);
    }

    [Fact]
    public async Task AnIdentityGeometry_WritesSchema1_AndNoGeometry()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        using var section = await SectionAsync(path);
        Assert.Equal(1, section.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.False(section.RootElement.TryGetProperty("geometry", out _));
        var shape = section.RootElement.GetProperty("baseShape");
        Assert.Equal(512, shape.GetProperty("width").GetInt32());
        Assert.Equal("Bgra8", shape.GetProperty("format").GetString());
    }

    [Fact]
    public async Task ANonIdentityGeometry_WritesSchema2_AndRoundTrips()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        var geometry = new DevelopGeometry(DevelopOrientation.Rotate90, 3.25, new PointD(-16, 8.5));
        await h.SetDevelopGeometryAsync(geometry);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        using (var section = await SectionAsync(path))
        {
            Assert.Equal(2, section.RootElement.GetProperty("schemaVersion").GetInt32());
            var g = section.RootElement.GetProperty("geometry");
            Assert.Equal(6, g.GetProperty("orientation").GetInt32());
        }

        var reopened = await h.OpenAsync(path);
        var state = reopened.CurrentRevision.Develop!;
        Assert.Equal(geometry, state.Geometry);
        Assert.Equal(h.Document.CurrentRevision.Develop!.BaseShape, state.BaseShape);
    }

    [Fact]
    public async Task AGeometryReturnedToIdentity_WritesSchema1Again()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.SetDevelopGeometryAsync(new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(4, 4)));
        string first = h.TempDfpPath();
        await h.SaveAsync(first);
        var reopened = await h.OpenAsync(first);
        string second = h.TempDfpPath();
        await h.SaveAsync(reopened, second);
        using (var section = await SectionAsync(second))
            Assert.Equal(2, section.RootElement.GetProperty("schemaVersion").GetInt32());

        await h.SetDevelopGeometryAsync(DevelopGeometry.Identity);
        string third = h.TempDfpPath();
        await h.SaveAsync(third);
        using var again = await SectionAsync(third);
        Assert.Equal(1, again.RootElement.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public async Task AFileWithoutBaseShape_TakesTheBaseOffsetAsItsOrigin()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.MoveBaseLayerToAsync(new PointI(-24, 16));
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        await StripBaseShapeAsync(path);

        var state = (await h.OpenAsync(path)).CurrentRevision.Develop!;
        Assert.Equal(new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(-24, 16)), state.Geometry);
        Assert.Equal(new PointI(-24, 16), state.BaseShape!.Value.Offset);
    }

    [Fact]
    public async Task AFileWithoutBaseShape_WhoseBaseSizeDiffers_HasNone()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.ReplaceBaseSurfaceAsync(new SizeI(256, 192));
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        await StripBaseShapeAsync(path);

        var state = (await h.OpenAsync(path)).CurrentRevision.Develop!;
        Assert.Null(state.BaseShape);
        Assert.True(state.Geometry.IsIdentity);
    }

    [Fact]
    public async Task AStoredBaseShape_IsReadAsWritten_EvenWhenTheLayerNoLongerMatches()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        var recorded = h.Document.CurrentRevision.Develop!.BaseShape;
        await h.ReplaceBaseSurfaceAsync(new SizeI(256, 192));
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var state = (await h.OpenAsync(path)).CurrentRevision.Develop!;
        Assert.Equal(recorded, state.BaseShape);
    }

    [Theory]
    [InlineData("{\"orientation\":9,\"angle\":0,\"originX\":0,\"originY\":0}")]
    [InlineData("{\"orientation\":1,\"angle\":-45,\"originX\":0,\"originY\":0}")]
    [InlineData("{\"orientation\":1,\"angle\":46,\"originX\":0,\"originY\":0}")]
    public async Task AnUnreadableGeometry_DropsTheSectionWithAWarning(string geometryJson)
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.SetDevelopGeometryAsync(new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(4, 4)));
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        string section =
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
            ?? throw new InvalidOperationException("no develop section was written");
        using (var parsed = JsonDocument.Parse(section))
        {
            string written = parsed.RootElement.GetProperty("geometry").GetRawText();
            await DevelopTestHarness.SetManifestDevelopAsync(
                path,
                section.Replace(written, geometryJson, StringComparison.Ordinal)
            );
        }

        var opened = await h.OpenWithWarningsAsync(path);
        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Contains(opened.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceMissing);
    }

    [Theory]
    [InlineData("width", "0")]
    [InlineData("width", "-5")]
    [InlineData("height", "0")]
    [InlineData("format", "\"Rgba32\"")]
    public async Task AMalformedStoredBaseShape_IsDropped_AndTheNextEntryReCaptures(string field, string rawValue)
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        using (var section = await SectionAsync(path))
        {
            var kept = new Dictionary<string, JsonElement>();
            foreach (var member in section.RootElement.EnumerateObject())
                kept[member.Name] = member.Value.Clone();
            var shape = new Dictionary<string, JsonElement>();
            foreach (var member in kept["baseShape"].EnumerateObject())
                shape[member.Name] = member.Value.Clone();
            using (var value = JsonDocument.Parse(rawValue))
                shape[field] = value.RootElement.Clone();
            kept["baseShape"] = JsonSerializer.SerializeToElement(shape);
            await DevelopTestHarness.SetManifestDevelopAsync(path, JsonSerializer.Serialize(kept));
        }

        var reopened = await h.OpenAsync(path);
        Assert.Null(reopened.CurrentRevision.Develop!.BaseShape);
        await using var session = await reopened.BeginDevelopAsync(Ct);
        Assert.True(reopened.LastDevelopEntryRecaptured);
    }
}
