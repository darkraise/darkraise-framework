using System.Diagnostics;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Windows;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class WindowFinderTests : IDisposable
{
    readonly string _prefix = "DrWindowFinderTest-" + Guid.NewGuid().ToString("N");
    readonly PumpedTestWindow _window;

    public WindowFinderTests() => _window = new PumpedTestWindow(_prefix + "-one");

    public void Dispose() => _window.Dispose();

    static void AssertCancelsPromptly(Func<object?> wait)
    {
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => wait());
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    static CancellationToken Cancelled() => new(canceled: true);

    [Fact]
    public void Find_ExactTitleWithHiddenToo_FindsTheWindow()
    {
        var found = new WindowFinder(name: _window.Title, flags: FindWindowOptions.HiddenToo).Find();
        Assert.Equal(_window.Handle, found.Handle);
    }

    [Fact]
    public void Find_HiddenWindow_IsSkippedWithoutHiddenToo()
    {
        Assert.True(new WindowFinder(name: _window.Title).Find().IsNull);
    }

    [Fact]
    public void Find_WildcardName_Matches()
    {
        var found = new WindowFinder(name: _prefix + "*", flags: FindWindowOptions.HiddenToo).Find();
        Assert.Equal(_window.Handle, found.Handle);
    }

    [Fact]
    public void FindAll_ReturnsEveryMatch()
    {
        using var second = new PumpedTestWindow(_prefix + "-two");
        var all = new WindowFinder(name: _prefix + "*", flags: FindWindowOptions.HiddenToo).FindAll();
        Assert.Equal(2, all.Length);
    }

    [Fact]
    public void Find_ClassAndProgramFilters_Apply()
    {
        var program = Process.GetCurrentProcess().ProcessName;
        var match = new WindowFinder(_window.Title, "Static", program, FindWindowOptions.HiddenToo).Find();
        var miss = new WindowFinder(_window.Title, "Static", "no-such-program", FindWindowOptions.HiddenToo).Find();
        Assert.Equal(_window.Handle, match.Handle);
        Assert.True(miss.IsNull);
    }

    [Fact]
    public void Wait_ExistingWindow_ReturnsImmediately()
    {
        var found = new WindowFinder(name: _window.Title, flags: FindWindowOptions.HiddenToo).Wait(5);
        Assert.Equal(_window.Handle, found.Handle);
    }

    [Fact]
    public void Wait_MissingWindow_ThrowsTimeoutException()
    {
        Assert.Throws<TimeoutException>(() => new WindowFinder(name: _prefix + "-absent").Wait(0.3));
    }

    [Fact]
    public void Wait_Cancelled_ThrowsOperationCanceledPromptly()
    {
        using var cancel = new TimedCancellation(200);
        AssertCancelsPromptly(() => new WindowFinder(name: _prefix + "-absent").Wait(30, cancel.Token));
    }

    [Fact]
    public void Wait_PreCancelled_ThrowsEvenWhenTheWindowExists()
    {
        var finder = new WindowFinder(name: _window.Title, flags: FindWindowOptions.HiddenToo);
        Assert.ThrowsAny<OperationCanceledException>(() => finder.Wait(5, Cancelled()));
    }

    [Fact]
    public void StaticWait_ExistingWindow_ReturnsIt()
    {
        var found = WindowHandle.Wait(5, name: _window.Title, flags: FindWindowOptions.HiddenToo);
        Assert.Equal(_window.Handle, found.Handle);
    }

    [Fact]
    public void StaticWait_PreCancelled_ThrowsEvenWhenTheWindowExists()
    {
        Assert.ThrowsAny<OperationCanceledException>(() =>
            WindowHandle.Wait(5, name: _window.Title, flags: FindWindowOptions.HiddenToo, cancellationToken: Cancelled())
        );
    }

    [Fact]
    public void StaticWait_Cancelled_ThrowsOperationCanceledPromptly()
    {
        using var cancel = new TimedCancellation(200);
        AssertCancelsPromptly(() => WindowHandle.Wait(30, name: _prefix + "-absent", cancellationToken: cancel.Token));
    }

    [Fact]
    public void WaitForClosed_ReturnsTrueAfterTheWindowCloses()
    {
        using var closing = new PumpedTestWindow(_prefix + "-closing");
        var handle = new WindowHandle(closing.Handle);
        closing.Close();
        Assert.True(handle.WaitForClosed(5));
    }

    [Fact]
    public void WaitForClosed_Cancelled_ThrowsOperationCanceledPromptly()
    {
        using var cancel = new TimedCancellation(200);
        var handle = new WindowHandle(_window.Handle);
        AssertCancelsPromptly(() => handle.WaitForClosed(30, cancel.Token));
    }

    [Fact]
    public void WaitForActive_Cancelled_ThrowsOperationCanceledPromptly()
    {
        // A hidden window that nothing activates never becomes the foreground window.
        using var cancel = new TimedCancellation(200);
        var handle = new WindowHandle(_window.Handle);
        AssertCancelsPromptly(() => handle.WaitForActive(30, cancel.Token));
    }
}
