using Darkraise.Win32UI.Automation.Os;

namespace Darkraise.Win32UI.Tests.Automation.Os;

public class OsVersionTests
{
    [Fact]
    public void Major_ReturnsEnvironmentVersion()
    {
        Assert.Equal(Environment.OSVersion.Version.Major, OsVersion.Major);
    }

    [Fact]
    public void Minor_ReturnsEnvironmentVersion()
    {
        Assert.Equal(Environment.OSVersion.Version.Minor, OsVersion.Minor);
    }

    [Fact]
    public void Build_ReturnsEnvironmentVersion()
    {
        Assert.Equal(Environment.OSVersion.Version.Build, OsVersion.Build);
    }

    [Fact]
    public void IsWindows_ReturnsTrueOnWindows()
    {
        // Running on Windows in CI/dev, so this should be true
        Assert.True(OsVersion.IsWindows);
    }

    [Fact]
    public void MinWin10_TrueOnModernWindows()
    {
        // Tests run on Windows 10+, build >= 10240
        if (OsVersion.IsWindows && OsVersion.Build >= 10240)
            Assert.True(OsVersion.MinWin10);
    }

    [Fact]
    public void MinWin10_ImpliesIsWindows()
    {
        // If MinWin10 is true, IsWindows must also be true
        if (OsVersion.MinWin10)
            Assert.True(OsVersion.IsWindows);
    }

    [Fact]
    public void MinVersions_AreMonotonicallyOrdered()
    {
        // Higher version checks imply all lower version checks
        if (OsVersion.MinWin11_24H2)
        {
            Assert.True(OsVersion.MinWin11_23H2);
            Assert.True(OsVersion.MinWin11_22H2);
            Assert.True(OsVersion.MinWin11);
            Assert.True(OsVersion.MinWin10_1903);
            Assert.True(OsVersion.MinWin10_1809);
            Assert.True(OsVersion.MinWin10_1607);
            Assert.True(OsVersion.MinWin10);
        }
        else if (OsVersion.MinWin11)
        {
            Assert.True(OsVersion.MinWin10);
        }
    }

    [Fact]
    public void Description_IsNotNullOrEmpty()
    {
        Assert.False(string.IsNullOrEmpty(OsVersion.Description));
    }

    [Fact]
    public void Description_ContainsWindows()
    {
        if (OsVersion.IsWindows)
            Assert.Contains("Windows", OsVersion.Description);
    }

    [Fact]
    public void IsArm64Process_IsBooleanValue()
    {
        // Just ensure it doesn't throw; value depends on architecture
        _ = OsVersion.IsArm64Process;
    }

    [Fact]
    public void IsArm64OS_IsBooleanValue()
    {
        _ = OsVersion.IsArm64OS;
    }

    [Fact]
    public void Build_IsPositive()
    {
        Assert.True(OsVersion.Build > 0);
    }
}
