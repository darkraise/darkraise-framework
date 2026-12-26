using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Dialog;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Dialog;

[Collection(AutomationWindowsCollectionDefinition.Name)]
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

    // Null would read as Cancel. The thread stands on a desktop it may not create windows on, so no window ever exists.
    [Fact]
    public void ShowInput_ThatCannotBeCreated_ThrowsWindowsReason()
    {
        const int ERROR_ACCESS_DENIED = 5;
        using var desktop = new PrivateDesktop();
        var readOnly = OpenDesktopW(desktop.Name, 0, false, DESKTOP_READOBJECTS);
        try
        {
            Assert.NotEqual(0, readOnly);
            var moved = false;
            Exception? thrown = null;
            var thread = new Thread(() =>
            {
                moved = SetThreadDesktop(readOnly);
                if (moved)
                    thrown = Record.Exception(() =>
                        InputDialogHelper.Show("never shown", "never shown", "x", CancellationToken.None)
                    );
            });
            thread.Start();
            thread.Join();

            Assert.True(moved);
            var refused = Assert.IsType<Win32Exception>(thrown);
            Assert.Equal(ERROR_ACCESS_DENIED, refused.NativeErrorCode);
            Assert.Equal(
                $"The input dialog could not be created. {new Win32Exception(ERROR_ACCESS_DENIED).Message}",
                refused.Message
            );
        }
        finally
        {
            CloseDesktop(readOnly);
        }
    }

    // A box without its text would answer OK with an empty one. The hook is this thread's own and stops the one control; the
    // desktop is one that nobody sees, and the token ends a box that opens all the same.
    [Theory]
    [InlineData("Static", 101)]
    [InlineData("Edit", 100)]
    [InlineData("Button", 1)]
    [InlineData("Button", 2)]
    public void ShowInput_WithAControlThatCannotBeCreated_Throws(string className, int id)
    {
        const int WH_CBT = 5;
        const int HCBT_CREATEWND = 3;
        using var desktop = new PrivateDesktop();
        using var giveUp = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var refused = new List<string>();
        Exception? thrown = null;
        var thread = new Thread(() =>
        {
            thrown = Record.Exception(() =>
            {
                desktop.Enter();
                HookProc refuse = (code, window, creation) =>
                {
                    if (code != HCBT_CREATEWND || MenuOf(creation) != id)
                        return NativeMethods.CallNextHookEx(0, code, window, creation);
                    refused.Add(new WindowHandle(window).ClassName);
                    return 1;
                };
                var hook = NativeMethods.SetWindowsHookExW(WH_CBT, refuse, 0, NativeMethods.GetCurrentThreadId());
                Assert.NotEqual(0, hook);
                try
                {
                    InputDialogHelper.Show("never seen", "never seen", "x", giveUp.Token);
                }
                finally
                {
                    NativeMethods.UnhookWindowsHookEx(hook);
                    GC.KeepAlive(refuse);
                }
            });
        });
        thread.Start();
        thread.Join();

        Assert.Equal([className], refused);
        var failure = Assert.IsType<Win32Exception>(thrown);
        Assert.StartsWith("The input dialog could not be created. ", failure.Message, StringComparison.Ordinal);

        // CBT_CREATEWND starts with a pointer to the CREATESTRUCT, whose third field is the menu, or the control's id.
        static nint MenuOf(nint creation) => Marshal.ReadIntPtr(Marshal.ReadIntPtr(creation), 2 * nint.Size);
    }

    const uint DESKTOP_READOBJECTS = 0x0001;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint OpenDesktopW(string name, uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetThreadDesktop(nint desktop);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseDesktop(nint desktop);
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
