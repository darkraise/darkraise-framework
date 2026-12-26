using Darkraise.Win32UI.Automation.Process;

namespace Darkraise.Win32UI.Tests.Automation.Processes;

public class ProcessLauncherTests
{
    static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Theory]
    [InlineData("missing program", 2)] // ERROR_FILE_NOT_FOUND
    [InlineData("folder", 5)] // ERROR_ACCESS_DENIED
    [InlineData("no name", 87)] // ERROR_INVALID_PARAMETER; Windows is not asked
    public void RunCapture_AFailedStart_KeepsTheReason(string what, int error)
    {
        var program = what switch
        {
            "folder" => Environment.SystemDirectory,
            "no name" => "",
            _ => Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.exe"),
        };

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
