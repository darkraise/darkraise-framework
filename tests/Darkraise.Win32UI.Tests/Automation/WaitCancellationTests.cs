using System.Diagnostics;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Tests.Automation.Support;
using ProcessHelper = Darkraise.Win32UI.Automation.Process.ProcessHelper;

namespace Darkraise.Win32UI.Tests.Automation;

/// <summary>
/// Each wait polls a condition that never becomes true, so only the token can end it before the timeout.
/// </summary>
public class WaitCancellationTests
{
    static void AssertCancelsPromptly(Func<CancellationToken, bool> wait)
    {
        using var cancel = new TimedCancellation(200);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => wait(cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ProcessWaitForStart_Cancelled_Throws()
    {
        var name = "no-such-process-" + Guid.NewGuid().ToString("N");
        AssertCancelsPromptly(token => ProcessHelper.WaitForStart(name, 30, token));
    }

    [Fact]
    public void ProcessWaitForExitByName_Indefinite_Cancelled_Throws()
    {
        var name = Process.GetCurrentProcess().ProcessName;
        AssertCancelsPromptly(token => ProcessHelper.WaitForExit(name, 0, token));
    }

    [Fact]
    public void ProcessWaitForExitById_Indefinite_Cancelled_Throws()
    {
        AssertCancelsPromptly(token => ProcessHelper.WaitForExit(Environment.ProcessId, 0, token));
    }

    [Fact]
    public void KeyboardWaitForKey_Cancelled_Throws()
    {
        AssertCancelsPromptly(token => Keyboard.WaitForKey(30, KeyCode.F24, token));
    }

    [Fact]
    public void MouseWaitForClick_Cancelled_Throws()
    {
        AssertCancelsPromptly(token => Mouse.WaitForClick(30, MouseButton.X2, token));
    }
}
