using Darkraise.Win32UI.Automation.Os;

namespace Darkraise.Win32UI.Tests.Automation.Os;

public class PrintTests : IDisposable
{
    readonly StringWriter _writer = new();

    public PrintTests()
    {
        Print.SetOutput(_writer);
    }

    public void Dispose()
    {
        Print.ResetOutput();
        _writer.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void It_WritesValueWithNewline()
    {
        Print.It("Hello");
        Assert.Equal($"Hello{Environment.NewLine}", _writer.ToString());
    }

    [Fact]
    public void It_WritesObjectValue()
    {
        Print.It((object?)42);
        Assert.Equal($"42{Environment.NewLine}", _writer.ToString());
    }

    [Fact]
    public void It_WritesIntValue()
    {
        Print.It(42);
        Assert.Equal($"42{Environment.NewLine}", _writer.ToString());
    }

    [Fact]
    public void It_FormattedString()
    {
        Print.It("Count: {0}, Name: {1}", 5, "Test");
        Assert.Equal($"Count: 5, Name: Test{Environment.NewLine}", _writer.ToString());
    }

    [Fact]
    public void Warning_PrefixesWithWarning()
    {
        Print.Warning("disk full");
        Assert.Equal($"WARNING: disk full{Environment.NewLine}", _writer.ToString());
    }

    [Fact]
    public void Error_PrefixesWithError()
    {
        Print.Error("something broke");
        Assert.Equal($"ERROR: something broke{Environment.NewLine}", _writer.ToString());
    }

    [Fact]
    public void SetOutput_ThrowsOnNull()
    {
        Assert.Throws<ArgumentNullException>(() => Print.SetOutput(null!));
    }

    [Fact]
    public void ResetOutput_SwitchesBackToDefault()
    {
        Print.ResetOutput();
        // After reset, writing should go to Console.Out, not our StringWriter
        Print.It("after reset");
        Assert.Equal("", _writer.ToString());

        // Restore for cleanup
        Print.SetOutput(_writer);
    }

    [Fact]
    public void MultipleWrites_Accumulate()
    {
        Print.It("line1");
        Print.It("line2");
        Print.Warning("warn");

        var output = _writer.ToString();
        Assert.Contains("line1", output);
        Assert.Contains("line2", output);
        Assert.Contains("WARNING: warn", output);
    }

    [Fact]
    public void IsConsoleProcess_DoesNotThrow()
    {
        // Just verify it doesn't throw; value depends on environment
        _ = Print.IsConsoleProcess;
    }
}
