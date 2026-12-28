using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Dialog;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Dialog;

/// <summary>
/// The open input dialog, on a desktop that nobody sees. Each test drives it in steps that run on the dialog's own
/// thread, from a timer of its message loop: Windows delivers a timer only when no message waits, so every step sees what
/// the keys that the step before it posted have done.
/// </summary>
[Collection(AutomationWindowsCollectionDefinition.Name)]
public class InputDialogTests
{
    const int Ok = 1;
    const int Cancel = 2;
    const int Edit = 100;
    const int Prompt = 101;
    const uint WM_ACTIVATE = 0x0006;
    const uint WM_GETFONT = 0x0031;
    const uint WM_GETDLGCODE = 0x0087;
    const uint EM_GETSEL = 0x00B0;
    const uint WM_KEYDOWN = 0x0100;
    const uint WM_CHAR = 0x0102;
    const uint WM_DPICHANGED = 0x02E0;
    const nint DLGC_DEFPUSHBUTTON = 0x0010;
    const nint DLGC_UNDEFPUSHBUTTON = 0x0020;
    const int VK_TAB = 0x09;
    const int VK_RETURN = 0x0D;
    const int VK_SHIFT = 0x10;
    const int VK_ESCAPE = 0x1B;
    const nint PerMonitorV2 = -4;
    const nint Unaware = -1;

    [Fact]
    public void Opens_WithTheTextFocusedAndSelected()
    {
        var focus = 0;
        nint selection = 0;
        Drive(
            "four",
            _ => focus = Focused(),
            _ => selection = NativeMethods.SendMessage(NativeMethods.GetFocus(), EM_GETSEL, 0, 0),
            _ => Press(VK_ESCAPE)
        );

        Assert.Equal(Edit, focus);
        Assert.Equal(4 << 16, selection);
    }

    [Fact]
    public void Tab_GoesThroughTheTextBoxAndTheButtons()
    {
        var order = new List<int>();
        Action<nint> tab = _ => Press(VK_TAB);
        Action<nint> note = _ => order.Add(Focused());
        Drive("x", tab, note, tab, note, tab, note, _ => Press(VK_ESCAPE));

        Assert.Equal([Ok, Cancel, Edit], order);
    }

    // The key state is this thread's own table; no other program sees it.
    [Fact]
    public void ShiftTab_GoesBackwards()
    {
        var order = new List<int>();
        Action<nint> tab = _ => Press(VK_TAB);
        Action<nint> note = _ => order.Add(Focused());
        Drive("x", _ => HoldShift(true), tab, note, tab, note, tab, note, _ => HoldShift(false), _ => Press(VK_ESCAPE));

        Assert.Equal([Cancel, Ok, Edit], order);
    }

    [Theory]
    [InlineData(0, "typed")]
    [InlineData(1, "typed")]
    [InlineData(2, null)]
    public void Enter_Accepts_ExceptOnCancel(int tabs, string? expected) =>
        Assert.Equal(expected, Drive("typed", [.. Tabs(tabs), _ => Press(VK_RETURN)]));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Escape_Cancels(int tabs) => Assert.Null(Drive("typed", [.. Tabs(tabs), _ => Press(VK_ESCAPE)]));

    [Fact]
    public void TheDefaultButton_IsTheOneThatEnterPresses()
    {
        var defaults = new List<int>();
        Action<nint> note = dialog =>
        {
            foreach (var id in new[] { Ok, Cancel })
            {
                var code = NativeMethods.SendMessage(NativeMethods.GetDlgItem(dialog, id), WM_GETDLGCODE, 0, 0);
                if ((code & (DLGC_DEFPUSHBUTTON | DLGC_UNDEFPUSHBUTTON)) == DLGC_DEFPUSHBUTTON)
                    defaults.Add(id);
            }
        };
        Action<nint> tab = _ => Press(VK_TAB);
        Drive("x", note, tab, note, tab, note, tab, note, _ => Press(VK_ESCAPE));

        Assert.Equal([Ok, Ok, Cancel, Ok], defaults);
    }

    [Fact]
    public void ComingBackToTheDialog_KeepsTheFocusWhereItWas()
    {
        var focus = 0;
        Drive(
            "x",
            [
                .. Tabs(2),
                dialog => NativeMethods.SendMessage(dialog, WM_ACTIVATE, 0, 0),
                dialog => NativeMethods.SendMessage(dialog, WM_ACTIVATE, 1, 0),
                _ => focus = Focused(),
                _ => Press(VK_ESCAPE),
            ]
        );

        Assert.Equal(Cancel, focus);
    }

    [Fact]
    public void SeveralDialogsAtOnce_KeepTheirOwnAnswers()
    {
        using var allOpen = new Barrier(3);
        var answers = new string?[3];
        Parallel.For(
            0,
            3,
            new ParallelOptions { MaxDegreeOfParallelism = 3 },
            i =>
                answers[i] = Drive(
                    "replaced",
                    _ => Assert.True(allOpen.SignalAndWait(TimeSpan.FromSeconds(10))),
                    _ => NativeMethods.PostMessage(NativeMethods.GetFocus(), WM_CHAR, 'a' + i, 0),
                    _ => Press(VK_RETURN)
                )
        );

        Assert.Equal(["a", "b", "c"], answers);
    }

    [Fact]
    public void TheDialog_IsPerMonitorAware_AndItsThreadOnlyMeanwhile()
    {
        var aware = false;
        var after = false;
        Drive(
            "x",
            [
                dialog => aware = AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(dialog), PerMonitorV2),
                _ => Press(VK_ESCAPE),
            ],
            closed: () => after = AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), Unaware)
        );

        Assert.True(aware);
        Assert.True(after);
    }

    [Fact]
    public void Opens_InTheMiddleOfTheWorkArea_AtTheScaleOfTheMonitor()
    {
        var expected = default(AutoRect);
        var window = default(AutoRect);
        InputDialogLayout layout = default;
        InputDialogLayout shown = default;
        Drive(
            "x",
            dialog =>
            {
                var monitor = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
                Assert.True(NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromWindow(dialog, 0), ref monitor));
                layout = InputDialogLayout.For(NativeMethods.GetDpiForWindow(dialog), FontPixels(dialog));
                expected = AutoRect.FromXYWH(
                    monitor.rcWork.Left + (monitor.rcWork.Width - layout.Width) / 2,
                    monitor.rcWork.Top + (monitor.rcWork.Height - layout.Height) / 2,
                    layout.Width,
                    layout.Height
                );
                window = Bounds(dialog);
                shown = Shown(dialog);
            },
            _ => Press(VK_ESCAPE)
        );

        Assert.Equal(expected, window);
        Assert.Equal(layout, shown);
    }

    [Fact]
    public void AMonitorWithAnotherScale_LaysTheDialogOutAnew_AndFreesItsFonts()
    {
        uint dpi = 0;
        var suggested = default(AutoRect);
        var window = default(AutoRect);
        InputDialogLayout shown = default;
        var pixels = 0;
        nint first = 0;
        nint second = 0;
        Drive(
            "x",
            [
                dialog =>
                {
                    first = FontOf(dialog, Edit);
                    var current = NativeMethods.GetDpiForWindow(dialog);
                    dpi = current == 192 ? 96u : 192;
                    var (width, height) = ((int)(400 * dpi / 96), (int)(160 * dpi / 96));
                    pixels = (int)(FontPixels(dialog) * dpi / current);
                    suggested = AutoRect.FromXYWH(30, 40, width, height);
                    ChangeDpi(dialog, dpi, suggested);
                    window = Bounds(dialog);
                    shown = Shown(dialog);
                    second = FontOf(dialog, Edit);
                    foreach (var id in new[] { Prompt, Ok, Cancel })
                        Assert.Equal(second, FontOf(dialog, id));
                    Assert.InRange(FontPixels(dialog), pixels - 1, pixels + 1);
                    pixels = FontPixels(dialog);
                },
                _ => Press(VK_ESCAPE),
            ]
        );

        Assert.Equal(suggested, window);
        var layout = InputDialogLayout.For(dpi, pixels);
        Assert.Equal(layout with { Width = suggested.Width, Height = suggested.Height }, shown);
        Assert.NotEqual(0, first);
        Assert.NotEqual(0, second);
        // The dialog's thread has ended: until then one of its device contexts can hold a font that is deleted already.
        Assert.Equal(0u, GetObjectType(first));
        Assert.Equal(0u, GetObjectType(second));
    }

    static string? Drive(string text, params Action<nint>[] steps) => Drive(text, steps, closed: null);

    /// <summary>
    /// Shows the dialog on a desktop of its own, runs one step per turn of its message loop and returns its answer.
    /// <paramref name="closed"/> runs on the dialog's thread once the dialog is gone.
    /// </summary>
    static string? Drive(string text, Action<nint>[] steps, Action? closed)
    {
        using var desktop = new PrivateDesktop();
        using var giveUp = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        string? answer = null;
        ExceptionDispatchInfo? failure = null;
        var next = 0;
        var title = $"Input dialog test {Guid.NewGuid():N}";
        var thread = new Thread(() =>
        {
            TimerProc step = (_, _, _, _) =>
            {
                if (next >= steps.Length || failure is not null)
                    return;
                try
                {
                    var dialog = FindWindowW(null, title);
                    Assert.NotEqual(0, dialog);
                    steps[next++](dialog);
                }
                catch (Exception exception)
                {
                    failure = ExceptionDispatchInfo.Capture(exception);
                    giveUp.Cancel();
                }
            };
            nint timer = 0;
            try
            {
                desktop.Enter();
                _ = SetThreadDpiAwarenessContext(Unaware);
                timer = NativeMethods.SetTimer(0, 0, 10, Marshal.GetFunctionPointerForDelegate(step));
                Assert.NotEqual(0, timer);
                answer = InputDialogHelper.Show("never seen", title, text, giveUp.Token);
                closed?.Invoke();
            }
            catch (Exception exception)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                NativeMethods.KillTimer(0, timer);
                GC.KeepAlive(step);
            }
        });
        thread.Start();
        thread.Join();

        failure?.Throw();
        Assert.False(giveUp.IsCancellationRequested, $"the dialog was still open after step {next} of {steps.Length}");
        Assert.Equal(steps.Length, next);
        return answer;
    }

    static IEnumerable<Action<nint>> Tabs(int count) => Enumerable.Repeat<Action<nint>>(_ => Press(VK_TAB), count);

    static int Focused() => GetDlgCtrlID(NativeMethods.GetFocus());

    static void Press(int key) => Assert.True(NativeMethods.PostMessage(NativeMethods.GetFocus(), WM_KEYDOWN, key, 1));

    static void HoldShift(bool down)
    {
        var keys = new byte[256];
        keys[VK_SHIFT] = down ? (byte)0x80 : (byte)0;
        Assert.True(SetKeyboardState(keys));
    }

    static nint FontOf(nint dialog, int id) => NativeMethods.SendMessage(NativeMethods.GetDlgItem(dialog, id), WM_GETFONT, 0, 0);

    static unsafe int FontPixels(nint dialog)
    {
        LOGFONT font;
        Assert.Equal(sizeof(LOGFONT), GetObjectW(FontOf(dialog, Edit), sizeof(LOGFONT), &font));
        return Math.Abs(font.lfHeight);
    }

    static InputDialogLayout Shown(nint dialog)
    {
        var window = Bounds(dialog);
        return new(window.Width, window.Height, Place(Prompt), Place(Edit), Place(Ok), Place(Cancel));

        AutoRect Place(int id)
        {
            var origin = default(POINT);
            Assert.True(ClientToScreen(dialog, ref origin));
            return Bounds(NativeMethods.GetDlgItem(dialog, id)).Offset(-origin.X, -origin.Y);
        }
    }

    static AutoRect Bounds(nint window)
    {
        Assert.True(GetWindowRect(window, out var rect));
        return new(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    static unsafe void ChangeDpi(nint dialog, uint dpi, AutoRect suggested)
    {
        var rect = new RECT(suggested.Left, suggested.Top, suggested.Right, suggested.Bottom);
        NativeMethods.SendMessage(dialog, WM_DPICHANGED, (nint)(dpi | dpi << 16), (nint)(&rect));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint FindWindowW(string? className, string title);

    [DllImport("user32.dll")]
    static extern int GetDlgCtrlID(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetKeyboardState(byte[] keys);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowRect(nint window, out RECT rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ClientToScreen(nint window, ref POINT point);

    [DllImport("user32.dll")]
    static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    static extern nint GetThreadDpiAwarenessContext();

    [DllImport("user32.dll")]
    static extern nint GetWindowDpiAwarenessContext(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool AreDpiAwarenessContextsEqual(nint left, nint right);

    [DllImport("gdi32.dll")]
    static extern unsafe int GetObjectW(nint handle, int size, void* value);

    [DllImport("gdi32.dll")]
    static extern uint GetObjectType(nint handle);
}
