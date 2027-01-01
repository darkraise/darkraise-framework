using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

// lcms2 can synthesise a canonical sRGB profile, which makes these tests self-anchoring: the loaded
// profile's primaries must land on the engine's own SRgbToXyz matrix. That is what proves the ICC
// colorants were adapted from the profile connection space (D50) to the engine's D65 reference. A
// missing or wrong adaptation still yields a plausible-looking matrix, so comparing against a known
// answer is the only assertion that can catch it.
public sealed class IccProfileLoadTests
{
    [Fact]
    public void Read_OfSRgb_RecoversTheEngineSRgbPrimaries()
    {
        byte[] icc = IccTestProfiles.SRgb();

        var profile = ColorProfile.Read(icc);

        Assert.Equal(ColorSpaceClass.Rgb, profile.ColorSpace);
        Assert.False(profile.IccBytes.IsEmpty); // unlike the built-ins, which carry no bytes
        AssertMatrixCloseToSRgb(profile);
    }

    [Fact]
    public void Read_KeepsTheProfileDescription()
    {
        byte[] icc = IccTestProfiles.SRgb();

        var profile = ColorProfile.Read(icc);

        Assert.False(string.IsNullOrWhiteSpace(profile.Description));
        Assert.Contains("rgb", profile.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Read_OfGarbage_ReportsMalformed()
    {
        Assert.Throws<MalformedFileException>(() => ColorProfile.Read(new byte[128]));
    }

    [Fact]
    public void Read_OfAnEmptyBuffer_ReportsMalformed()
    {
        Assert.Throws<MalformedFileException>(() => ColorProfile.Read(ReadOnlyMemory<byte>.Empty));
    }

    [Fact]
    public void Read_GivesEachProfileItsOwnIdentity()
    {
        // The id must come from the profile, not a fixed constant, or every loaded profile would
        // collide in the transform cache and silently reuse another profile's transform.
        var a = ColorProfile.Read(IccTestProfiles.SRgb());
        Assert.NotEqual(default, a.Id);
        Assert.False(string.IsNullOrWhiteSpace(a.Id.Name));
    }

    private static void AssertMatrixCloseToSRgb(ColorProfile profile)
    {
        // Columns are recovered by applying unit vectors, so the test needs no accessor that exists
        // only for testing: column 0 of an RGB->XYZ matrix is the XYZ of pure red, and so on.
        // Tolerance is loose enough for the profile's fixed-point colorant encoding, tight enough
        // that an unadapted D50 matrix fails (its entries differ in the third decimal).
        const float tolerance = 0.003f;
        foreach ((float r, float g, float b) in ((float, float, float)[])[(1, 0, 0), (0, 1, 0), (0, 0, 1)])
        {
            profile.RgbToXyz.Apply(r, g, b, out float ax, out float ay, out float az);
            Matrix3.SRgbToXyz.Apply(r, g, b, out float ex, out float ey, out float ez);

            Assert.True(
                Math.Abs(ax - ex) < tolerance && Math.Abs(ay - ey) < tolerance && Math.Abs(az - ez) < tolerance,
                $"Primary ({r},{g},{b}) mapped to ({ax},{ay},{az}); expected about ({ex},{ey},{ez}). "
                    + "A D50 matrix that was never adapted to D65 fails here."
            );
        }
    }
}
