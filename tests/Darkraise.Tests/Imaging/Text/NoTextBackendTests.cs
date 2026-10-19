using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;
using TextContent = Darkraise.Imaging.Text.TextContent;

namespace Darkraise.Imaging.Tests.Text;

public sealed class NoTextBackendTests
{
    private const uint OpaqueRedBgra = 0xFFFF0000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TextContent Ink() =>
        new()
        {
            Kind = TextKind.Point,
            Text = "Hello",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                SizePt = 24,
                Color = new ColorRgba(255, 255, 255, 255),
            },
            Anchor = new PointD(4, 4),
        };

    [Fact]
    public void Content_WithoutABackend_HasNoBounds_AndDrawsNothing()
    {
        using var content = new TextParametricContent(Ink(), TextParametricContent.DefaultPpi, null);
        Assert.Equal(0, content.ContentBoundsDoc.Width);
        var buffer = new byte[64 * 32 * 4];
        Array.Fill(buffer, (byte)7);
        ((Darkraise.Imaging.Rendering.IBufferParametricContent)content).RasterizeToBuffer(
            new RectI(0, 0, 64, 32),
            1.0,
            buffer,
            TileFormat.Bgra8,
            Ct
        );
        Assert.All(buffer, b => Assert.Equal(0, b)); // the whole region is outside coverage, so transparent
    }

    [Fact]
    public async Task TextLayer_WithoutABackend_RendersTransparent_AndSurvivesSaveAndReopen()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var windows = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }))
            {
                var doc = await windows.Documents.CreateAsync(
                    new SizeI(64, 32),
                    72,
                    ColorDepth.Bpc8,
                    ColorProfileId.SRgb,
                    BackgroundFill.Color(OpaqueRedBgra),
                    Ct
                );
                await doc.ExecuteAsync(new AddLayerCommand(new TextLayer(Common(), Ink()), LayerInsertion.AboveTop), null, Ct);
                var inked = windows.Export.FlattenToRgba8(doc.CurrentRevision, Ct);
                Assert.Contains(Enumerable.Range(0, inked.Rgba.Length / 4), i => inked.Rgba[i * 4 + 1] != 0);
                await windows.Documents.SaveAsync(doc, path, ct: Ct);
            }

            string resaved = Path.ChangeExtension(path, ".again.dfp");
            await using (var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }))
            {
                var opened = await bare.Documents.OpenAsync(path, ct: Ct);
                var flat = bare.Export.FlattenToRgba8(opened.Document.CurrentRevision, Ct);
                for (int i = 0; i < flat.Rgba.Length; i += 4)
                    Assert.Equal(new byte[] { 255, 0, 0, 255 }, flat.Rgba[i..(i + 4)]); // only the red background
                await bare.Documents.SaveAsync(opened.Document, resaved, ct: Ct);
            }

            await using var check = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
            var reopened = await check.Documents.OpenAsync(resaved, ct: Ct);
            var layer = Assert.IsType<TextLayer>(reopened.Document.CurrentRevision.Root.Children[^1]);
            Assert.Equal(Ink(), layer.Content);
            File.Delete(resaved);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task BeginTextEdit_WithoutABackend_IsRefused()
    {
        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await bare.Documents.CreateAsync(
            new SizeI(64, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Color(OpaqueRedBgra),
            Ct
        );
        var ex = Assert.Throws<TextBackendUnavailableException>(() =>
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(4, 20), Ink().Style))
        );
        Assert.Equal("Text editing needs a text backend; set EngineOptions.Text.", ex.Message);
    }

    [Fact]
    public void TheRefusal_IsANotSupportedException_SoAHostCatchingThatStillCatchesIt() =>
        Assert.True(typeof(NotSupportedException).IsAssignableFrom(typeof(TextBackendUnavailableException)));

    private static LayerCommon Common() =>
        new(new LayerId(99), "t", true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, null, LayerEffectStack.Empty, 0);
}
