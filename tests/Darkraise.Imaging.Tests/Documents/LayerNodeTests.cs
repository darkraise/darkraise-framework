using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using TextContent = Darkraise.Imaging.Text.TextContent;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class LayerNodeTests
{
    private static RasterLayer Raster(uint id) =>
        new(
            new LayerCommon(
                new LayerId(id),
                $"Layer {id}",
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
            TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, 0ul),
            new PointI(0, 0)
        );

    [Fact]
    public void BlendMode_EnumIsStable_PassThroughIsZero()
    {
        Assert.Equal(0, (byte)BlendMode.PassThrough);
        Assert.Equal(28, System.Enum.GetValues<BlendMode>().Length); // PassThrough + 27 modes
    }

    [Fact]
    public void WithChildren_ProducesNewImmutableGroup_OriginalUnchanged()
    {
        var g0 = GroupLayer.NewRoot(new SizeI(512, 512));
        var g1 = g0.WithChildren(ImmutableArray.Create<LayerNode>(Raster(1)));
        Assert.Empty(g0.Children);
        Assert.Single(g1.Children);
        Assert.Equal(new LayerId(0), g1.Id); // root id preserved
    }

    [Fact]
    public void WithCommon_ChangesOpacity_KeepsSurface()
    {
        var r = Raster(5);
        var r2 = (RasterLayer)r.WithCommon(r.Common with { Opacity = 0.5f, ContentVersion = 9 });
        Assert.Equal(0.5f, r2.Opacity);
        Assert.Same(r.Surface, r2.Surface);
        Assert.Equal(9ul, r2.ContentVersion);
    }

    [Fact]
    public void Subtypes_WithCommon_PreserveConcreteTypeAndContent()
    {
        var common = new LayerCommon(
            new LayerId(7),
            "T",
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

        var text = new TextLayer(common, TextContent.Empty);
        var text2 = (TextLayer)text.WithCommon(text.Common with { Name = "renamed" });
        Assert.Equal("renamed", text2.Name);
        Assert.Same(text.Content, text2.Content);

        var linked = new LinkedLayer(common, PlacedContent.Empty, @"C:\art\logo.psd");
        var linked2 = linked.WithCommon(common with { Opacity = 0.5f });
        Assert.IsType<LinkedLayer>(linked2); // WithCommon rebuilds the concrete subtype
        Assert.IsAssignableFrom<PlacedLayer>(linked2);
        Assert.Equal(@"C:\art\logo.psd", ((LinkedLayer)linked2).LinkPath);
    }

    [Fact]
    public void FillContent_SolidAndGradient_AreConstructible()
    {
        var solid = new FillContent.SolidFill(new ColorRgba(255, 0, 0, 255));
        Assert.Equal(255, solid.Color.R);
        FillContent grad = new FillContent.GradientFill(
            GradientSpec.Empty,
            GradientPlacement.Default
        );
        var fill = new FillLayer(
            new LayerCommon(
                new LayerId(8),
                "F",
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
            grad
        );
        Assert.IsType<FillContent.GradientFill>(fill.Fill);
    }
}
