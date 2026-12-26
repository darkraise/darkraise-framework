using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Input;

[Collection("InputSink")]
public sealed class RefusingInputSinkTests
{
    [Fact]
    public void AnOrdinaryRun_StartsWithTheRefusingSink() =>
        Assert.Equal(!RealInputFactAttribute.Allowed, InputSink.Current is RefusingInputSink);

    [Fact]
    public void RealInput_FailsTheTestThatSendsIt()
    {
        var sink = new RefusingInputSink();

        var sent = Assert.Throws<InvalidOperationException>(() => sink.SendInput([new INPUT()]));
        var moved = Assert.Throws<InvalidOperationException>(() => sink.SetCursorPos(10, 20));

        Assert.Equal(RefusingInputSink.Message, sent.Message);
        Assert.Equal(RefusingInputSink.Message, moved.Message);
    }
}
