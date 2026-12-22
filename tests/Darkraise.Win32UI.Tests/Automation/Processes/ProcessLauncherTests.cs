using Darkraise.Win32UI.Automation.Process;

namespace Darkraise.Win32UI.Tests.Automation.Processes;

public class ProcessLauncherTests
{
    static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Theory]
    [InlineData("missing program", 2)] // ERROR_FILE_NOT_FOUND
    [InlineData("folder", 5)] // ERROR_ACCESS_DENIED
    public void RunCapture_AFailedStart_KeepsWindowsReason(string what, int error)
    {
        var program =
            what == "folder" ? Environment.SystemDirectory : Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.exe");

        var output = ProcessLauncher.RunCapture(program);

        Assert.Equal(-1, output.ExitCode);
        Assert.NotNull(output.StartError);
        Assert.Equal(error, output.StartError.NativeErrorCode);
        Assert.Equal(output.StartError.Message, output.StandardError);
    }

    [Fact]
    public void RunCapture_AProgramThatEndsWithMinusOne_IsNotAFailedStart()
    {
        var output = ProcessLauncher.RunCapture(Cmd, "/c echo ran& exit -1");

        Assert.Equal(-1, output.ExitCode);
        Assert.Equal("ran", output.StandardOutput);
        Assert.Null(output.StartError);
    }
}
