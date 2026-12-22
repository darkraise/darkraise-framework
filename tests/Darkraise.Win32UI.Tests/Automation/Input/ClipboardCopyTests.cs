using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;

namespace Darkraise.Win32UI.Tests.Automation.Input;

// The recorder takes the keys and the test puts the text on the real clipboard, as the application that got them would.
[Collection("InputSink")]
public sealed class ClipboardCopyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copy_WaitsForTextThatArrivesAfterTheKeys(bool restore)
    {
        using var sink = new RecordingInputSink();
        AutomationSettings.Keyboard.RestoreClipboard = restore;
        var kept = "kept " + Guid.NewGuid();
        var copied = "copied " + Guid.NewGuid();
        Assert.True(Clipboard.TrySetText(kept));
        var application = new Thread(() =>
        {
            Thread.Sleep(150);
            Clipboard.TrySetText(copied);
        });
        sink.AfterEvent = _ =>
        {
            if (sink.Events[^1] == "Control up")
                application.Start();
        };

        var result = Clipboard.Copy();
        application.Join();

        Assert.Equal(["Control down", "C down", "C up", "Control up"], sink.Events);
        Assert.Equal(copied, result);
        if (restore)
            Assert.True(SpinWait.SpinUntil(() => Clipboard.Text == kept, TimeSpan.FromSeconds(5)), "the text did not come back");
    }
}
