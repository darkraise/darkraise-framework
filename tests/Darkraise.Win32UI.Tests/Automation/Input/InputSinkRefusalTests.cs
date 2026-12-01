using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Input;

[Collection("InputSink")]
public sealed class InputSinkRefusalTests : IDisposable
{
    const string Refusal = "no";

    readonly RecordingInputSink _sink = new();
    readonly string? _previousRefusal = AutomationSettings.RealInputRefusal;

    public void Dispose()
    {
        AutomationSettings.RealInputRefusal = _previousRefusal;
        _sink.Dispose();
    }

    [Fact]
    public void Refusal_HoldsThroughAnOverridingSink()
    {
        AutomationSettings.RefuseRealInput(Refusal);

        var sent = Assert.Throws<InvalidOperationException>(() => InputSink.Current.SendInput([new INPUT()]));
        var moved = Assert.Throws<InvalidOperationException>(() => InputSink.Current.SetCursorPos(10, 20));

        Assert.Equal(Refusal, sent.Message);
        Assert.Equal(Refusal, moved.Message);
        Assert.Empty(_sink.Events);
    }
}
