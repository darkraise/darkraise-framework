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
    /// <c>Clipboard.TryOpenClipboard</c>'s ~50 ms budget — which is what made
    /// <see cref="SetHtml_ReturnsTrue_AndRoundTripsThroughRealClipboard"/> fail perhaps one full-suite
    /// run in three while passing every time it was run alone.</para>
    /// <para>This tolerates that interference and nothing else: a genuinely broken write fails all
    /// attempts and still fails the test. The alternative — retrying inside <c>Clipboard.GetHtml</c> —
    /// would be wrong, because "no HTML on the clipboard" is a real answer that callers depend on and
    /// must not be turned into a spin.</para>
    /// </summary>
    private static void RoundTrip(Action attempt)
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

    [Fact]
    public void SetText_UnderTransientContention_RetriesAndSucceeds()
    {
        // Simulates another process briefly holding the clipboard lock: open it on a dedicated
        // thread, hold it for slightly longer than a single OpenClipboard attempt, then release.
        // This exercises the retry loop in TryOpenClipboard -- before the fix, a single contended
        // OpenClipboard failed immediately and the write silently no-opped without ever retrying.
        using var contenderReady = new ManualResetEventSlim(false);
        string holder = "nobody seen";
        var contender = new Thread(() =>
        {
            // Another clipboard user can hold the clipboard for a moment; wait for it as a contending process
            // would, then hold it ourselves.
            long deadline = Environment.TickCount64 + 2000;
            while (!RawOpenClipboard(0))
            {
                if (Environment.TickCount64 > deadline)
                {
                    holder = DescribeClipboardHolder();
                    return;
                }
                Thread.Sleep(5);
            }
            contenderReady.Set();
            Thread.Sleep(15); // well under the ~40ms retry budget (5 attempts, 10ms apart)
            RawCloseClipboard();
        });
        contender.Start();

        Assert.True(
            contenderReady.Wait(TimeSpan.FromSeconds(5)),
            $"contender thread never acquired the clipboard (held by {holder})"
        );

        var value = "contended write " + Guid.NewGuid();
        Clipboard.Text = value;

        Assert.True(contender.Join(TimeSpan.FromSeconds(2)), "contender thread never released the clipboard");
        Assert.Equal(value, Clipboard.Text);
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
