using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class LevelPixelsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void TheSourcePyramid_IsALevelSource()
    {
        using var h = DevelopTestHarness.WithCheckerSource(300, 200, 0x40, 0xC0);
        using var pyramid = h.CreateSourcePyramid();
        var source = Assert.IsAssignableFrom<IDevelopLevelSource>(pyramid);
        Assert.Equal(new SizeI(300, 200), source.Size);
        Assert.Equal(TileFormat.Bgra8, source.Format);
    }

    [Fact]
    public void Reads_ClampToTheLastWholePixel()
    {
        using var h = DevelopTestHarness.WithCheckerSource(301, 3, 0x40, 0xC0);
        using var pyramid = h.CreateSourcePyramid();
        using var pixels = new LevelPixels(pyramid, 1, Ct);

        Assert.Equal(150, pixels.WholeWidth);
        Assert.Equal(151, pixels.CeilWidth);
        Assert.Equal(1, pixels.WholeHeight);
        Assert.Equal(2, pixels.CeilHeight);
        Assert.True(pixels.ClampedPixel(500, -4).SequenceEqual(pixels.Pixel(149, 0)));
    }

    [Fact]
    public void ReadFront_IsFrontOfEachClampedPixel_AcrossTiles()
    {
        using var h = DevelopTestHarness.WithCheckerSource(300, 300, 0x40, 0xC0);
        using var pyramid = h.CreateSourcePyramid();
        var plan = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 0.5 },
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );
        var pool = new PlanePool();
        using var r = pool.Rent(6, 4);
        using var g = pool.Rent(6, 4);
        using var b = pool.Rent(6, 4);
        using var pixels = new LevelPixels(pyramid, 0, Ct);

        pixels.ReadFront(plan, 253, -1, r, g, b);

        for (int j = 0; j < 4; j++)
        for (int i = 0; i < 6; i++)
        {
            LevelPixels.Unpack(
                pixels.ClampedPixel(253 + i, -1 + j),
                false,
                out float er,
                out float eg,
                out float eb
            );
            plan.Front(ref er, ref eg, ref eb);
            int k = j * 6 + i;
            Assert.Equal(er, r.Data[k]);
            Assert.Equal(eg, g.Data[k]);
            Assert.Equal(eb, b.Data[k]);
        }
    }

    [Fact]
    public void Unpack_ReadsSixteenBitPixelsAsTheRowLoopDoes()
    {
        byte[] pixel = [0xFF, 0xFF, 0x00, 0x80, 0x00, 0x00, 0xFF, 0xFF];
        LevelPixels.Unpack(pixel, true, out float r, out float g, out float b);
        Assert.Equal(1f, b);
        Assert.Equal(0x8000 / 65535f, g);
        Assert.Equal(0f, r);
    }
}
