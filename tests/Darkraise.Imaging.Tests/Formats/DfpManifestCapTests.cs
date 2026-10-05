using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// doc 10's "manifest strings/vectors" cap row, enforced on the .dfp read path.
//
// These build a document that BREACHES a cap, save it, and reopen it. That works because the caps guard the
// reader, not the writer — which is the contract: a hostile file is rejected when read, wherever it came
// from. It also keeps the tests free of manifest surgery, so the bytes travel the real writer→reader path
// instead of a hand-edited approximation. The one exception is the unknown-parameter payload, which no
// writer will produce oversized, so that case does edit the manifest.
[Collection("VerificationHooks")]
public sealed class DfpManifestCapTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<Document> NewDoc(EngineRuntime engine) =>
        await engine.Documents.CreateAsync(
            new SizeI(16, 16),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static LayerCommon Common(string name) =>
        new(
            new LayerId(4242),
            name,
            true,
            1f,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            null,
            LayerEffectStack.Empty,
            0
        );

    private static TextStyle Style() => new() { FontFamily = "Segoe UI", SizePt = 12 };

    // Saves `layer` into a fresh document, then reopens the file and expects the named cap to reject it.
    private static async Task AssertReopenRejects(LayerNode layer)
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var engine = NewEngine())
            {
                var doc = await NewDoc(engine);
                var added = await doc.ExecuteAsync(
                    new AddLayerCommand(layer, LayerInsertion.AboveTop),
                    null,
                    Ct
                );
                Assert.True(added.Succeeded, added.Failure?.Message);
                await engine.Documents.SaveAsync(doc, dfp, ct: Ct);
            }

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

    [Fact]
    public Task AnOverlongLayerName_IsRejectedOnReopen() =>
        AssertReopenRejects(
            new FillLayer(
                Common(new string('n', FormatCaps.LayerNameChars + 1)),
                new FillContent.SolidFill(default)
            )
        );

    [Fact]
    public Task TooManyGradientStops_AreRejectedOnReopen()
    {
        var stops = ImmutableArray.CreateBuilder<GradientStop>();
        for (int i = 0; i <= FormatCaps.GradientStops; i++)
            stops.Add(new GradientStop(i / (float)FormatCaps.GradientStops, default));
        return AssertReopenRejects(
            new FillLayer(
                Common("gradient"),
                new FillContent.GradientFill(
                    new Darkraise.Imaging.Documents.GradientSpec(
                        stops.ToImmutable(),
                        GradientKind.Linear
                    ),
                    GradientPlacement.Default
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
                    ["overrides"] = null,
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
            TextNode(
                new JsonObject
                {
                    ["padding"] = new string('x', (int)FormatCaps.TextContentBytes + 1),
                }
            )
        );

    private static async Task AssertInjectedNodeRejected(JsonObject node)
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var engine = NewEngine())
            {
                var doc = await NewDoc(engine);
                await engine.Documents.SaveAsync(doc, dfp, ct: Ct);
            }
            MutateManifest(dfp, m => m["root"]!["children"]!.AsArray().Add(node));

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
        string dfp = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.dfp");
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

    private static void MutateManifest(string dfp, Action<JsonNode> mutate)
    {
        using var zip = ZipFile.Open(dfp, ZipArchiveMode.Update);
        var entry = zip.GetEntry("manifest.json")!;
        JsonNode manifest;
        using (var read = entry.Open())
            manifest = JsonNode.Parse(read)!;

        mutate(manifest);

        entry.Delete();
        using var write = zip.CreateEntry("manifest.json").Open();
        write.Write(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
    }
}
