using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// A .dfp is untrusted: a value the commands refuse is refused by the reader too, and before anything is rendered.
[Collection("VerificationHooks")]
public sealed class DfpValueCheckTests
{
    private const string Color = """{"r":0,"g":0,"b":0,"a":255}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() => TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static string NewPath() => Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");

    // Saves a document of one layer, changes its manifest and gives the open document to `check`.
    private static async Task OpenChanged(Action<JsonNode> change, Func<EngineRuntime, OpenResult, Task> check)
    {
        string path = NewPath();
        try
        {
            await using var engine = NewEngine();
            var doc = await engine.Documents.CreateAsync(
                new SizeI(16, 16),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            await engine.Documents.SaveAsync(doc, path, ct: Ct);
            DfpManifestCapTests.MutateManifest(path, change);
            await check(engine, await engine.Documents.OpenAsync(path, ct: Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task AssertRefused(Action<JsonNode> change) =>
        await Assert.ThrowsAsync<MalformedFileException>(() =>
            OpenChanged(change, (_, _) => throw new InvalidOperationException("The document opened."))
        );

    private static JsonNode Layer(JsonNode manifest) => manifest["root"]!["children"]![0]!;

    private static void AddNode(JsonNode manifest, string node) =>
        manifest["root"]!["children"]!.AsArray().Add(JsonNode.Parse(node));

    [Theory]
    [InlineData("opacity", "5")]
    [InlineData("opacity", "-3")]
    [InlineData("opacity", "1e38")]
    [InlineData("fillOpacity", "1.5")]
    [InlineData("blendMode", "\"99\"")]
    [InlineData("id", "0")]
    public Task ALayerValueOutOfRange_IsRefused(string member, string value) =>
        AssertRefused(m => Layer(m)[member] = JsonNode.Parse(value));

    [Theory]
    [InlineData("ppi", "0")]
    [InlineData("ppi", "-1e300")]
    [InlineData("ppi", "1e999")]
    [InlineData("colorDepth", "\"99\"")]
    [InlineData("colorType", "\"99\"")]
    public Task ACanvasValueOutOfRange_IsRefused(string member, string value) =>
        AssertRefused(m => m["canvas"]![member] = JsonNode.Parse(value));

    [Theory]
    [InlineData("""{"id":1,"orientation":"9","position":4}""")]
    [InlineData("""{"id":1,"orientation":"Vertical","position":1e999}""")]
    public Task AGuideOutOfRange_IsRefused(string guide) =>
        AssertRefused(m => m["guides"] = new JsonArray(JsonNode.Parse(guide)));

    [Fact]
    public Task TwoLayersWithOneId_AreRefused() =>
        AssertRefused(m => AddNode(m, $$"""{"kind":"fill","id":{{Layer(m)["id"]}},"name":"second"}"""));

    [Theory]
    [InlineData("DropShadow", "sizePx", "1e9")]
    [InlineData("DropShadow", "sizePx", "1e300")]
    [InlineData("DropShadow", "sizePx", "-3")]
    [InlineData("DropShadow", "distancePx", "1001")]
    [InlineData("DropShadow", "angleDeg", "1e999")]
    [InlineData("DropShadow", "opacity", "7")]
    [InlineData("DropShadow", "mode", "99")]
    [InlineData("OuterGlow", "sizePx", "1e9")]
    [InlineData("OuterGlow", "spreadPct", "2")]
    [InlineData("Stroke", "widthPx", "1e9")]
    [InlineData("Stroke", "alignment", "9")]
    public Task AnEffectValueOutOfRange_IsRefused(string kind, string member, string value) =>
        AssertRefused(m =>
        {
            JsonNode effect = Effect(kind);
            effect["parameters"]![member] = JsonNode.Parse(value);
            Layer(m)["effects"] = new JsonArray(effect);
        });

    [Theory]
    [InlineData("DropShadow")]
    [InlineData("OuterGlow")]
    [InlineData("Stroke")]
    public Task AnEffectInRange_Opens(string kind) =>
        OpenChanged(
            m => Layer(m)["effects"] = new JsonArray(Effect(kind)),
            (_, opened) =>
            {
                Assert.Single(opened.Document.CurrentRevision.Root.Children[0].Effects.Effects);
                return Task.CompletedTask;
            }
        );

    private static JsonNode Effect(string kind) =>
        JsonNode.Parse(
            kind switch
            {
                "DropShadow" =>
                    $$$"""{"kind":"DropShadow","parameters":{"color":{{{Color}}},"opacity":0.5,"distancePx":4,"angleDeg":120,"sizePx":1000,"spreadPct":0.1,"mode":"Multiply","enabled":true}}""",
                "OuterGlow" =>
                    $$$"""{"kind":"OuterGlow","parameters":{"color":{{{Color}}},"opacity":0.5,"sizePx":250,"spreadPct":0.1,"mode":"Normal","enabled":true}}""",
                _ =>
                    $$$"""{"kind":"Stroke","parameters":{"paint":{"kind":"solid","color":{{{Color}}}},"widthPx":3,"alignment":"Outside","mode":"Normal","opacity":1,"enabled":true}}""",
            }
        )!;

    [Theory]
    [InlineData("Levels", """{"composite":{"inputBlack":0,"inputWhite":1,"gamma":0,"outputBlack":0,"outputWhite":1}}""")]
    [InlineData("Curves", """{"composite":{}}""")]
    [InlineData("Curves", """{"composite":{"points":[{"x":0,"y":0}]}}""")]
    [InlineData("Exposure", """{"exposure":1e300,"offset":0,"gammaCorrection":1}""")]
    [InlineData("99", "{}")]
    public Task AnAdjustmentOutOfRange_IsRefused(string kind, string parameters) =>
        AssertRefused(m =>
            AddNode(m, $$$"""{"kind":"adjustment","id":77,"adjustmentKind":"{{{kind}}}","parameters":{{{parameters}}}}""")
        );

    [Theory]
    [InlineData(
        "fill",
        """{"fillKind":"gradient","value":{"spec":{"kind":"Linear"},"placement":{"start":{"x":0,"y":0},"end":{"x":1,"y":1}}}}"""
    )]
    [InlineData(
        "shape",
        """{"geometry":{"kind":"ellipse","rect":{"x":0,"y":0,"width":1e999,"height":4}},"transform":[1,0,0,1,0,0]}"""
    )]
    [InlineData(
        "shape",
        """{"geometry":{"kind":"ellipse","rect":{"x":0,"y":0,"width":4,"height":4}},"transform":[1,0,0,1,1e999,0]}"""
    )]
    [InlineData(
        "shape",
        """{"geometry":{"kind":"ellipse","rect":{"x":0,"y":0,"width":4,"height":4}},"transform":[1,0,0,1,0,0],"fill":{"kind":"gradient","spec":{},"placement":{}}}"""
    )]
    public Task ContentWithAMissingListOrAnInfiniteNumber_IsRefused(string kind, string content) =>
        AssertRefused(m => AddNode(m, $$$"""{"kind":"{{{kind}}}","id":77,"content":{{{content}}}}"""));

    // The layers that are saved today carry a dash pattern; one without it is a solid line, and it can be saved again.
    [Fact]
    public Task AStrokeWithoutADashPattern_Opens_AndIsSavedAgain() =>
        OpenChanged(
            m =>
                AddNode(
                    m,
                    $$$"""
                    {"kind":"shape","id":77,"content":{"geometry":{"kind":"ellipse","rect":{"x":1,"y":1,"width":9,"height":9}},
                     "stroke":{"paint":{"kind":"solid","color":{{{Color}}}},"width":2,"alignment":"Center","dashOffset":0},
                     "transform":[1,0,0,1,0,0]}}
                    """
                ),
            async (engine, opened) => await SavedManifest(engine, opened.Document)
        );

    [Theory]
    [InlineData("""{"tone":null}""")]
    [InlineData("""{"whiteBalance":null}""")]
    [InlineData("""{"detail":{"sharpening":null}}""")]
    [InlineData("""{"hsl":{"red":null}}""")]
    public Task ANullDevelopSection_IsAWarning(string parameters) =>
        OpenChanged(
            m =>
                m["develop"] = new JsonObject
                {
                    ["parameters"] = JsonNode.Parse(parameters),
                    ["source"] = new JsonObject { ["kind"] = "embedded", ["embeddedSurfaceId"] = (int)Layer(m)["surfaceId"]! },
                    ["baseLayerId"] = (int)Layer(m)["id"]!,
                    ["schemaVersion"] = 1,
                },
            (_, opened) =>
            {
                Assert.Null(opened.Document.CurrentRevision.Develop);
                Assert.Contains(opened.Warnings, w => w.Message.Contains("unreadable", StringComparison.Ordinal));
                return Task.CompletedTask;
            }
        );

    [Fact]
    public Task UnknownFieldsOfKnownParts_SurviveAnOpenAnEditAndASave() =>
        OpenChanged(
            m =>
            {
                m["futureTop"] = 1;
                m["canvas"]!["futureCanvas"] = 2;
                m["root"]!["futureRoot"] = 3;
                Layer(m)["futureLayer"] = new JsonObject { ["deep"] = 4 };
                m["guides"] = new JsonArray(JsonNode.Parse("""{"id":3,"orientation":"Vertical","position":4,"futureGuide":5}"""));
                AddNode(m, """{"kind":"liveFilter","id":77,"filterKind":"Blur","parameters":{"radius":6}}""");
            },
            async (engine, opened) =>
            {
                uint id = opened.Document.CurrentRevision.Root.Children[0].Id.Value;
                var renamed = await opened.Document.ExecuteAsync(new RenameLayerCommand(new LayerId(id), "new"), null, Ct);
                Assert.True(renamed.Succeeded, renamed.Failure?.Message);

                JsonNode saved = await SavedManifest(engine, opened.Document);

                Assert.Equal(1, (int)saved["futureTop"]!);
                Assert.Equal(2, (int)saved["canvas"]!["futureCanvas"]!);
                Assert.Equal(3, (int)saved["root"]!["futureRoot"]!);
                Assert.Equal("new", (string)Layer(saved)["name"]!);
                Assert.Equal(4, (int)Layer(saved)["futureLayer"]!["deep"]!);
                Assert.Equal(5, (int)saved["guides"]![0]!["futureGuide"]!);
                JsonNode filter = saved["root"]!["children"]![1]!;
                Assert.Equal("Blur", (string)filter["filterKind"]!);
                Assert.Equal(6, (int)filter["parameters"]!["radius"]!);
            }
        );

    private static async Task<JsonNode> SavedManifest(EngineRuntime engine, Document document)
    {
        string path = NewPath();
        try
        {
            await engine.Documents.SaveAsync(document, path, ct: Ct);
            await using var file = File.OpenRead(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            await using var entry = await zip.GetEntry("manifest.json")!.OpenAsync(Ct);
            return JsonNode.Parse(entry)!;
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AGroupsDepth_DoesNotMultiplyTheMemoryOfTheParse()
    {
        long shallow = AllocatedByParse(depth: 1);
        long deep = AllocatedByParse(depth: 25);

        Assert.True(deep < 2 * shallow, $"25 levels took {deep} bytes, one level {shallow}.");
    }

    private static long AllocatedByParse(int depth)
    {
        var json = new StringBuilder();
        json.Append(
            """{"canvas":{"width":8,"height":8,"ppi":72,"colorDepth":"Bpc8","colorType":"Rgb","pixelDepth":"U8","profileRef":"sRGB"},"tileMap":{"entries":[]},"root":"""
        );
        for (int i = 0; i < depth; i++)
            json.Append("""{"kind":"group","children":[""");
        json.Append("""{"kind":"fill","future": """).Append('"').Append('x', 4 << 20).Append("\"}");
        for (int i = 0; i < depth; i++)
            json.Append("]}");
        json.Append('}');
        byte[] utf8 = Encoding.UTF8.GetBytes(json.ToString());

        long before = GC.GetAllocatedBytesForCurrentThread();
        DfpManifest manifest = DfpJson.Read(utf8, DfpJsonContext.Default.DfpManifest);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var group = Assert.IsType<DfpGroupDto>(manifest.Root);
        Assert.Null(group.Unknown);
        return allocated;
    }

    // The discriminator is found wherever it stands, and it is not carried as an unknown field.
    [Fact]
    public void AKindBehindOtherMembers_IsFound()
    {
        const string Json = """{"id":7,"children":[{"kind":"raster","id":8}],"future":{"kind":"text"},"kind":"group"}""";

        var node = JsonSerializer.Deserialize(Json, DfpJsonContext.Default.DfpNodeDto);

        var group = Assert.IsType<DfpGroupDto>(node);
        Assert.IsType<DfpRasterDto>(Assert.Single(group.Children));
        Assert.Equal(["future"], group.Unknown!.Keys);
    }

    // The token is cancelled, so any read of the file ends in an exception.
    [Fact]
    public void ADevelopSourceOverTheRawCap_IsNotRead()
    {
        string path = NewPath();
        try
        {
            using (var file = File.Create(path))
                file.SetLength(FormatCaps.RawFileBytes + 1);

            var state = DfpReader.CheckRawSource(path, new string('0', 64), new CancellationToken(canceled: true));

            Assert.Equal(DfpReader.DevelopSourceState.Changed, state);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
