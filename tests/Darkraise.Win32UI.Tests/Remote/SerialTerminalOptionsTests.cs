using System.ComponentModel;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// How a terminal is opened: its options, and the port that comes from them. No test here opens a port of the computer.
public sealed class SerialTerminalOptionsTests
{
    // Should a test reach Windows by a mistake, it finds no port of this name.
    private const string NoPort = "darkraise-no-port";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public static TheoryData<string, string> WrongValues =>
        new()
        {
            { "no name", "PortName is null; it must be 1 to 64 letters, digits, '_', '-' or '#', such as COM3." },
            { "empty name", "PortName is empty; it must be 1 to 64 letters, digits, '_', '-' or '#', such as COM3." },
            { "path", @"PortName is \\\\host\\pipe\\x; it must be 1 to 64 letters, digits, '_', '-' or '#', such as COM3." },
            { "line break", @"PortName is COM3\n; it must be 1 to 64 letters, digits, '_', '-' or '#', such as COM3." },
            { "no speed", "BaudRate is 0; it must be at least 1." },
            { "negative speed", "BaudRate is -9600; it must be at least 1." },
            { "few bits", "DataBits is 4; it must be from 5 to 8." },
            { "many bits", "DataBits is 9; it must be from 5 to 8." },
            { "parity", "Parity is 5; it must be None, Odd, Even, Mark or Space." },
            { "stop bits", "StopBits is -1; it must be One, OnePointFive or Two." },
            { "flow control", "FlowControl is 4; it must be None, RtsCts, XonXoff or DsrDtr." },
        };

    [Fact]
    public void The_defaults_are_those_of_most_devices()
    {
        var options = new SerialTerminalOptions("COM3");

        Assert.Equal("COM3", options.PortName);
        Assert.Equal(9600, options.BaudRate);
        Assert.Equal(8, options.DataBits);
        Assert.Equal(SerialParity.None, options.Parity);
        Assert.Equal(SerialStopBits.One, options.StopBits);
        Assert.Equal(SerialFlowControl.None, options.FlowControl);
        Assert.True(options.DtrActive);
        Assert.True(options.RtsActive);
        Assert.Null(options.Logger);
    }

    [Fact]
    public void Options_for_no_port_are_refused_where_they_are_made() =>
        Assert.Equal("portName", Assert.Throws<ArgumentNullException>(() => new SerialTerminalOptions(null!)).ParamName);

    [Theory]
    [InlineData(SerialParity.None, SerialStopBits.One, SerialFlowControl.None, "9600 baud, 8N1, no flow control")]
    [InlineData(
        SerialParity.Odd,
        SerialStopBits.OnePointFive,
        SerialFlowControl.RtsCts,
        "9600 baud, 8O1.5, RTS/CTS flow control"
    )]
    [InlineData(SerialParity.Even, SerialStopBits.Two, SerialFlowControl.XonXoff, "9600 baud, 8E2, XON/XOFF flow control")]
    [InlineData(SerialParity.Mark, SerialStopBits.One, SerialFlowControl.DsrDtr, "9600 baud, 8M1, DTR/DSR flow control")]
    [InlineData(SerialParity.Space, SerialStopBits.One, SerialFlowControl.None, "9600 baud, 8S1, no flow control")]
    public void The_settings_are_described_as_users_know_them(
        SerialParity parity,
        SerialStopBits stopBits,
        SerialFlowControl flowControl,
        string expected
    )
    {
        var options = new SerialTerminalOptions("COM3")
        {
            Parity = parity,
            StopBits = stopBits,
            FlowControl = flowControl,
        };

        Assert.Equal(expected, options.Describe());
    }

    [Theory]
    [MemberData(nameof(WrongValues))]
    public async Task A_wrong_value_is_refused_before_anything_is_opened(string which, string message)
    {
        bool isOpened = false;
        SerialTerminal.OpenDeviceForTest.Value = _ =>
        {
            isOpened = true;
            return new FakeSerialDevice();
        };

        ArgumentException refusal = await Assert.ThrowsAsync<ArgumentException>(() => SerialTerminal.OpenAsync(Wrong(which)));

        Assert.Equal(message, refusal.Message);
        Assert.False(isOpened);
    }

    [Fact]
    public async Task Without_options_nothing_is_opened() =>
        Assert.Equal(
            "options",
            (await Assert.ThrowsAsync<ArgumentNullException>(() => SerialTerminal.OpenAsync(null!))).ParamName
        );

    [Fact]
    public async Task An_open_gives_a_terminal_of_the_port()
    {
        var device = new FakeSerialDevice();
        SerialTerminalOptions? opened = null;
        SerialTerminal.OpenDeviceForTest.Value = options =>
        {
            opened = options;
            return device;
        };
        var given = new SerialTerminalOptions(NoPort) { BaudRate = 115200, FlowControl = SerialFlowControl.RtsCts };

        SerialTerminal terminal = await SerialTerminal.OpenAsync(given).WaitAsync(Limit);
        try
        {
            Assert.Equal(NoPort, terminal.PortName);
            Assert.NotSame(given, opened);
            Assert.Equal(115200, opened!.BaudRate);
            Assert.Equal(SerialFlowControl.RtsCts, opened.FlowControl);

            device.Receive(1, 2, 3);
            byte[] received = new byte[8];
            Assert.Equal(3, await terminal.ReadAsync(received).AsTask().WaitAsync(Limit));
            Assert.Equal(new byte[] { 1, 2, 3 }, received[..3]);
        }
        finally
        {
            device.LetGo();
            await terminal.DisposeAsync().AsTask().WaitAsync(Limit);
        }
    }

    // A Bluetooth port takes seconds, and the caller may be the thread of a window.
    [Fact]
    public async Task The_caller_does_not_wait_for_the_driver_and_a_later_change_of_the_options_has_no_effect()
    {
        using var letGo = new ManualResetEventSlim();
        var device = new FakeSerialDevice();
        SerialTerminalOptions? opened = null;
        SerialTerminal.OpenDeviceForTest.Value = options =>
        {
            letGo.Wait(Limit);
            opened = options;
            return device;
        };
        var given = new SerialTerminalOptions(NoPort);

        Task<SerialTerminal> opening = SerialTerminal.OpenAsync(given);
        try
        {
            Assert.False(opening.IsCompleted);
            given.PortName = "another";
            given.BaudRate = -1;
        }
        finally
        {
            letGo.Set();
        }

        await using SerialTerminal terminal = await opening.WaitAsync(Limit);
        Assert.Equal(NoPort, terminal.PortName);
        Assert.Equal(NoPort, opened!.PortName);
        Assert.Equal(9600, opened.BaudRate);
    }

    [Fact]
    public async Task A_cancelled_token_opens_nothing()
    {
        bool isOpened = false;
        SerialTerminal.OpenDeviceForTest.Value = _ =>
        {
            isOpened = true;
            return new FakeSerialDevice();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SerialTerminal.OpenAsync(new SerialTerminalOptions(NoPort), new CancellationToken(canceled: true))
        );

        Assert.False(isOpened);
    }

    [Fact]
    public async Task A_cancelled_open_returns_at_once_and_a_port_that_opens_later_is_closed()
    {
        using var letGo = new ManualResetEventSlim();
        using var cancelling = new CancellationTokenSource();
        var device = new FakeSerialDevice();
        var log = new SerialTestLogger();
        SerialTerminal.OpenDeviceForTest.Value = _ =>
        {
            letGo.Wait(Limit);
            return device;
        };

        Task opening = SerialTerminal.OpenAsync(new SerialTerminalOptions(NoPort) { Logger = log }, cancelling.Token);
        try
        {
            await cancelling.CancelAsync();
            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                opening.WaitAsync(Limit)
            );
            Assert.Equal(cancelling.Token, cancelled.CancellationToken);
            Assert.Empty(device.Calls);
        }
        finally
        {
            letGo.Set();
        }

        await SerialTestPort.EventuallyAsync(() => device.Calls.Contains("close"));
        // It was no terminal, so nothing says that one was opened.
        Assert.Empty(log.Lines);
        Assert.Equal(0, device.Reads);
    }

    // An exception that nobody looks at ends up in TaskScheduler.UnobservedTaskException, where many applications end their
    // process.
    [Fact]
    public async Task A_cancelled_open_that_fails_later_leaves_no_unobserved_exception()
    {
        var late = new RemoteConnectionException("late", isTransient: true, innerException: new Win32Exception(31));
        int seen = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, unobserved) =>
        {
            // Those of other tests come here too.
            if (unobserved.Exception.Flatten().InnerExceptions.Contains(late))
            {
                Interlocked.Increment(ref seen);
            }
        };
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            await AbandonAsync(late);
            for (int i = 0; i < 100; i++)
            {
                await Task.Yield();
            }

            // The finalizer of the task that holds the exception is what reports it.
            GC.Collect(1);
            GC.WaitForPendingFinalizers();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }

        Assert.Equal(0, seen);

        // On its own, so that nothing here still holds the task.
        static async Task AbandonAsync(Exception late)
        {
            using var letGo = new ManualResetEventSlim();
            using var isFailing = new ManualResetEventSlim();
            using var cancelling = new CancellationTokenSource();
            SerialTerminal.OpenDeviceForTest.Value = _ =>
            {
                letGo.Wait(Limit);
                isFailing.Set();
                throw late;
            };
            Task opening = SerialTerminal.OpenAsync(new SerialTerminalOptions(NoPort), cancelling.Token);
            try
            {
                await cancelling.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening.WaitAsync(Limit));
            }
            finally
            {
                letGo.Set();
            }

            Assert.True(isFailing.Wait(Limit));
        }
    }

    [Fact]
    public async Task A_port_that_cannot_be_opened_throws_what_the_driver_said()
    {
        var failure = new RemoteConnectionException("no", isTransient: true, innerException: new Win32Exception(5));
        SerialTerminal.OpenDeviceForTest.Value = _ => throw failure;

        Assert.Same(
            failure,
            await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                SerialTerminal.OpenAsync(new SerialTerminalOptions(NoPort)).WaitAsync(Limit)
            )
        );
    }

    private static SerialTerminalOptions Wrong(string which) =>
        which switch
        {
            "no name" => new SerialTerminalOptions(NoPort) { PortName = null! },
            "empty name" => new SerialTerminalOptions(""),
            "path" => new SerialTerminalOptions(@"\\host\pipe\x"),
            "line break" => new SerialTerminalOptions("COM3\n"),
            "no speed" => new SerialTerminalOptions(NoPort) { BaudRate = 0 },
            "negative speed" => new SerialTerminalOptions(NoPort) { BaudRate = -9600 },
            "few bits" => new SerialTerminalOptions(NoPort) { DataBits = 4 },
            "many bits" => new SerialTerminalOptions(NoPort) { DataBits = 9 },
            "parity" => new SerialTerminalOptions(NoPort) { Parity = (SerialParity)5 },
            "stop bits" => new SerialTerminalOptions(NoPort) { StopBits = (SerialStopBits)(-1) },
            "flow control" => new SerialTerminalOptions(NoPort) { FlowControl = (SerialFlowControl)4 },
            _ => throw new ArgumentOutOfRangeException(nameof(which)),
        };
}
