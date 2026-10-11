using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class EngineFixtureTests : IClassFixture<EngineFixture>
{
    private readonly EngineFixture _fx;

    public EngineFixtureTests(EngineFixture fx) => _fx = fx;

    [Fact]
    public void Fixture_ExposesALiveRuntime()
    {
        Assert.NotNull(_fx.Runtime);
        Assert.False(string.IsNullOrEmpty(_fx.Runtime.SessionId));
    }

    [Fact]
    public void Gradient_VariesAcrossBothAxes_AndIsOpaque()
    {
        byte[] bgra = SyntheticImage.Gradient(8, 4);

        Assert.Equal(8 * 4 * 4, bgra.Length);
        // Opaque alpha everywhere: a gradient that forgot alpha reads as fully transparent and would
        // make every downstream pixel-exactness test vacuous.
        for (int i = 3; i < bgra.Length; i += 4)
        {
            Assert.Equal(255, bgra[i]);
        }
        // Blue is the axis that varies along x, so step one pixel right and compare blue.
        Assert.NotEqual(bgra[0], bgra[4]);
        // Green is the axis that varies along y, so step one row down and compare green. Comparing
        // blue here would pass vacuously: both samples sit at x=0, where blue is 0 by construction.
        Assert.NotEqual(bgra[1], bgra[(8 * 4) + 1]);
    }

    [Fact]
    public void PixelExact_FailsOnASingleAlteredByte()
    {
        byte[] a = SyntheticImage.Gradient(4, 4);
        byte[] b = SyntheticImage.Gradient(4, 4);
        b[17] ^= 0xFF;

        Assert.Throws<PixelMismatchException>(() => ImageAssert.PixelExact(a, b, new SizeI(4, 4)));
    }

    [Fact]
    public void PixelExact_AcceptsAnIdenticalPair()
    {
        byte[] a = SyntheticImage.Gradient(4, 4);
        byte[] b = SyntheticImage.Gradient(4, 4);

        ImageAssert.PixelExact(a, b, new SizeI(4, 4));
    }
}
