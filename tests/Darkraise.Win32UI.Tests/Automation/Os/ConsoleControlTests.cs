using Darkraise.Win32UI.Automation.Os;

namespace Darkraise.Win32UI.Tests.Automation.Os;

public class ConsoleControlTests
{
    [Fact]
    public void EnableCtrlC_IsSafeToCallRepeatedly()
    {
        var first = ConsoleControl.EnableCtrlC();
        Assert.Equal(first, ConsoleControl.EnableCtrlC());
    }
}
