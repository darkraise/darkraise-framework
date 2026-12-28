using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Input;

/// <summary>
/// The clipboard with a window as its owner. Neither this collection nor "RealClipboard" runs beside another, so the two
/// never meet on the machine's clipboard.
/// </summary>
[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class ClipboardOwnerTests : IDisposable
{
    const uint WM_RENDERFORMAT = 0x0305;
    const uint WM_DESTROYCLIPBOARD = 0x0307;

    static readonly uint PrivateFormat = Clipboard.RegisterFormat("Darkraise.Tests.ClipboardOwnerTests");

    readonly PumpedTestWindow _owner = new(nameof(ClipboardOwnerTests));
    readonly NativeMethods.WndProc _procedure;
    readonly nint _ownProcedure;

    // One answer for each time the owner heard from Windows in the middle of a write or a read. A true may be another
    // program's, which opened the clipboard with no window; a false is always this process's.
    readonly ConcurrentQueue<bool> _othersGotIn = [];
    byte[]? _promised;

    public ClipboardOwnerTests()
    {
        _procedure = OnMessage;
        _ownProcedure = NativeMethods.GetWindowLongPtrW(_owner.Handle, NativeConstants.GWLP_WNDPROC);
        NativeMethods.SetWindowLongPtrW(
            _owner.Handle,
            NativeConstants.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(_procedure)
        );
    }

    public void Dispose() => _owner.Dispose();

    // On the owner's thread, while the thread of the test waits in the middle of its write or read.
    nint OnMessage(nint window, uint message, nint wParam, nint lParam)
    {
        if (message is not (WM_DESTROYCLIPBOARD or WM_RENDERFORMAT))
            return NativeMethods.CallWindowProcW(_ownProcedure, window, message, wParam, lParam);

        var holder = GetOpenClipboardWindow();
        _ = NativeMethods.GetWindowThreadProcessId(holder, out var process);
        // A clipboard manager may look at every change; it gets no answer, so the test's own read still has to ask.
        if (holder != 0 && process != Environment.ProcessId)
            return 0;

        // Held with no window, it goes to anybody who opens it with none. That is not tried: Windows would refuse the test's
        // write then, and leak a USER object of the whole session with it.
        var gotIn = holder == 0;
        if (!gotIn && NativeMethods.OpenClipboard(0))
        {
            gotIn = true;
            NativeMethods.CloseClipboard();
        }
        _othersGotIn.Enqueue(gotIn);
        if (!gotIn && message == WM_RENDERFORMAT && _promised is not null)
            NativeMethods.SetClipboardData((uint)wParam, Block(_promised));
        return 0;
    }

    internal static nint Block(byte[] data)
    {
        var block = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)data.Length);
        Marshal.Copy(data, 0, NativeMethods.GlobalLock(block), data.Length);
        NativeMethods.GlobalUnlock(block);
        return block;
    }

    void TheOwnerOpensTheClipboard() =>
        Assert.True(SpinWait.SpinUntil(() => NativeMethods.OpenClipboard(_owner.Handle), TimeSpan.FromSeconds(5)));

    /// <summary>Makes the window own the clipboard with data that Windows asks it for only when somebody reads it.</summary>
    void TheOwnerPromises(uint format, byte[]? data)
    {
        TheOwnerOpensTheClipboard();
        NativeMethods.EmptyClipboard();
        NativeMethods.SetClipboardData(format, 0);
        NativeMethods.CloseClipboard();
        _promised = data;
        _othersGotIn.Clear();
    }

    [Fact]
    public void TryGetText_OfTextItsOwnerNeverDelivers_Fails() =>
        ClipboardTests.RoundTrip(() =>
        {
            TheOwnerPromises(NativeConstants.CF_UNICODETEXT, null);
            Assert.True(Clipboard.ContainsText());

            Assert.False(Clipboard.TryGetText(out var text));
            Assert.Null(text);
        });

    // Emptying the clipboard tells its owner so, which is between the opening and the first block.
    [Theory]
    [InlineData("text")]
    [InlineData("text and data")]
    [InlineData("html")]
    [InlineData("files")]
    [InlineData("image")]
    [InlineData("image bytes")]
    [InlineData("nothing")]
    public void AWrite_KeepsOthersOut(string kind) =>
        ClipboardTests.RoundTrip(() =>
        {
            TheOwnerPromises(NativeConstants.CF_UNICODETEXT, null);

            var written = Write(kind);

            Assert.Single(_othersGotIn, false);
            Assert.True(written);
        });

    // When the window that owns the clipboard goes, Windows frees every block that it gave this process from the clipboard, also
    // one that another thread is reading, and that crash cannot be caught. So it has to go before anybody else gets in.
    [Theory]
    [InlineData("text")]
    [InlineData("text of a control")]
    [InlineData("text and data")]
    [InlineData("html")]
    [InlineData("files")]
    [InlineData("image")]
    [InlineData("image bytes")]
    [InlineData("nothing")]
    public void AWrite_KeepsOthersOut_UntilItsWindowIsGone(string kind) =>
        ClipboardTests.RoundTrip(() =>
        {
            const int WH_CBT = 5;
            const int HCBT_DESTROYWND = 4;
            var openToTheEnd = false;
            HookProc procedure = (code, window, lParam) =>
            {
                openToTheEnd |= code == HCBT_DESTROYWND && GetOpenClipboardWindow() == window;
                return NativeMethods.CallNextHookEx(0, code, window, lParam);
            };
            var hook = NativeMethods.SetWindowsHookExW(WH_CBT, procedure, 0, NativeMethods.GetCurrentThreadId());
            try
            {
                Assert.True(Write(kind));
            }
            finally
            {
                NativeMethods.UnhookWindowsHookEx(hook);
                GC.KeepAlive(procedure);
            }

            Assert.True(openToTheEnd);
        });

    // What the owner only promised is asked for when somebody reads it, which is between the opening and the closing.
    [Theory]
    [InlineData("text")]
    [InlineData("text for a control")]
    [InlineData("text and data")]
    [InlineData("html")]
    [InlineData("files")]
    [InlineData("image bytes")]
    public void ARead_KeepsOthersOut(string kind) =>
        ClipboardTests.RoundTrip(() =>
        {
            var (format, read) = Reading(kind);
            Assert.True(Write(kind));
            TheOwnerPromises(format, Clipboard.GetData(format));

            var value = read();

            Assert.Single(_othersGotIn, false);
            Assert.NotNull(value);
        });

    // A program empties the clipboard before it writes, and what Windows makes itself, such as the DIB of a bitmap, is there only
    // when the program closes it. Until then the clipboard seems to hold nothing.
    [Theory]
    [InlineData("text")]
    [InlineData("text for a control")]
    [InlineData("text and data")]
    [InlineData("html")]
    [InlineData("files")]
    [InlineData("files for a file browser")]
    [InlineData("image")]
    [InlineData("image bytes")]
    public void ARead_WaitsForAWriteThatHasBegun(string kind) =>
        ClipboardTests.RoundTrip(() =>
        {
            var (format, read) = Reading(kind);
            Assert.True(Write(kind));
            var data = Clipboard.GetData(format);
            Assert.NotNull(data);
            object? value = null;
            var reader = new Thread(() => value = read());

            TheOwnerOpensTheClipboard();
            NativeMethods.EmptyClipboard();
            reader.Start();
            Thread.Sleep(50);
            if (kind == "image")
                NativeMethods.SetClipboardData(NativeConstants.CF_BITMAP, NativeMethods.CreateBitmap(1, 1, 1, 32, 0));
            else
                NativeMethods.SetClipboardData(format, Block(data));
            NativeMethods.CloseClipboard();
            reader.Join();

            Assert.NotNull(value);
        });

    bool Write(string kind) =>
        kind switch
        {
            "text" or "text for a control" => Clipboard.TrySetText("mine"),
            "text of a control" => CodeClipboard.SetText("mine", _owner.Handle),
            "text and data" => Clipboard.SetTextAndData("mine", PrivateFormat, [1, 2]),
            "html" => Clipboard.SetHtml("<p>mine</p>"),
            "files" or "files for a file browser" => Clipboard.SetFiles(@"C:\temp\mine.txt"),
            "image" => Clipboard.SetImage([1, 2, 3, 255], 1, 1),
            "image bytes" => Clipboard.SetImageBytes([1, 2, 3, 4]),
            _ => Clipboard.Clear(),
        };

    static (uint Format, Func<object?> Read) Reading(string kind) =>
        kind switch
        {
            "text" => (NativeConstants.CF_UNICODETEXT, () => Clipboard.TryGetText(out var text) ? text : null),
            "text for a control" => (NativeConstants.CF_UNICODETEXT, CodeClipboard.GetText),
            "html" => (Clipboard.RegisterFormat("HTML Format"), Clipboard.GetHtml),
            "files" => (NativeConstants.CF_HDROP, Clipboard.GetFiles),
            "files for a file browser" => (NativeConstants.CF_HDROP, () => FileBrowserCommands.PasteSources().FirstOrDefault()),
            "image" => (NativeConstants.CF_DIB, () => ImageSource.FromClipboard()),
            "image bytes" => (NativeConstants.CF_DIB, Clipboard.GetImageBytes),
            _ => (PrivateFormat, () => Clipboard.GetData(PrivateFormat)),
        };

    // A process may have 10,000 windows, and one that stayed with every call would use them up.
    [Fact]
    public void NoCallLeavesItsWindowBehind_NotEvenWhenTheClipboardIsBusy()
    {
        var before = HiddenWindowsOfThisThread();

        Assert.True(Clipboard.TrySetText("mine"));
        Assert.True(Clipboard.TryGetText(out _));
        TheOwnerOpensTheClipboard();
        try
        {
            Assert.False(Clipboard.TryGetText(out _));
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }

        Assert.Equal(before, HiddenWindowsOfThisThread());
    }

    static int HiddenWindowsOfThisThread()
    {
        var count = 0;
        nint window = 0;
        while ((window = NativeMethods.FindWindowExW(NativeConstants.HWND_MESSAGE, window, "Static", null)) != 0)
        {
            if (NativeMethods.GetWindowThreadProcessId(window, out _) == NativeMethods.GetCurrentThreadId())
                count++;
        }
        return count;
    }

    [DllImport("user32.dll")]
    static extern nint GetOpenClipboardWindow();
}
