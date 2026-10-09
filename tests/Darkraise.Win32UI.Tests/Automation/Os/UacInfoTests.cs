using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Os;

namespace Darkraise.Win32UI.Tests.Automation.Os;

[SupportedOSPlatform("windows")]
public class UacInfoTests
{
    [Fact]
    public void IsAdmin_DoesNotThrow()
    {
        _ = UacInfo.IsAdmin;
    }

    [Fact]
    public void IsElevated_DoesNotThrow()
    {
        _ = UacInfo.IsElevated;
    }

    [Fact]
    public void IntegrityLevel_ReturnsValidValue()
    {
        var level = UacInfo.IntegrityLevel;
        Assert.True(Enum.IsDefined(level));
    }

    [Fact]
    public void IntegrityLevel_IsAtLeastMedium()
    {
        // Standard user processes are at least Medium integrity
        var level = UacInfo.IntegrityLevel;
        Assert.True(level >= IntegrityLevel.Medium);
    }

    [Fact]
    public void IsUacEnabled_DoesNotThrow()
    {
        _ = UacInfo.IsUacEnabled;
    }

    [Fact]
    public void IsUIAccess_DoesNotThrow()
    {
        _ = UacInfo.IsUIAccess;
    }

    [Fact]
    public void IsUIAccess_FalseForNormalProcess()
    {
        // Normal test processes don't have UIAccess
        Assert.False(UacInfo.IsUIAccess);
    }

    [Fact]
    public void IntegrityLevel_EnumValues()
    {
        // Verify the enum has expected values
        Assert.Equal(0, (int)IntegrityLevel.Untrusted);
        Assert.Equal(1, (int)IntegrityLevel.Low);
        Assert.Equal(2, (int)IntegrityLevel.Medium);
        Assert.Equal(3, (int)IntegrityLevel.MediumPlus);
        Assert.Equal(4, (int)IntegrityLevel.High);
        Assert.Equal(5, (int)IntegrityLevel.System);
        Assert.Equal(6, (int)IntegrityLevel.Protected);
    }

    [Fact]
    public void IsAdmin_ConsistentWithElevated()
    {
        // If elevated, should be admin (though admin doesn't always mean elevated with UAC)
        if (UacInfo.IsElevated)
            Assert.True(UacInfo.IsAdmin);
    }
}
