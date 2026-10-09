using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Os;

namespace Darkraise.Win32UI.Tests.Automation.Os;

[SupportedOSPlatform("windows")]
public class ComputerTests
{
    [Fact]
    public void UserName_MatchesEnvironment()
    {
        Assert.Equal(Environment.UserName, Computer.UserName);
    }

    [Fact]
    public void MachineName_MatchesEnvironment()
    {
        Assert.Equal(Environment.MachineName, Computer.MachineName);
    }

    [Fact]
    public void ProcessorCount_MatchesEnvironment()
    {
        Assert.Equal(Environment.ProcessorCount, Computer.ProcessorCount);
    }

    [Fact]
    public void ProcessorCount_IsPositive()
    {
        Assert.True(Computer.ProcessorCount > 0);
    }

    [Fact]
    public void Is64BitOs_MatchesEnvironment()
    {
        Assert.Equal(Environment.Is64BitOperatingSystem, Computer.Is64BitOs);
    }

    [Fact]
    public void TickCount_IsPositive()
    {
        Assert.True(Computer.TickCount > 0);
    }

    [Fact]
    public void TickCount_Increases()
    {
        var tick1 = Computer.TickCount;
        Thread.Sleep(10);
        var tick2 = Computer.TickCount;
        Assert.True(tick2 >= tick1);
    }

    [Fact]
    public void UserName_IsNotEmpty()
    {
        Assert.False(string.IsNullOrEmpty(Computer.UserName));
    }

    [Fact]
    public void MachineName_IsNotEmpty()
    {
        Assert.False(string.IsNullOrEmpty(Computer.MachineName));
    }
}
