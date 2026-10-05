using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class DocumentLimitsTests
{
    [Fact]
    public void Validate_OverAxisCap_ThrowsNamingLimit()
    {
        var ex = Assert.Throws<DocumentLimitException>(() =>
            DocumentLimits.Validate(new SizeI(40_000, 100))
        );
        Assert.Contains("32768", ex.Message);
    }

    [Fact]
    public void Validate_OverTotalPixels_Throws() =>
        Assert.Throws<DocumentLimitException>(() =>
            DocumentLimits.Validate(new SizeI(20_000, 20_000))
        );

    [Fact]
    public void Validate_AtLimit_Passes() => DocumentLimits.Validate(new SizeI(32_768, 6_103)); // 32768*6103 = 199,983,104 ≤ 200M

    [Fact]
    public void ValidateLayerCount_OverCap_Throws() =>
        Assert.Throws<DocumentLimitException>(() => DocumentLimits.ValidateLayerCount(1_001));
}
