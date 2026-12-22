using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Input;

namespace Darkraise.Win32UI.Tests.Automation.Input;

/// <summary>
/// Exercises <see cref="Clipboard"/>'s write paths against the REAL Windows clipboard. The class has
/// no owning window and no injectable seam, so these are live round-trips rather than mocked unit
/// tests. All of them join the "RealClipboard" collection (defined once in
/// <see cref="Darkraise.Win32UI.Tests.CodeClipboardTests"/>, which disables parallelization for that
/// collection) so nothing else in the ~8,800-test suite touches the machine-global clipboard while
/// these run.
/// </summary>
[Collection("RealClipboard")]
public class ClipboardTests
{
    /// <summary>
    /// Runs one real-clipboard round-trip, retrying the WHOLE write-then-read if it does not hold.
    /// <para>The clipboard is machine-global and other processes legitimately reach into it: a
    /// clipboard manager or history service (ShareX, Win+V, an RDP session) answers the change
    /// notification a write raises by opening the clipboard to inspect it. Land in that window and the
    /// read-back finds the format gone or the clipboard locked past
    /// <c>Clipboard.TryOpenClipboard</c>'s retry budget — which is what made
    /// <see cref="SetHtml_ReturnsTrue_AndRoundTripsThroughRealClipboard"/> fail perhaps one full-suite
    /// run in three while passing every time it was run alone.</para>
    /// <para>This tolerates that interference and nothing else: a genuinely broken write fails all
    /// attempts and still fails the test. The alternative — retrying inside <c>Clipboard.GetHtml</c> —
    /// would be wrong, because "no HTML on the clipboard" is a real answer that callers depend on and
    /// must not be turned into a spin.</para>
    /// </summary>
    internal static void RoundTrip(Action attempt)
    {
        const int Attempts = 5;
        for (var i = 1; ; i++)
        {
            try
            {
                attempt();
                return;
            }
            catch (Exception) when (i < Attempts)
            {
                Thread.Sleep(50);
            }
        }
    }

    [Fact]
    public void Text_RoundTripsThroughRealClipboard() =>
        RoundTrip(() =>
        {
            var value = "Clipboard round-trip " + Guid.NewGuid();

            Clipboard.Text = value;

            Assert.Equal(value, Clipboard.Text);
        });

    [Theory]
    [InlineData("some text")]
    [InlineData("")]
    public void TryGetText_ReadsTheText(string value) =>
        RoundTrip(() =>
        {
            Assert.True(Clipboard.TrySetText(value));

            Assert.True(Clipboard.TryGetText(out var text));
            Assert.Equal(value, text);
        });

    [Fact]
    public void TryGetText_OfAClipboardWithoutText_SucceedsWithNull() =>
        RoundTrip(() =>
        {
            Assert.True(Clipboard.SetFiles(@"C:\temp\clipboard-test-a.txt"));

            Assert.True(Clipboard.TryGetText(out var text));
            Assert.Null(text);
        });

    [Fact]
    public void SequenceNumber_ChangesWithAWrite_NotWithARead() =>
        RoundTrip(() =>
        {
            Assert.True(Clipboard.TrySetText("first " + Guid.NewGuid()));
            var written = Clipboard.SequenceNumber;

            Assert.True(Clipboard.TryGetText(out _));
            Assert.Equal(written, Clipboard.SequenceNumber);

            Assert.True(Clipboard.TrySetText("second " + Guid.NewGuid()));
            Assert.NotEqual(written, Clipboard.SequenceNumber);
        });

    [Fact]
    public void Clear_ReturnsTrue_AndEmptiesRealClipboard() =>
        RoundTrip(() =>
        {
            Clipboard.Text = "content before clear " + Guid.NewGuid();
            Assert.True(Clipboard.ContainsText());

            Assert.True(Clipboard.Clear());

            Assert.False(Clipboard.ContainsText());
        });

    [Fact]
    public void SetHtml_ReturnsTrue_AndRoundTripsThroughRealClipboard() =>
        RoundTrip(() =>
        {
            var fragment = $"<p>{Guid.NewGuid()}</p>";

            Assert.True(Clipboard.SetHtml(fragment));

            var html = Clipboard.GetHtml();
            Assert.NotNull(html);
            Assert.Contains(fragment, html);
        });

    [Fact]
    public void SetImageBytes_ReturnsTrue_AndRoundTripsThroughRealClipboard() =>
        RoundTrip(() =>
        {
            // SetImageBytes/GetImageBytes copy raw bytes verbatim under CF_DIB without validating
            // the bitmap structure, so any non-empty buffer round-trips.
            byte[] dib = [1, 2, 3, 4, 5, 6, 7, 8];

            Assert.True(Clipboard.SetImageBytes(dib));

            var roundTripped = Clipboard.GetImageBytes();
            Assert.Equal(dib, roundTripped);
        });

    [Fact]
    public void SetFiles_ReturnsTrue_AndRoundTripsThroughRealClipboard() =>
        RoundTrip(() =>
        {
            string[] paths = [@"C:\temp\clipboard-test-a.txt", @"C:\temp\clipboard-test-b.txt"];

            Assert.True(Clipboard.SetFiles(paths));

            var roundTripped = Clipboard.GetFiles();
            Assert.Equal(paths, roundTripped);
        });

    [Fact]
    public void SetFiles_WithNoPaths_ReturnsFalse()
    {
        // An empty path list is rejected before any clipboard call is made (nothing to prepare),
        // so this assertion would hold even outside the "RealClipboard" collection.
        Assert.False(Clipboard.SetFiles());
    }

    private const string PrivateFormatName = "Darkraise.Tests.ClipboardPrivateData";

    [Fact]
    public void SetTextAndData_ReturnsTrue_AndRoundTripsTheTextAndThePrivateFormatTogether() =>
        RoundTrip(() =>
        {
            var format = Clipboard.RegisterFormat(PrivateFormatName);
            var text = "text and data " + Guid.NewGuid();
            byte[] data = [1, 2, 3, 250, 0, 7, 255];

            Assert.True(Clipboard.SetTextAndData(text, format, data));

            Assert.Equal(text, Clipboard.Text);
            Assert.True(Clipboard.HasFormat(format));
            Assert.Equal(data, Clipboard.GetData(format));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SetTextAndData_WithAnEmptyPayloadOrNoFormat_ReturnsFalse_AndLeavesTheClipboardAsItWas(bool noFormat) =>
        RoundTrip(() =>
        {
            var kept = "kept " + Guid.NewGuid();
            Clipboard.Text = kept;
            var format = noFormat ? 0u : Clipboard.RegisterFormat(PrivateFormatName);
            var data = noFormat ? new byte[] { 1, 2, 3 } : Array.Empty<byte>();

            Assert.False(Clipboard.SetTextAndData("replacement", format, data));

            Assert.Equal(kept, Clipboard.Text);
        });

    [Fact]
    public void GetData_ForAFormatTheClipboardLacks_ReturnsNull() =>
        RoundTrip(() =>
        {
            var format = Clipboard.RegisterFormat(PrivateFormatName);
            Assert.True(Clipboard.SetTextAndData("with data", format, [9]));
            Assert.NotNull(Clipboard.GetData(format));

            Clipboard.Text = "plain " + Guid.NewGuid();

            Assert.False(Clipboard.HasFormat(format));
            Assert.Null(Clipboard.GetData(format));
        });

    [Theory]
    [InlineData(15)]
    [InlineData(150)]
    public void SetText_UnderTransientContention_RetriesAndSucceeds(int holdMs)
    {
        // Another clipboard user holds the lock for a moment, then releases it; the write must wait it out.
        using var contender = new Contender(holdMs);
        bool openedWhileHeld = RawOpenClipboard(0);
        if (openedWhileHeld)
            RawCloseClipboard();
        contender.Release();
        Assert.False(openedWhileHeld, "the contender's hold did not exclude this thread");

        var value = "contended write " + Guid.NewGuid();
        Clipboard.Text = value;

        Assert.True(contender.Join(), "contender thread never released the clipboard");
        Assert.Equal(value, Clipboard.Text);
    }

    [Fact]
    public void TryGetText_WhileTheClipboardStaysLocked_FailsInsteadOfReadingAsNoText()
    {
        using var contender = new Contender(holdMs: 0);

        var read = Clipboard.TryGetText(out var text);

        Assert.False(read);
        Assert.Null(text);
        Assert.Equal("", Clipboard.Text);
    }

    /// <summary>
    /// Another clipboard user: holds the clipboard open on a thread of its own until <see cref="Release"/>, then
    /// <c>holdMs</c> longer. It opens it with a message-only window (owner-approved exception to the no-HWND rule):
    /// OpenClipboard(NULL) excludes nothing inside one process, so a NULL-owner contender never contended and its close
    /// could land in the middle of a write.
    /// </summary>
    private sealed class Contender : IDisposable
    {
        private readonly ManualResetEventSlim _ready = new(false);
        private readonly ManualResetEventSlim _release = new(false);
        private readonly Thread _thread;
        private string _holder = "nobody seen";

        public Contender(int holdMs)
        {
            _thread = new Thread(() => Hold(holdMs));
            _thread.Start();
            Assert.True(
                _ready.Wait(TimeSpan.FromSeconds(5)),
                $"contender thread never acquired the clipboard (held by {_holder})"
            );
        }

        public void Release() => _release.Set();

        public bool Join() => _thread.Join(TimeSpan.FromSeconds(2));

        public void Dispose()
        {
            Release();
            // A thread that is still running may touch the events, so they are disposed only after the join.
            if (!Join())
                return;
            _ready.Dispose();
            _release.Dispose();
        }

        private void Hold(int holdMs)
        {
            nint window = CreateWindowExW(0, "Static", null, 0, 0, 0, 0, 0, HwndMessage, 0, 0, 0);
            if (window == 0)
            {
                _holder = $"no message-only window (error {Marshal.GetLastPInvokeError()})";
                return;
            }
            try
            {
                // Another clipboard user can hold the clipboard for a moment; wait for it as a contending process
                // would, then hold it ourselves.
                long deadline = Environment.TickCount64 + 2000;
                while (!RawOpenClipboard(window))
                {
                    if (Environment.TickCount64 > deadline)
                    {
                        _holder = DescribeClipboardHolder();
                        return;
                    }
                    Thread.Sleep(5);
                }
                _ready.Set();
                _release.Wait(TimeSpan.FromSeconds(5));
                Thread.Sleep(holdMs);
                RawCloseClipboard();
            }
            finally
            {
                DestroyWindow(window);
            }
        }
    }

    [Fact]
    public void ProcessNameOrExited_ForAProcessThatExitedAfterItWasOpened_ReturnsExited()
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("ping", "-n 30 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        using var child = System.Diagnostics.Process.Start(startInfo)!;
        try
        {
            using var opened = System.Diagnostics.Process.GetProcessById(child.Id);
            child.Kill();
            child.WaitForExit();

            Assert.Equal("exited", ProcessNameOrExited(opened));
        }
        finally
        {
            if (!child.HasExited)
                child.Kill();
        }
    }

    private static readonly nint HwndMessage = -3;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string? lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam
    );

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll", EntryPoint = "OpenClipboard", SetLastError = true)]
    private static extern bool RawOpenClipboard(nint hWndNewOwner);

    [DllImport("user32.dll", EntryPoint = "CloseClipboard", SetLastError = true)]
    private static extern bool RawCloseClipboard();

    [DllImport("user32.dll")]
    private static extern nint GetOpenClipboardWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    private static string DescribeClipboardHolder()
    {
        nint window = GetOpenClipboardWindow();
        if (window == 0)
            return "an owner with no window (OpenClipboard(NULL)), process unknown";
        _ = GetWindowThreadProcessId(window, out uint pid);
        string name = DescribeProcess((int)pid);
        return pid == (uint)Environment.ProcessId ? $"this test process ({name}, {pid})" : $"{name} ({pid})";
    }

    private static string DescribeProcess(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return ProcessNameOrExited(process);
        }
        catch (ArgumentException)
        {
            return "exited";
        }
    }

    private static string ProcessNameOrExited(System.Diagnostics.Process process)
    {
        try
        {
            return process.ProcessName;
        }
        catch (InvalidOperationException)
        {
            return "exited";
        }
    }
}
