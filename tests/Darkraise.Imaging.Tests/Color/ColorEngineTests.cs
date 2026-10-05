using Darkraise.Imaging;
using Darkraise.Imaging.Documents; // ColorProfileId / EngineOptions live in the engine
using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ColorEngineTests
{
    [Fact]
    public void BuiltInProfiles_HaveCanonicalIds()
    {
        Assert.Equal(ColorProfileId.SRgb, ColorProfile.SRgb.Id);
        Assert.Equal("Adobe RGB (1998) compatible", ColorProfile.AdobeRgbCompatible.Id.Name);
        Assert.Equal("Display P3", ColorProfile.DisplayP3.Id.Name);
    }

    [Fact]
    public async Task GetTransform_SameProfile_IsIdentity()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var t = engine.Color.GetTransform(
            new ColorTransformKey(
                ColorProfileId.SRgb,
                ColorProfileId.SRgb,
                PixelLayout.Bgra8Straight
            )
        );
        Assert.True(t.IsIdentity);
    }

    [Fact]
    public async Task SRgbToAdobe_IsNonIdentity_MapsWhiteToWhite_AlphaUntouched()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var t = engine.Color.GetTransform(
            new ColorTransformKey(
                ColorProfile.SRgb.Id,
                ColorProfile.AdobeRgbCompatible.Id,
                PixelLayout.Bgra8Straight
            )
        );
        Assert.False(t.IsIdentity);
        var src = new byte[] { 255, 255, 255, 200 }; // opaque-ish white (BGRA)
        var dst = new byte[4];
        t.Transform(src, dst, 1);
        Assert.InRange(dst[0], 252, 255); // shared D65 white point => white stays white
        Assert.InRange(dst[1], 252, 255);
        Assert.InRange(dst[2], 252, 255);
        Assert.Equal(200, dst[3]); // alpha passed through
    }
}
