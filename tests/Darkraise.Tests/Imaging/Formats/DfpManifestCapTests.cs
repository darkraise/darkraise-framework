using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// doc 10's "manifest strings/vectors" cap row, enforced on the .dfp read path.
//
// The caps guard both ends. The reader rejects a hostile file wherever it came from, so those tests put the breach
// into the manifest of a saved file: the writer produces none. The writer refuses a document that breaches a cap, so
// that a save never replaces a good file with one that no longer opens.
[Collection("VerificationHooks")]
public sealed class DfpManifestCapTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<Document> NewDoc(EngineRuntime engine) =>
        await engine.Documents.CreateAsync(new SizeI(16, 16), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static LayerCommon Common(string name) =>
        new(new LayerId(4242), name, true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, null, LayerEffectStack.Empty, 0);

    private static TextStyle Style() => new() { FontFamily = "Segoe UI", SizePt = 12 };

    // Expects a command to refuse `layer`, and a save over a file to name the cap and to leave the file alone when a document
    // has it all the same.
    private static async Task AssertSaveRefused(LayerNode layer)
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            await using var engine = NewEngine();
            var doc = await NewDoc(engine);
            await engine.Documents.SaveAsync(doc, dfp, ct: Ct);
            byte[] before = await File.ReadAllBytesAsync(dfp, Ct);
            var added = await doc.ExecuteAsync(new AddLayerCommand(layer, LayerInsertion.AboveTop), null, Ct);
            Assert.False(added.Succeeded);
            Assert.Contains("cap", added.Failure!.Message, StringComparison.OrdinalIgnoreCase);
            var size = new SizeI(16, 16);
            var other = await engine.Documents.AdoptAsync(
                DocumentRevision.CreateInitial(
                    new RevisionId(0),
                    size,
                    72,
                    ColorDepth.Bpc8,
                    ColorProfileId.SRgb,
                    GroupLayer.NewRoot(size).WithChildren([layer])
                ),
                null
            );

            var ex = await Assert.ThrowsAsync<SaveRefusedException>(async () =>
                await engine.Documents.SaveAsync(other, dfp, ct: Ct)
            );

            Assert.Contains("cap", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(before, await File.ReadAllBytesAsync(dfp, Ct));
        }
        finally
        {
            File.Delete(dfp);
        }
    }

    [Fact]
    public Task AnOverlongLayerName_IsRejectedOnReopen() =>
        AssertInjectedNodeRejected(
            new JsonObject
            {
                ["kind"] = "fill",
                ["id"] = 4242,
                ["name"] = new string('n', FormatCaps.LayerNameChars + 1),
            }
        );

    [Fact]
    public Task TooManyGradientStops_AreRejectedOnReopen()
    {
        var stops = new JsonArray();
        for (int i = 0; i <= FormatCaps.GradientStops; i++)
            stops.Add(new JsonObject { ["position"] = 0, ["color"] = new JsonObject() });
        return AssertInjectedNodeRejected(
            new JsonObject
            {
                ["kind"] = "fill",
                ["id"] = 4242,
                ["content"] = new JsonObject
                {
                    ["fillKind"] = "gradient",
                    ["value"] = new JsonObject
                    {
                        ["spec"] = new JsonObject { ["stops"] = stops, ["kind"] = "Linear" },
                        ["placement"] = new JsonObject { ["start"] = new JsonObject(), ["end"] = new JsonObject() },
                    },
                },
            }
        );
    }

    [Fact]
    public async Task TooManyAlphaChannels_AreRejectedOnReopen()
    {
        var channels = new JsonArray();
        for (int i = 0; i <= FormatCaps.AlphaChannels; i++)
            channels.Add(
                new JsonObject
                {
                    ["id"] = i,
                    ["name"] = "",
                    ["surfaceId"] = 100 + i,
                }
            );
        await AssertMutatedRejected(m => m["alphaChannels"] = channels);
    }

    [Fact]
    public Task AnOverlongLayerName_RefusesTheSave() =>
        AssertSaveRefused(
            new FillLayer(Common(new string('n', FormatCaps.LayerNameChars + 1)), new FillContent.SolidFill(default))
        );

    [Fact]
    public Task TooManyGradientStops_RefuseTheSave()
    {
        var stops = ImmutableArray.CreateBuilder<GradientStop>();
        for (int i = 0; i <= FormatCaps.GradientStops; i++)
            stops.Add(new GradientStop(i / (float)FormatCaps.GradientStops, default));
        return AssertSaveRefused(
            new FillLayer(
                Common("gradient"),
                new FillContent.GradientFill(
                    new Darkraise.Imaging.Documents.FillGradientSpec(stops.ToImmutable(), GradientKind.Linear),
                    FillGradientPlacement.Default
                )
            )
        );
    }

    // The two text cases inject rather than build-and-save: saving a real TextLayer goes through font
    // shaping, which rejects these payloads before the file is ever written. Injection is what a hostile
    // file actually looks like anyway — the reader is the thing under test.
    private static JsonObject TextNode(JsonNode content) =>
        new()
        {
            ["kind"] = "text",
            ["id"] = 4242,
            ["name"] = "text",
            ["blendMode"] = "Normal",
            ["content"] = content,
        };

    [Fact]
    public Task TooManyStyleRuns_AreRejectedOnReopen()
    {
        var runs = new JsonArray();
        for (int i = 0; i <= FormatCaps.StyleRuns; i++)
            runs.Add(
                new JsonObject
                {
                    ["startUtf16"] = 0,
                    ["lengthUtf16"] = 1,
                    ["overrides"] = new JsonObject(),
                }
            );
        return AssertInjectedNodeRejected(
            TextNode(
                new JsonObject
                {
                    ["kind"] = "Point",
                    ["text"] = "hello",
                    ["style"] = new JsonObject { ["fontFamily"] = "Segoe UI", ["sizePt"] = 12 },
                    ["runs"] = runs,
                }
            )
        );
    }

    // The byte cap is checked before the payload is deserialized, so this one needs no valid text content —
    // which is the point: an oversized blob is rejected without ever being parsed.
    [Fact]
    public Task AnOversizedTextContent_IsRejectedOnReopen() =>
        AssertInjectedNodeRejected(
            TextNode(new JsonObject { ["padding"] = new string('x', (int)FormatCaps.TextContentBytes + 1) })
        );

    private static Task AssertInjectedNodeRejected(JsonObject node) =>
        AssertMutatedRejected(m => m["root"]!["children"]!.AsArray().Add(node));

    private static async Task AssertMutatedRejected(Action<JsonNode> mutate)
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var engine = NewEngine())
            {
                var doc = await NewDoc(engine);
                await engine.Documents.SaveAsync(doc, dfp, ct: Ct);
            }
            MutateManifest(dfp, mutate);

            await using var reopened = NewEngine();
            var ex = await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await reopened.Documents.OpenAsync(dfp, ct: Ct)
            );
            Assert.Contains("cap", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(dfp);
        }
    }

    // No writer emits an oversized opaque parameter payload, so this one is injected. The sidecar carries
    // such a blob across every edit and re-emits it on save, which is why it is capped at all.
    [Fact]
    public async Task AnOversizedAdjustmentPayload_IsRejectedOnReopen()
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var engine = NewEngine())
            {
                var doc = await NewDoc(engine);
                var added = await doc.ExecuteAsync(
                    new AddLayerCommand(
                        new AdjustmentLayer(
                            Common("invert"),
                            Darkraise.Imaging.Adjustments.AdjustmentKind.Invert,
                            new Darkraise.Imaging.Adjustments.InvertParameters()
                        ),
                        LayerInsertion.AboveTop
                    ),
                    null,
                    Ct
                );
                Assert.True(added.Succeeded, added.Failure?.Message);
                await engine.Documents.SaveAsync(doc, dfp, ct: Ct);
            }

            InflateAdjustmentParameters(dfp);

            await using var reopened = NewEngine();
            var ex = await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await reopened.Documents.OpenAsync(dfp, ct: Ct)
            );
            Assert.Contains("cap", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(dfp);
        }
    }

    private static void InflateAdjustmentParameters(string dfp) =>
        MutateManifest(
            dfp,
            manifest =>
            {
                var adjustment = Assert.Single(
                    manifest["root"]!["children"]!.AsArray(),
                    n => (string?)n!["kind"] == "adjustment"
                )!;
                adjustment["parameters"] = new JsonObject
                {
                    ["padding"] = new string('p', (int)FormatCaps.UnknownParamBytes + 1),
                };
            }
        );

    internal static void MutateManifest(string dfp, Action<JsonNode> mutate, Func<string, string>? rewrite = null)
    {
        using var zip = ZipFile.Open(dfp, ZipArchiveMode.Update);
        var entry = zip.GetEntry("manifest.json")!;
        JsonNode manifest;
        using (var read = entry.Open())
            manifest = JsonNode.Parse(read)!;

        mutate(manifest);

        entry.Delete();
        using var write = zip.CreateEntry("manifest.json").Open();
        string json = manifest.ToJsonString();
        write.Write(Encoding.UTF8.GetBytes(rewrite?.Invoke(json) ?? json));
    }
}
