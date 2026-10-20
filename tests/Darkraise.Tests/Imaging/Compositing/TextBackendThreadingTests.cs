using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Vector;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class TextBackendThreadingTests
{
    [Fact]
    public void LayerCompositor_LaysTextOutWithItsBackend()
    {
        var recording = new RecordingText(TestEngines.Text);
        var size = new SizeI(64, 32);
        var layer = new TextLayer(
            new LayerCommon(
                new LayerId(2),
                "t",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            new TextContent
            {
                Kind = TextKind.Point,
                Text = "A",
                Style = new TextStyle
                {
                    FontFamily = "Segoe UI",
                    Weight = new FontWeight(400),
                    SizePt = 12,
                    Color = new ColorRgba(0, 0, 0, 255),
                },
                Anchor = new PointD(4, 20),
            }
        );
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(-1),
            size,
            72,
            DepthMath.FromTileFormat(TileFormat.Bgra8),
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size).WithChildren([layer])
        );

        new LayerCompositor(TileFormat.Bgra8, recording).CompositeRootTile(
            revision,
            new TileIndex(0, 0),
            new byte[TileFormat.TileSize * TileFormat.TileSize * 4]
        );

        Assert.True(recording.Layouts > 0);
    }

    [Fact]
    public async Task Export_FlattenToRgba8_UsesTheRuntimesBackend()
    {
        var recording = new RecordingText(TestEngines.Text);
        await using var engine = TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Text = recording,
            }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Color(0xFFFFFFFF),
            TestContext.Current.CancellationToken
        );
        var text = new TextContent
        {
            Kind = TextKind.Point,
            Text = "A",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                SizePt = 12,
                Color = new ColorRgba(0, 0, 0, 255),
            },
            Anchor = new PointD(4, 20),
        };
        await doc.ExecuteAsync(
            new AddLayerCommand(
                new TextLayer(
                    new LayerCommon(
                        new LayerId(99),
                        "t",
                        true,
                        1f,
                        1f,
                        BlendMode.Normal,
                        LayerLocks.None,
                        false,
                        null,
                        LayerEffectStack.Empty,
                        0
                    ),
                    text
                ),
                LayerInsertion.AboveTop
            ),
            null,
            TestContext.Current.CancellationToken
        );
        int before = recording.Layouts;

        _ = engine.Export.FlattenToRgba8(doc.CurrentRevision, TestContext.Current.CancellationToken);

        Assert.True(recording.Layouts > before);
    }

    public enum CompositingPath
    {
        DocumentComposite,
        Clipboard,
        DfpSave,
        RecoverySnapshot,
        CloneStroke,
        WandSelect,
    }

    [Theory]
    [InlineData(CompositingPath.DocumentComposite)]
    [InlineData(CompositingPath.Clipboard)]
    [InlineData(CompositingPath.DfpSave)]
    [InlineData(CompositingPath.RecoverySnapshot)]
    [InlineData(CompositingPath.CloneStroke)]
    [InlineData(CompositingPath.WandSelect)]
    public async Task EveryCompositingPath_UsesTheRuntimesBackend(CompositingPath path)
    {
        var ct = TestContext.Current.CancellationToken;
        var recording = new RecordingText(TestEngines.Text);
        string scratch = Directory.CreateTempSubdirectory($"darkraise-imaging-reach-{Guid.NewGuid():N}-").FullName;
        try
        {
            await using (
                var engine = TestEngines.Create(
                    new EngineOptions
                    {
                        WorkerThreads = 2,
                        Gpu = GpuMode.Off,
                        Text = recording,
                        Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(scratch, "recovery") },
                    }
                )
            )
            {
                var doc = await DocumentWithTextAsync(engine, ct);
                int before = recording.Layouts;

                switch (path)
                {
                    case CompositingPath.DocumentComposite:
                        _ = RenderProbe.RenderRegion(doc, new RectI(0, 0, 64, 32), ct: ct);
                        break;
                    case CompositingPath.Clipboard:
                        _ = await engine.Clipboard.EncodeAsync(doc.CurrentRevision, ClipboardScope.MergedInSelection, null, ct);
                        break;
                    case CompositingPath.DfpSave:
                        _ = await engine.Documents.SaveAsync(doc, Path.Combine(scratch, "reach.dfp"), ct: ct);
                        break;
                    case CompositingPath.RecoverySnapshot:
                        await engine.Recovery.SnapshotNowAsync(doc.Id, ct);
                        break;
                    case CompositingPath.CloneStroke:
                        using (
                            var stroke = doc.BeginBrushStroke(
                                new BrushStrokeDescriptor
                                {
                                    Tool = BrushToolKind.CloneStamp,
                                    Target = new PaintTarget(new LayerId(1), PaintTargetKind.LayerPixels),
                                    CloneOptions = new CloneOptions(
                                        new PointD(8, 20),
                                        SourceLayer: null,
                                        Aligned: true,
                                        SampleAllLayers: true
                                    ),
                                    Brush = new BrushParameters
                                    {
                                        DiameterPx = 8,
                                        Hardness = 1,
                                        Opacity = 1,
                                        Flow = 1,
                                        SpacingFraction = 0.25f,
                                    },
                                }
                            )
                        )
                        {
                            stroke.Update(InteractiveInput.Stroke(new StrokePoint(new PointD(40, 16), 1f, PointerKind.Mouse, 0)));
                            await stroke.CommitAsync(ct);
                        }
                        break;
                    case CompositingPath.WandSelect:
                        await doc.ExecuteAsync(
                            new WandSelectCommand(
                                new PointI(2, 2),
                                10,
                                contiguous: true,
                                sampleAllLayers: true,
                                antiAlias: false,
                                SelectionCombineMode.Replace
                            ),
                            null,
                            ct
                        );
                        break;
                }

                Assert.True(recording.Layouts > before, $"{path} composited the text layer without the runtime's backend");
            }
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    // A white 64x32 document (background layer id 1) with a text layer above it.
    private static async Task<Document> DocumentWithTextAsync(EngineRuntime engine, CancellationToken ct)
    {
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Color(0xFFFFFFFF),
            ct
        );
        var text = new TextContent
        {
            Kind = TextKind.Point,
            Text = "A",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                SizePt = 12,
                Color = new ColorRgba(0, 0, 0, 255),
            },
            Anchor = new PointD(4, 20),
        };
        await doc.ExecuteAsync(
            new AddLayerCommand(
                new TextLayer(
                    new LayerCommon(
                        new LayerId(99),
                        "t",
                        true,
                        1f,
                        1f,
                        BlendMode.Normal,
                        LayerLocks.None,
                        false,
                        null,
                        LayerEffectStack.Empty,
                        0
                    ),
                    text
                ),
                LayerInsertion.AboveTop
            ),
            null,
            ct
        );
        return doc;
    }

    internal sealed class RecordingText(ITextBackend inner) : ITextBackend
    {
        public int Layouts;

        public ITextLayout CreateLayout(TextContent content, double ppi)
        {
            Interlocked.Increment(ref Layouts);
            return inner.CreateLayout(content, ppi);
        }
    }
}
