using System.ComponentModel;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class SerialTerminalLogTests
{
    private const uint QueueOverflow = 0x0001;
    private const uint Overrun = 0x0002;
    private const uint ParityError = 0x0004;

    private static readonly TimeSpan Length = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task The_log_tells_what_was_done_to_the_port_and_never_its_data()
    {
        await using var port = new SerialTestPort(options =>
        {
            options.BaudRate = 115200;
            options.FlowControl = SerialFlowControl.XonXoff;
        });

        port.Device.Receive([.. "a secret"u8]);
        byte[] received = new byte[16];
        await port.Terminal.ReadAsync(received).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.WriteAsync("a password"u8.ToArray()).AsTask().WaitAsync(SerialTestPort.Limit);
        Task<bool> breaking = port.Terminal.SendBreakAsync(Length).AsTask();
        await port.Clock.PassAsync(Length);
        await breaking.WaitAsync(SerialTestPort.Limit);
        await port.Terminal.SetDtrAsync(false).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.SetRtsAsync(true).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.Equal(
            new[]
            {
                "Information: The serial port COM3 is open (115200 baud, 8N1, XON/XOFF flow control).",
                "Debug: The serial port COM3 sent a break of 250 ms.",
                "Debug: The serial port COM3 has turned DTR off.",
                "Debug: The serial port COM3 has turned RTS on.",
                "Information: The serial port COM3 is closed.",
            },
            port.Log.Lines.ToArray()
        );
    }

    [Fact]
    public async Task A_break_that_the_end_cuts_short_says_so()
    {
        await using var port = new SerialTestPort();
        Task breaking = port.Terminal.SendBreakAsync(Length).AsTask();
        await port.CalledAsync("break on");

        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => breaking.WaitAsync(SerialTestPort.Limit));
        Assert.Contains("Debug: The serial port COM3 sent a break of 250 ms, cut short.", port.Log.Lines);
    }

    [Fact]
    public async Task The_end_is_logged_after_it_has_happened_with_its_cause()
    {
        await using var port = new SerialTestPort();
        bool? hasEnded = null;
        port.Log.OnWritten = line =>
        {
            if (line.Contains("is closed", StringComparison.Ordinal))
            {
                hasEnded = port.Terminal.Completion.IsCompleted;
            }
        };

        await port.LoseAsync(31);
        await SerialTestPort.EventuallyAsync(() => port.Log.Lines.Count == 2);

        Assert.True(hasEnded);
        Assert.Equal("Information: The serial port COM3 is closed, for it was lost (Windows error 31).", port.Log.Lines[1]);
    }

    [Theory]
    [InlineData(QueueOverflow)]
    [InlineData(Overrun)]
    [InlineData(QueueOverflow | Overrun | ParityError)]
    public async Task Lost_bytes_are_warned_of_once_until_a_probe_is_clean(uint errors)
    {
        await using var port = new SerialTestPort();
        const string Warning = "Warning: The serial port COM3 lost received bytes before they were read.";

        await ProbeAsync(port, ParityError);
        Assert.DoesNotContain(Warning, port.Log.Lines);
        await ProbeAsync(port, errors);
        await ProbeAsync(port, errors);
        await ProbeAsync(port, errors);
        await SerialTestPort.EventuallyAsync(() => port.Log.Lines.Contains(Warning));
        await ProbeAsync(port, 0);
        Assert.Equal(1, port.Log.Lines.Count(line => line == Warning));

        await ProbeAsync(port, errors);
        await SerialTestPort.EventuallyAsync(() => port.Log.Lines.Count(line => line == Warning) == 2);
    }

    // An application's logger may be out of disk, and is asked from every task of the terminal.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_logger_that_throws_ends_nothing(bool whenAsked)
    {
        await using var port = new SerialTestPort(options =>
        {
            var log = (SerialTestLogger)options.Logger!;
            log.ThrowsWhenAsked = whenAsked;
            log.ThrowsWhenWritten = !whenAsked;
        });

        Task<bool> breaking = port.Terminal.SendBreakAsync(Length).AsTask();
        await port.Clock.PassAsync(Length);
        Assert.True(await breaking.WaitAsync(SerialTestPort.Limit));
        await port.Terminal.SetDtrAsync(true).AsTask().WaitAsync(SerialTestPort.Limit);
        await ProbeAsync(port, Overrun);
        await port.Terminal.WriteAsync(new byte[] { 1 }).AsTask().WaitAsync(SerialTestPort.Limit);
        port.Device.BreakError = 1;
        Assert.False(await port.Terminal.SendBreakAsync(Length).AsTask().WaitAsync(SerialTestPort.Limit));
        Assert.False(port.Terminal.Completion.IsCompleted);

        await port.LoseAsync(31);

        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() => port.Terminal.Completion);
        Assert.IsType<Win32Exception>(loss.InnerException);
        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);
        Assert.Empty(port.Log.Lines);
    }

    [Fact]
    public async Task Without_a_logger_a_terminal_works_the_same()
    {
        await using var port = new SerialTestPort(options => options.Logger = null);

        await port.Terminal.SetDtrAsync(true).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.True(port.Terminal.Completion.IsCompletedSuccessfully);
    }

    // The probe of a clock that is advanced has ended when the next one comes, for one loop makes them all.
    private static async Task ProbeAsync(SerialTestPort port, uint errors)
    {
        int probes = port.Device.Probes;
        port.Device.LineErrors = errors;
        port.Clock.Advance(SerialTestPort.ProbeInterval);
        await SerialTestPort.EventuallyAsync(() => port.Device.Probes == probes + 1);
    }
}
