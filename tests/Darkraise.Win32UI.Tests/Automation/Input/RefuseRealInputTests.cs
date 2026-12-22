using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Input;

[Collection("InputSink")]
public sealed class RefuseRealInputTests : IDisposable
{
    const string Refusal = "no real input";

    readonly RecordingInputSink _sink = new();
    readonly string? _previousRefusal = AutomationSettings.RealInputRefusal;

    public void Dispose()
    {
        AutomationSettings.RealInputRefusal = _previousRefusal;
        _sink.Dispose();
    }

    [Fact]
    public void Refused_MouseAndKeyboardThrowAndRecordNothing()
    {
        AutomationSettings.RefuseRealInput(Refusal);

        AssertRefused(() => Mouse.Click(1, 1));
        AssertRefused(() => Mouse.Move(new AutoPoint(1, 1)));
        AssertRefused(() => Mouse.Drag(new AutoPoint(1, 1), new AutoPoint(2, 2)));
        AssertRefused(() => Mouse.Wheel(1));
        AssertRefused(() => Keyboard.SendKeys("a"));

        foreach (var method in Enum.GetValues<TextSendMethod>())
        {
            AutomationSettings.Keyboard.TextSendMethod = method;
            var clipboardBefore = NativeMethods.GetClipboardSequenceNumber();

            AssertRefused(() => Keyboard.SendText("a"));

            if (method == TextSendMethod.Paste)
                Assert.Equal(clipboardBefore, NativeMethods.GetClipboardSequenceNumber());
        }

        Assert.Empty(_sink.Events);
    }

    [Fact]
    public void Refused_CopyAndPasteLeaveTheClipboardAlone()
    {
        AutomationSettings.RefuseRealInput(Refusal);
        var clipboardBefore = NativeMethods.GetClipboardSequenceNumber();

        AssertRefused(() => Clipboard.Copy());
        AssertRefused(() => Clipboard.Paste("a"));

        Assert.Equal(clipboardBefore, NativeMethods.GetClipboardSequenceNumber());
        Assert.Empty(_sink.Events);
    }

    [Fact]
    public void Refused_ActivationThrowsAndForegroundStays()
    {
        var window = new PumpedTestWindow(nameof(Refused_ActivationThrowsAndForegroundStays));
        var handle = new WindowHandle(window.Handle);
        window.Dispose();
        AutomationSettings.RefuseRealInput(Refusal);
        var foregroundBefore = NativeMethods.GetForegroundWindow();

        AssertRefused(() => handle.Activate());
        AssertRefused(() => handle.Activate(TestContext.Current.CancellationToken));
        AssertRefused(() => handle.SetForeground());

        Assert.Equal(foregroundBefore, NativeMethods.GetForegroundWindow());
    }

    [Fact]
    public void NotRefused_InputReachesTheSink()
    {
        AutomationSettings.RealInputRefusal = null;

        Keyboard.SendKeys("a");

        Assert.NotEmpty(_sink.Events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void RefuseRealInput_WithoutAMessage_Throws(string? message) =>
        Assert.ThrowsAny<ArgumentException>(() => AutomationSettings.RefuseRealInput(message!));

    static void AssertRefused(Action action)
    {
        var refused = Assert.Throws<InvalidOperationException>(action);
        Assert.Equal(Refusal, refused.Message);
    }
}
