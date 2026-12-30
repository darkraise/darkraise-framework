using System.Text;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Input;

// The recorder takes the keys and the test puts the text on the real clipboard, as the application that got them would:
// with a window of its own and not through Clipboard, whose writes call off a pending restore.
[Collection("InputSink")]
public sealed class ClipboardCopyTests : IDisposable
{
    readonly RecordingInputSink _sink = new();
    readonly PumpedTestWindow _application = new(nameof(ClipboardCopyTests));
    readonly string _kept = "kept " + Guid.NewGuid();
    Thread? _writer;

    public ClipboardCopyTests()
    {
        Assert.True(Clipboard.TrySetText(_kept));
        _sink.AfterEvent = _ =>
        {
            if (_sink.Events[^1] == "Control up")
                Interlocked.Exchange(ref _onKeys, null)?.Invoke();
        };
    }

    Action? _onKeys;

    public void Dispose()
    {
        _writer?.Join();
        _application.Dispose();
        _sink.Dispose();
    }

    /// <summary>Runs <paramref name="write"/> on another thread, this long after the next copy or paste keys.</summary>
    void AfterTheKeys(int milliseconds, Action write) =>
        _onKeys = () =>
        {
            _writer = new Thread(() =>
            {
                Thread.Sleep(milliseconds);
                write();
            });
            _writer.Start();
        };

    string CopyOf(string text, int milliseconds = 0)
    {
        AfterTheKeys(milliseconds, () => TheApplicationWrites(text));
        return Clipboard.Copy();
    }

    /// <summary>Opens the clipboard on this thread, which must close it, and keeps every other user out.</summary>
    bool TheApplicationOpensTheClipboard() =>
        SpinWait.SpinUntil(() => NativeMethods.OpenClipboard(_application.Handle), TimeSpan.FromSeconds(5));

    void TheApplicationWrites(string text)
    {
        if (!TheApplicationOpensTheClipboard())
            return;
        NativeMethods.EmptyClipboard();
        NativeMethods.SetClipboardData(
            NativeConstants.CF_UNICODETEXT,
            ClipboardOwnerTests.Block(Encoding.Unicode.GetBytes(text + '\0'))
        );
        NativeMethods.CloseClipboard();
    }

    /// <summary>Waits for the restore of a copy or paste that has just ended.</summary>
    internal static void AssertComesBack(string text)
    {
        string? found = null;
        SpinWait.SpinUntil(() => (found = Clipboard.Text) == text, TimeSpan.FromSeconds(5));
        Assert.Equal(text, found);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copy_WaitsForTextThatArrivesAfterTheKeys(bool restore)
    {
        AutomationSettings.Keyboard.RestoreClipboard = restore;

        Assert.Equal("copied", CopyOf("copied", 150));

        Assert.Equal(["Control down", "C down", "C up", "Control up"], _sink.Events);
        if (restore)
            AssertComesBack(_kept);
    }

    // An application empties the clipboard before it writes, and that is a change of its own.
    [Fact]
    public void Copy_WaitsForTheText_NotOnlyForTheClipboardToChange()
    {
        AfterTheKeys(
            0,
            () =>
            {
                Clipboard.Clear();
                Thread.Sleep(100);
                TheApplicationWrites("copied");
            }
        );

        Assert.Equal("copied", Clipboard.Copy());
    }

    // The restore that the call before left pending changes the clipboard too, 200 ms after it.
    [Theory]
    [InlineData("copy")]
    [InlineData("paste")]
    public void ACopyOfNothing_SoonAfterAnotherCall_AnswersNothing_AndTheFirstTextComesBack(string before)
    {
        if (before == "copy")
            Assert.Equal("cell 1", CopyOf("cell 1"));
        else
            Clipboard.Paste("typed");

        Assert.Equal("", Clipboard.Copy());

        AssertComesBack(_kept);
    }

    [Fact]
    public void ACopyThatIsSlow_SoonAfterAnother_GetsItsOwnText()
    {
        Assert.Equal("cell 1", CopyOf("cell 1"));

        Assert.Equal("cell 2", CopyOf("cell 2", 300));

        AssertComesBack(_kept);
    }

    [Fact]
    public void APasteSoonAfterACopy_StaysOnTheClipboardForItsKeys_AndTheFirstTextComesBack()
    {
        Assert.Equal("cell 1", CopyOf("cell 1"));
        string? pasted = null;
        // Past the time of the first restore, while the paste still holds its keys.
        _onKeys = () =>
        {
            Thread.Sleep(300);
            pasted = Clipboard.Text;
        };

        Clipboard.Paste("typed");

        Assert.Equal("typed", pasted);
        AssertComesBack(_kept);
    }

    [Theory]
    [InlineData("copy")]
    [InlineData("paste")]
    public void ACallWithTheRestoreOff_SoonAfterACopy_StillBringsTheFirstTextBack(string second)
    {
        Assert.Equal("cell 1", CopyOf("cell 1"));
        AutomationSettings.Keyboard.RestoreClipboard = false;

        if (second == "copy")
            Assert.Equal("cell 2", CopyOf("cell 2"));
        else
            Clipboard.Paste("typed");

        AssertComesBack(_kept);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyWhileAnotherProgramHoldsTheClipboard_NeitherAnswersNorWipesTheOldText(bool restore)
    {
        AutomationSettings.Keyboard.RestoreClipboard = restore;
        Assert.True(TheApplicationOpensTheClipboard());
        _onKeys = () => NativeMethods.CloseClipboard();

        Assert.Equal("", Clipboard.Copy());

        Thread.Sleep(400);
        Assert.Equal(_kept, Clipboard.Text);
    }

    [Fact]
    public void APasteThatCannotWrite_LeavesTheRestoreOfTheCopyBefore()
    {
        Assert.Equal("cell 1", CopyOf("cell 1"));
        _sink.Events.Clear();
        Assert.True(TheApplicationOpensTheClipboard());
        try
        {
            Clipboard.Paste("typed");
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }

        Assert.Empty(_sink.Events);
        AssertComesBack(_kept);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("html")]
    [InlineData("nothing")]
    public void WhatTheCallerPutsThereAfterACopy_IsNotReplacedByTheRestore(string kind)
    {
        Assert.Equal("cell 1", CopyOf("cell 1"));

        Assert.True(
            kind switch
            {
                "text" => Clipboard.TrySetText("mine"),
                "html" => Clipboard.SetHtml("<p>mine</p>"),
                _ => Clipboard.Clear(),
            }
        );
        Thread.Sleep(400);

        // Not the sequence number: another program may write in between.
        Assert.NotEqual(_kept, Clipboard.Text);
    }
}
