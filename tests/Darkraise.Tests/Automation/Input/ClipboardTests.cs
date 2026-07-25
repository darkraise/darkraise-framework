using System.Runtime.InteropServices;
using Darkraise.Automation.Input;

namespace Darkraise.Tests.Automation.Input;

/// <summary>
/// Exercises <see cref="Clipboard"/>'s write paths against the REAL Windows clipboard. The class has
/// no owning window and no injectable seam, so these are live round-trips rather than mocked unit
/// tests. All of them join the "RealClipboard" collection (defined once in
/// <see cref="Darkraise.Tests.Win32UI.CodeClipboardTests"/>, which disables parallelization for that
/// collection) so nothing else in the ~8,800-test suite touches the machine-global clipboard while
/// these run.
/// </summary>
[Collection("RealClipboard")]
public class ClipboardTests
{
    [Fact]
    public void Text_RoundTripsThroughRealClipboard()
    {
        var value = "Clipboard round-trip " + Guid.NewGuid();

        Clipboard.Text = value;

        Assert.Equal(value, Clipboard.Text);
    }

    [Fact]
    public void Clear_ReturnsTrue_AndEmptiesRealClipboard()
    {
        Clipboard.Text = "content before clear " + Guid.NewGuid();
        Assert.True(Clipboard.ContainsText());

        Assert.True(Clipboard.Clear());

        Assert.False(Clipboard.ContainsText());
    }

    [Fact]
    public void SetHtml_ReturnsTrue_AndRoundTripsThroughRealClipboard()
    {
        var fragment = $"<p>{Guid.NewGuid()}</p>";

        Assert.True(Clipboard.SetHtml(fragment));

        var html = Clipboard.GetHtml();
        Assert.NotNull(html);
        Assert.Contains(fragment, html);
    }

    [Fact]
    public void SetImageBytes_ReturnsTrue_AndRoundTripsThroughRealClipboard()
    {
        // SetImageBytes/GetImageBytes copy raw bytes verbatim under CF_DIB without validating
        // the bitmap structure, so any non-empty buffer round-trips.
        byte[] dib = [1, 2, 3, 4, 5, 6, 7, 8];

        Assert.True(Clipboard.SetImageBytes(dib));

        var roundTripped = Clipboard.GetImageBytes();
        Assert.Equal(dib, roundTripped);
    }

    [Fact]
    public void SetFiles_ReturnsTrue_AndRoundTripsThroughRealClipboard()
    {
        string[] paths = [@"C:\temp\clipboard-test-a.txt", @"C:\temp\clipboard-test-b.txt"];

        Assert.True(Clipboard.SetFiles(paths));

        var roundTripped = Clipboard.GetFiles();
        Assert.Equal(paths, roundTripped);
    }

    [Fact]
    public void SetFiles_WithNoPaths_ReturnsFalse()
    {
        // An empty path list is rejected before any clipboard call is made (nothing to prepare),
        // so this assertion would hold even outside the "RealClipboard" collection.
        Assert.False(Clipboard.SetFiles());
    }

    [Fact]
    public void SetText_UnderTransientContention_RetriesAndSucceeds()
    {
        // Simulates another process briefly holding the clipboard lock: open it on a dedicated
        // thread, hold it for slightly longer than a single OpenClipboard attempt, then release.
        // This exercises the retry loop in TryOpenClipboard -- before the fix, a single contended
        // OpenClipboard failed immediately and the write silently no-opped without ever retrying.
        using var contenderReady = new ManualResetEventSlim(false);
        var contender = new Thread(() =>
        {
            if (!RawOpenClipboard(0))
                return;
            contenderReady.Set();
            Thread.Sleep(15); // well under the ~40ms retry budget (5 attempts, 10ms apart)
            RawCloseClipboard();
        });
        contender.Start();

        Assert.True(contenderReady.Wait(TimeSpan.FromSeconds(2)), "contender thread never acquired the clipboard");

        var value = "contended write " + Guid.NewGuid();
        Clipboard.Text = value;

        Assert.True(contender.Join(TimeSpan.FromSeconds(2)), "contender thread never released the clipboard");
        Assert.Equal(value, Clipboard.Text);
    }

    [DllImport("user32.dll", EntryPoint = "OpenClipboard", SetLastError = true)]
    private static extern bool RawOpenClipboard(nint hWndNewOwner);

    [DllImport("user32.dll", EntryPoint = "CloseClipboard", SetLastError = true)]
    private static extern bool RawCloseClipboard();
}
