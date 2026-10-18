using System.Diagnostics;
using Darkraise.Win32UI.Automation.Dialog;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Dialog;

public class AutomationDialogTests
{
    [Fact]
    public void Show_CancelledToken_ThrowsWithoutShowing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            AutomationDialog.Show("never shown", "never shown", DialogButtons.Ok, DialogIcon.None, cts.Token)
        );
    }

    [Fact]
    public void Show_NullText_Throws() =>
        Assert.Throws<ArgumentNullException>(() =>
            AutomationDialog.Show(null!, null, DialogButtons.Ok, DialogIcon.None, TestContext.Current.CancellationToken)
        );

    [Fact]
    public void ShowInput_CancelledToken_ThrowsWithoutShowing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => AutomationDialog.ShowInput("never shown", "never shown", "x", cts.Token));
    }

    [Fact]
    public void ShowInput_NullPrompt_Throws() =>
        Assert.Throws<ArgumentNullException>(() =>
            AutomationDialog.ShowInput(null!, null, null, TestContext.Current.CancellationToken)
        );
}

// These show real dialogs, each on a message-loop thread of its own, so they are owner-gated with the other
// "RealMouse" desktop tests.
[Collection("RealMouse")]
public class AutomationDialogDesktopTests
{
    const uint WM_COMMAND = 0x0111;
    const int IDOK = 1;
    const int IDYES = 6;
    static readonly TimeSpan Promptly = TimeSpan.FromSeconds(2);
    static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    static string NewTitle() => $"AutomationDialog test {Guid.NewGuid():N}";

    static WindowHandle WaitForWindow(string title) =>
        WindowHandle.Wait(
            10,
            name: title,
            flags: FindWindowOptions.Exact,
            cancellationToken: TestContext.Current.CancellationToken
        );

    [Theory]
    [InlineData(DialogButtons.Ok)]
    [InlineData(DialogButtons.YesNo)]
    public async Task Show_Cancel_ClosesTheOpenBox(DialogButtons buttons)
    {
        var title = NewTitle();
        using var cts = new CancellationTokenSource();
        var shown = Task.Run(
            () => AutomationDialog.Show("Closed by cancellation.", title, buttons, DialogIcon.Info, cts.Token),
            TestContext.Current.CancellationToken
        );
        try
        {
            var box = WaitForWindow(title);
            var clock = Stopwatch.StartNew();
            await cts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                shown.WaitAsync(Bound, TestContext.Current.CancellationToken)
            );
            Assert.True(clock.Elapsed < Promptly, $"the box took {clock.ElapsedMilliseconds} ms to close");
            Assert.False(box.IsAlive);
        }
        finally
        {
            await cts.CancelAsync();
        }
    }

    [Fact]
    public async Task Show_LiveToken_ReturnsTheButtonPressed()
    {
        var title = NewTitle();
        using var cts = new CancellationTokenSource();
        var shown = Task.Run(
            () => AutomationDialog.Show("Answered Yes by the test.", title, DialogButtons.YesNo, DialogIcon.Question, cts.Token),
            TestContext.Current.CancellationToken
        );
        try
        {
            var box = WaitForWindow(title);
            box.Post(WM_COMMAND, IDYES);
            Assert.Equal(DialogResult.Yes, await shown.WaitAsync(Bound, TestContext.Current.CancellationToken));
        }
        finally
        {
            await cts.CancelAsync();
        }
    }

    [Fact]
    public async Task ShowInput_Cancel_ClosesTheOpenDialog()
    {
        var title = NewTitle();
        using var cts = new CancellationTokenSource();
        var shown = Task.Run(
            () => AutomationDialog.ShowInput("Closed by cancellation.", title, "unchanged", cts.Token),
            TestContext.Current.CancellationToken
        );
        try
        {
            var dialog = WaitForWindow(title);
            var clock = Stopwatch.StartNew();
            await cts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                shown.WaitAsync(Bound, TestContext.Current.CancellationToken)
            );
            Assert.True(clock.Elapsed < Promptly, $"the dialog took {clock.ElapsedMilliseconds} ms to close");
            Assert.False(dialog.IsAlive);
        }
        finally
        {
            await cts.CancelAsync();
        }
    }

    [Fact]
    public async Task ShowInput_LiveToken_ReturnsTheText()
    {
        var title = NewTitle();
        using var cts = new CancellationTokenSource();
        var shown = Task.Run(
            () => AutomationDialog.ShowInput("Accepted by the test.", title, "typed value", cts.Token),
            TestContext.Current.CancellationToken
        );
        try
        {
            var dialog = WaitForWindow(title);
            dialog.Post(WM_COMMAND, IDOK);
            Assert.Equal("typed value", await shown.WaitAsync(Bound, TestContext.Current.CancellationToken));
        }
        finally
        {
            await cts.CancelAsync();
        }
    }
}
