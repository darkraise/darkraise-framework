using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Vector;
using Xunit;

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
    public void TopmostAt_And_GetContentBounds_AcceptABackend()
    {
        var bounds = typeof(Darkraise.Imaging.Transforms.TransformGeometry).GetMethod("GetContentBounds")!;
        Assert.Contains(bounds.GetParameters(), p => p.ParameterType == typeof(ITextBackend));
        var hit = typeof(Darkraise.Imaging.Transforms.LayerHitTest).GetMethod("TopmostAt")!;
        Assert.Contains(hit.GetParameters(), p => p.ParameterType == typeof(ITextBackend));
    }

    [Fact]
    public async Task Document_Composite_UsesTheRuntimesBackend()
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
