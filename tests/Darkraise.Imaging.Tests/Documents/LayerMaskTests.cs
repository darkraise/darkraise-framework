using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class LayerMaskTests
{
    [Fact]
    public void With_TogglesEnabled_KeepsOtherFields()
    {
        var m = new LayerMask(
            MaskSurface.CreateUniform(new SizeI(64, 64), 255),
            255,
            new PointI(0, 0),
            enabled: true,
            linkedToLayer: true
        );
        var m2 = m.With(enabled: false);
        Assert.False(m2.Enabled);
        Assert.True(m2.LinkedToLayer);
        Assert.Equal(255, m2.DefaultValue);
    }

    [Fact]
    public void MaskInitialContent_FromSurface_CarriesSurface()
    {
        var s = MaskSurface.CreateUniform(new SizeI(32, 32), 0);
        var c = new MaskInitialContent.FromSurface(s);
        Assert.Same(s, c.Surface);
    }
}
