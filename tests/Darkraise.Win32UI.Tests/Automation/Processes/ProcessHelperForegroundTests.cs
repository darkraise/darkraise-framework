using Darkraise.Win32UI.Automation.Process;

namespace Darkraise.Win32UI.Tests.Automation.Processes;

public class ProcessHelperForegroundTests
{
    [Fact]
    public void AllowSetForeground_UnknownProcess_ReturnsFalse() =>
        Assert.False(ProcessHelper.AllowSetForeground(int.MaxValue - 1));
}
