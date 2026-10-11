using Darkraise.Imaging.Formats.Ingest;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class OrientationTests
{
    [Theory]
    [InlineData(1, false, false, false)] // normal
    [InlineData(2, false, true, false)] // flip horizontal
    [InlineData(3, false, true, true)] // rotate 180
    [InlineData(4, false, false, true)] // flip vertical
    [InlineData(5, true, false, false)] // transpose
    [InlineData(6, true, true, false)] // rotate 90 CW
    [InlineData(7, true, true, true)] // transverse
    [InlineData(8, true, false, true)] // rotate 90 CCW
    public void OrientationTransform_MapsExifToOps(int exif, bool transpose, bool flipX, bool flipY)
    {
        var (t, fx, fy) = SurfaceIngest.OrientationTransform(exif);
        Assert.Equal((transpose, flipX, flipY), (t, fx, fy));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(-1)]
    public void OrientationTransform_OutOfRange_IsIdentity(int exif)
    {
        Assert.Equal((false, false, false), SurfaceIngest.OrientationTransform(exif));
    }
}
