using System.Text;
using Darkraise.Remote.WindowsSample;
using Darkraise.Tests.Remote.Sample;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Remote;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Tests.Remote.Sample;

// serial of darkraise-remote-windows-sample, with a driver in memory.
public sealed class SerialSessionTests
{
    private const int Limit = 30_000;
    private const string EndKey = "\u001D";

    // The ports are those of the computer that the test runs on.
    [Fact(Timeout = Limit)]
    public async Task The_ports_of_the_computer_are_listed()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        IReadOnlyList<string> names = SerialTerminal.GetPortNames();
        var terminal = new ScriptedTerminal(isInteractive: false);

        Assert.Equal(0, await WindowsSample.RunAsync(terminal, ["serial"], token));

        Assert.Equal(string.Concat(names.Select(static name => name + "\n")), terminal.Output);
        Assert.Equal(names.Count == 0, terminal.Shown.Contains("no serial port", StringComparison.Ordinal));
    }

    // Ctrl+C and the arrow keys are the device's. What stands behind the key that ends the session is nobody's.
    [Fact(Timeout = Limit)]
    public async Task A_session_passes_both_ways_until_its_key()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var device = new FakeSerialDevice();
        SerialTerminal.OpenDeviceForTest.Value = _ => device;
        ScriptedTerminal terminal = new ScriptedTerminal()
            .When("COM3 is open. Ctrl+] ends the session.", () => device.Receive("login: "u8.ToArray()))
            .When("login: ", "me\u0003\u001B[A" + EndKey + "rest");

        int code = await WindowsSample.RunAsync(terminal, ["serial", "COM3"], token);

        Assert.True(code == 0, terminal.Shown);
        Assert.Equal("login: ", terminal.Output);
        Assert.Equal("me\u0003\u001B[A", Encoding.ASCII.GetString(device.Sent));
        Assert.Contains("The session is over.", terminal.Shown);
        Assert.False(terminal.IsRaw);
        Assert.Contains("close", device.Calls);
    }

    [Theory(Timeout = Limit)]
    [InlineData(2, "there is no such port")]
    [InlineData(5, "it is open already")]
    public async Task A_port_that_is_missing_or_busy_has_its_words_and_255(int error, string words)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var none = new SafeFileHandle(-1, ownsHandle: true);
        var calls = new FakeSerialCalls(none) { FailingCall = nameof(NativeMethods.CreateFileW), Error = error };
        SerialTerminal.OpenDeviceForTest.Value = wanted => SerialDevice.Open(wanted, calls);
        var terminal = new ScriptedTerminal();

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, ["serial", "COM3"], token));

        Assert.Contains("The serial port COM3 could not be opened", terminal.Shown);
        Assert.Contains(words, terminal.Shown);
        Assert.Equal(0, terminal.Reads);
    }

    // The port that opens after all is closed again.
    [Theory(Timeout = Limit)]
    [InlineData(false, "COM3 did not open within 0.1 seconds.")]
    [InlineData(true, "cancelled")]
    public async Task A_port_that_is_slow_to_open_is_not_waited_for(bool isCancelled, string words)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var device = new FakeSerialDevice();
        using var letGo = new ManualResetEventSlim();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        SerialTerminal.OpenDeviceForTest.Value = _ =>
        {
            if (isCancelled)
            {
                cancel.Cancel();
            }

            letGo.Wait(SerialTestPort.Limit);
            return device;
        };
        var terminal = new ScriptedTerminal();
        var session = new SerialSession("COM3", terminal)
        {
            OpenLimit = isCancelled ? SerialTestPort.Limit : TimeSpan.FromSeconds(0.1),
        };

        Assert.Equal(255, await session.RunAsync(cancel.Token));

        Assert.Contains(words, terminal.Shown);
        Assert.Empty(device.Calls);
        letGo.Set();
        await SerialTestPort.EventuallyAsync(() => device.Calls.Contains("close"));
    }

    [Fact(Timeout = Limit)]
    public async Task A_port_that_is_lost_ends_the_session_with_its_words()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var device = new FakeSerialDevice();
        SerialTerminal.OpenDeviceForTest.Value = _ => device;
        ScriptedTerminal terminal = new ScriptedTerminal().When("is open", () => device.FailRead(new IOException("gone")));

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, ["serial", "COM3"], token));

        Assert.Contains("The serial port COM3 was lost", terminal.Shown);
        Assert.DoesNotContain("over", terminal.Shown);
        Assert.False(terminal.IsRaw);
    }

    [Theory(Timeout = Limit)]
    [InlineData("COM3", false, "nobody could end a session")]
    [InlineData("C\u202EOM3", true, "PortName is C")]
    public async Task What_cannot_be_a_session_opens_nothing(string port, bool isInteractive, string words)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        SerialTerminal.OpenDeviceForTest.Value = static _ => throw new InvalidOperationException("A port was opened.");
        var terminal = new ScriptedTerminal(isInteractive);

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, ["serial", port], token));

        Assert.Contains(words, terminal.Shown);
        Assert.DoesNotContain("\u202E", terminal.Shown, StringComparison.Ordinal);
    }
}
