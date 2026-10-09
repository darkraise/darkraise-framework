using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class DocumentTransformPortTests
{
    private static async Task<(EngineRuntime Engine, Document Doc, LayerId Layer)> OneRasterLayer()
    {
        var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        return (engine, doc, doc.CurrentRevision.Root.Children[0].Id);
    }

    [Fact]
    public async Task AStartedTransformSaysWhetherItCanTakePerspective()
    {
        var (engine, doc, layer) = await OneRasterLayer();
        await using var _ = engine;
        var port = new DocumentTransformPort(doc, global::Darkraise.Imaging.Testing.TestEngines.Text);

        var start = port.BeginTransform(new TransformSpec { Target = layer });

        Assert.NotNull(start.Handle);
        Assert.True(start.SupportsPerspective);
        start.Handle!.Dispose();
    }

    [Fact]
    public async Task ASelectionTransformCannotTakePerspective()
    {
        var (engine, doc, layer) = await OneRasterLayer();
        await using var _ = engine;
        var port = new DocumentTransformPort(doc, global::Darkraise.Imaging.Testing.TestEngines.Text);

        Assert.False(port.SupportsPerspective(new TransformSpec { Target = layer, SelectionPixels = true }));
        Assert.True(port.SupportsPerspective(new TransformSpec { Target = layer }));
    }

    [Fact]
    public async Task CornersReachTheEngineSession()
    {
        var (engine, doc, layer) = await OneRasterLayer();
        await using var _ = engine;
        var port = new DocumentTransformPort(doc, global::Darkraise.Imaging.Testing.TestEngines.Text);
        var start = port.BeginTransform(new TransformSpec { Target = layer, StartAsPerspective = true });

        int before = doc.History.Snapshot.Entries.Length;

        start.Handle!.UpdateCorners(
            new QuadD(new PointD(10, 10), new PointD(240, 30), new PointD(230, 220), new PointD(20, 250))
        );
        var result = await start.Handle.CommitAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(before + 1, doc.History.Snapshot.Entries.Length);
        start.Handle.Dispose();
    }

    [Fact]
    public async Task ARefusedCommitComesBackWithTheEnginesReason()
    {
        var (engine, doc, layer) = await OneRasterLayer();
        await using var _ = engine;
        var port = new DocumentTransformPort(doc, global::Darkraise.Imaging.Testing.TestEngines.Text);
        var start = port.BeginTransform(new TransformSpec { Target = layer, StartAsPerspective = true });
        int before = doc.History.Snapshot.Entries.Length;

        // A perspective gesture that was never given a quad has nothing the engine can commit.
        var result = await start.Handle!.CommitAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Failure?.Message));
        Assert.Equal(before, doc.History.Snapshot.Entries.Length);
        start.Handle.Dispose();
    }

    [Fact]
    public async Task APerspectiveBeginOnATextLayerIsRefusedButAScaleIsNot()
    {
        var (engine, doc, _) = await OneRasterLayer();
        await using var _e = engine;
        LayerId text;
        using (
            var edit = doc.BeginTextEdit(
                TextEditDescriptor.NewPointText(
                    new PointD(20, 40),
                    new TextStyle
                    {
                        FontFamily = "Segoe UI",
                        Weight = new FontWeight(400),
                        Style = Darkraise.Imaging.Text.FontStyle.Normal,
                        SizePt = 40,
                        Color = new ColorRgba(0, 0, 0, 255),
                        Alignment = TextAlignment.Left,
                    }
                )
            )
        )
        {
            edit.InsertText("Hg");
            Assert.True((await edit.CommitAsync(TestContext.Current.CancellationToken)).Succeeded);
            text = doc.CurrentRevision.Root.Children[^1].Id;
        }
        var port = new DocumentTransformPort(doc, global::Darkraise.Imaging.Testing.TestEngines.Text);

        var refused = port.BeginTransform(new TransformSpec { Target = text, StartAsPerspective = true });
        Assert.Null(refused.Handle);
        Assert.False(string.IsNullOrWhiteSpace(refused.RefusalReason));
        Assert.False(port.SupportsPerspective(new TransformSpec { Target = text }));

        var scale = port.BeginTransform(new TransformSpec { Target = text });
        Assert.NotNull(scale.Handle);
        Assert.False(scale.SupportsPerspective);
        scale.Handle!.Dispose();
    }
}
