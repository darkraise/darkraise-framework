using System.ComponentModel;
using System.IO.Pipes;
using Darkraise.Remote;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Remote;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class SerialDeviceTests
{
    // What each function for ports answers where the handle is none: ERROR_INVALID_FUNCTION.
    private const int NoPort = 1;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    // The bits of winbase.h: fBinary 0, fParity 1, fOutxCtsFlow 2, fOutxDsrFlow 3, fDtrControl 4 and 5, fOutX 8, fInX 9,
    // fRtsControl 12 and 13.
    public static TheoryData<SerialFlowControl, bool, bool, uint> Flags =>
        new()
        {
            { SerialFlowControl.None, true, true, 0x1011 },
            { SerialFlowControl.None, false, true, 0x1001 },
            { SerialFlowControl.None, true, false, 0x0011 },
            { SerialFlowControl.None, false, false, 0x0001 },
            { SerialFlowControl.RtsCts, true, true, 0x2015 },
            { SerialFlowControl.RtsCts, false, false, 0x2005 },
            { SerialFlowControl.XonXoff, true, true, 0x1311 },
            { SerialFlowControl.XonXoff, false, false, 0x0301 },
            { SerialFlowControl.DsrDtr, true, true, 0x1029 },
            { SerialFlowControl.DsrDtr, false, false, 0x0029 },
        };

    public static TheoryData<string, int, string, bool> Failures =>
        new()
        {
            { "CreateFileW", 2, ": there is no such port now", true },
            { "CreateFileW", 3, ": there is no such port now", true },
            { "CreateFileW", 5, ": it is open already, here or in another program", true },
            { "CreateFileW", 32, ": it is open already, here or in another program", true },
            { "CreateFileW", 31, "", true },
            { "CreateFileW", 1167, "", true },
            { "GetCommState", 1, ": it is no serial port", false },
            { "GetCommState", 50, ": it is no serial port", false },
            // A port that is just coming or going.
            { "GetCommState", 22, "", true },
            { "GetCommState", 31, "", true },
            { "GetCommState", 995, "", true },
            { "GetCommState", 1167, "", true },
            { "SetCommState", 87, ": its driver refuses these settings, 1200 baud, 7E2, RTS/CTS flow control", false },
            { "SetCommState", 2, " with 1200 baud, 7E2, RTS/CTS flow control", true },
            { "SetCommState", 31, " with 1200 baud, 7E2, RTS/CTS flow control", true },
            { "SetCommTimeouts", 87, "", true },
            { "ClearCommError", 1, ": it is no serial port", false },
            { "ClearCommError", 50, ": it is no serial port", false },
            { "ClearCommError", 31, "", true },
        };

    [Theory]
    [MemberData(nameof(Flags))]
    public void The_flags_say_who_drives_the_lines(SerialFlowControl flowControl, bool dtr, bool rts, uint expected)
    {
        var options = new SerialTerminalOptions("COM3")
        {
            FlowControl = flowControl,
            DtrActive = dtr,
            RtsActive = rts,
        };

        Assert.Equal(expected, SerialDevice.Configure(default, options).Flags);
        options.Parity = SerialParity.Space;
        Assert.Equal(expected | 2, SerialDevice.Configure(default, options).Flags);
    }

    // The last program may have left anything: that a line error stops the port, or that zeros are dropped.
    [Fact]
    public void Nothing_of_the_settings_before_is_left()
    {
        var before = new NativeMethods.DCB
        {
            DCBlength = 28,
            BaudRate = 300,
            Flags = 0xFFFFFFFF,
            wReserved = 11,
            XonLim = 2048,
            XoffLim = 512,
            ByteSize = 7,
            Parity = 1,
            StopBits = 2,
            XonChar = 1,
            XoffChar = 2,
            ErrorChar = 3,
            EofChar = 4,
            EvtChar = 5,
            wReserved1 = 6,
        };

        NativeMethods.DCB after = SerialDevice.Configure(before, new SerialTerminalOptions("COM3") { BaudRate = 115200 });

        Assert.Equal(115200u, after.BaudRate);
        Assert.Equal(0xFFFF9011u, after.Flags);
        Assert.Equal(8, after.ByteSize);
        Assert.Equal(0, after.Parity);
        Assert.Equal(0, after.StopBits);
        Assert.Equal(0x11, after.XonChar);
        Assert.Equal(0x13, after.XoffChar);
        // The driver's own, which are given back to it as they were.
        Assert.Equal(28u, after.DCBlength);
        Assert.Equal(11, after.wReserved);
        Assert.Equal(2048, after.XonLim);
        Assert.Equal(512, after.XoffLim);
        Assert.Equal(3, after.ErrorChar);
        Assert.Equal(4, after.EofChar);
        Assert.Equal(5, after.EvtChar);
        Assert.Equal(6, after.wReserved1);
    }

    // winbase.h: NOPARITY 0, ODDPARITY 1, EVENPARITY 2, MARKPARITY 3, SPACEPARITY 4; ONESTOPBIT 0, ONE5STOPBITS 1, TWOSTOPBITS 2.
    [Theory]
    [InlineData(SerialParity.None, SerialStopBits.One, 5, 0, 0)]
    [InlineData(SerialParity.Odd, SerialStopBits.OnePointFive, 5, 1, 1)]
    [InlineData(SerialParity.Even, SerialStopBits.Two, 7, 2, 2)]
    [InlineData(SerialParity.Mark, SerialStopBits.Two, 8, 3, 2)]
    [InlineData(SerialParity.Space, SerialStopBits.One, 6, 4, 0)]
    public void The_framing_has_the_numbers_of_Windows(
        SerialParity parity,
        SerialStopBits stopBits,
        int dataBits,
        int expectedParity,
        int expectedStopBits
    )
    {
        var options = new SerialTerminalOptions("COM3")
        {
            Parity = parity,
            StopBits = stopBits,
            DataBits = dataBits,
            BaudRate = int.MaxValue,
        };

        NativeMethods.DCB settings = SerialDevice.Configure(default, options);

        Assert.Equal(expectedParity, settings.Parity);
        Assert.Equal(expectedStopBits, settings.StopBits);
        Assert.Equal(dataBits, settings.ByteSize);
        Assert.Equal(0x7FFFFFFFu, settings.BaudRate);
    }

    [Fact]
    public void A_read_waits_for_the_first_byte_and_a_write_for_as_long_as_it_takes()
    {
        NativeMethods.COMMTIMEOUTS timeouts = SerialDevice.Timeouts;

        Assert.Equal(0xFFFFFFFFu, timeouts.ReadIntervalTimeout);
        Assert.Equal(0xFFFFFFFFu, timeouts.ReadTotalTimeoutMultiplier);
        Assert.Equal(0xFFFFFFFEu, timeouts.ReadTotalTimeoutConstant);
        Assert.Equal(0u, timeouts.WriteTotalTimeoutMultiplier);
        Assert.Equal(0u, timeouts.WriteTotalTimeoutConstant);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public void A_failed_open_says_why_and_whether_to_try_again(string call, int error, string reason, bool isTransient)
    {
        RemoteConnectionException failure = SerialDevice.OpenFailure(call, error, SettingsOfFailures());

        Assert.Equal($"The serial port COM42 could not be opened{reason} (Windows error {error}).", failure.Message);
        AssertOpenFailure(failure, error, isTransient);
    }

    // No computer of ours has a port, so the good open is held to what Windows is asked for, one call after the other.
    [Fact]
    public async Task A_port_is_opened_for_its_owner_alone_and_then_set()
    {
        (SafeFileHandle far, SafeFileHandle port) = PipeHandles.Open();
        using (far)
        {
            var calls = new FakeSerialCalls(port)
            {
                Settings = new NativeMethods.DCB
                {
                    BaudRate = 300,
                    Flags = 0xFFFFFFFF,
                    XonLim = 2048,
                },
            };
            var log = new SerialTestLogger();
            var options = new SerialTerminalOptions("COM12")
            {
                BaudRate = 115_200,
                DataBits = 7,
                Parity = SerialParity.Even,
                StopBits = SerialStopBits.Two,
                FlowControl = SerialFlowControl.RtsCts,
                DtrActive = false,
                Logger = log,
            };

            await using (SerialDevice.Open(options, calls))
            {
                Assert.Equal(
                    new[]
                    {
                        // To read and write, shared with nobody, one that exists, overlapped.
                        @"CreateFileW \\.\COM12 C0000000 0 3 40000000",
                        "SetupComm 65536 4096",
                        "GetCommState 28",
                        "SetCommState 28",
                        "SetCommTimeouts FFFFFFFF FFFFFFFF FFFFFFFE 0 0",
                        "ClearCommError",
                    },
                    calls.Calls.ToArray()
                );
                Assert.False(port.IsClosed);
            }

            Assert.True(port.IsClosed);
            Assert.Equal(115_200u, calls.Settings.BaudRate);
            Assert.Equal(7, calls.Settings.ByteSize);
            Assert.Equal(2, calls.Settings.Parity);
            Assert.Equal(2, calls.Settings.StopBits);
            Assert.Equal(0xFFFFA007u, calls.Settings.Flags);
            Assert.Equal(2048, calls.Settings.XonLim);
            Assert.Empty(log.Lines);
        }
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public void A_call_that_fails_ends_the_open_and_closes_the_port(string call, int error, string reason, bool isTransient)
    {
        (SafeFileHandle far, SafeFileHandle port) = PipeHandles.Open();
        using (far)
        using (port)
        {
            var calls = new FakeSerialCalls(port) { FailingCall = call, Error = error };

            RemoteConnectionException failure = Assert.Throws<RemoteConnectionException>(() =>
                SerialDevice.Open(SettingsOfFailures(), calls)
            );

            Assert.Equal($"The serial port COM42 could not be opened{reason} (Windows error {error}).", failure.Message);
            AssertOpenFailure(failure, error, isTransient);
            Assert.StartsWith(call, calls.Calls[^1], StringComparison.Ordinal);
            // Without a handle there is nothing to close.
            Assert.Equal(call != "CreateFileW", port.IsClosed);
        }
    }

    [Fact]
    public async Task A_driver_that_keeps_its_own_queues_is_opened_all_the_same()
    {
        (SafeFileHandle far, SafeFileHandle port) = PipeHandles.Open();
        using (far)
        {
            var calls = new FakeSerialCalls(port) { FailingCall = "SetupComm", Error = 87 };
            var log = new SerialTestLogger();

            await using SerialDevice device = SerialDevice.Open(new SerialTerminalOptions("COM3") { Logger = log }, calls);

            Assert.False(port.IsClosed);
            Assert.Equal("ClearCommError", calls.Calls[^1]);
            Assert.Equal(
                "Debug: The driver of the serial port COM3 keeps its own queues (Windows error 87).",
                Assert.Single(log.Lines)
            );
        }
    }

    // As an application does whose adapter was pulled out: it tries again for as long as the failure is transient.
    [Fact]
    public async Task A_port_that_is_gone_opens_with_the_same_call_once_it_is_back()
    {
        (SafeFileHandle farHandle, SafeFileHandle port) = PipeHandles.Open();
        using SafeFileHandle owned = port;
        await using var far = new SerialDevice(farHandle);
        var calls = new FakeSerialCalls(port) { FailingCall = "CreateFileW", Error = 2 };
        SerialTerminal.OpenDeviceForTest.Value = wanted => SerialDevice.Open(wanted, calls);
        var options = new SerialTerminalOptions("COM3");

        SerialTerminal? opened = null;
        for (int attempt = 1; opened is null; attempt++)
        {
            try
            {
                opened = await SerialTerminal.OpenAsync(options).WaitAsync(Limit);
            }
            catch (RemoteConnectionException e) when (e.IsTransient && attempt < 3)
            {
                calls.FailingCall = attempt == 2 ? null : calls.FailingCall;
            }
        }

        await using SerialTerminal terminal = opened;
        Assert.Equal(3, calls.Calls.Count(call => call.StartsWith("CreateFileW", StringComparison.Ordinal)));
        await far.WriteAsync(new byte[] { 1, 2, 3 }, CancellationToken.None).AsTask().WaitAsync(Limit);
        Assert.Equal(new byte[] { 1, 2, 3 }, await ReadExactlyAsync(terminal.ReadAsync, 3));
    }

    [Fact]
    public void A_port_that_does_not_exist_is_not_opened()
    {
        string name = $"no-such-port-{Guid.NewGuid():N}";

        RemoteConnectionException failure = Assert.Throws<RemoteConnectionException>(() => Open(name));

        Assert.Equal(
            $"The serial port {name} could not be opened: there is no such port now (Windows error 2).",
            failure.Message
        );
        AssertOpenFailure(failure, 2, isTransient: true);
    }

    [Fact]
    public void A_device_that_is_no_serial_port_is_refused()
    {
        var log = new SerialTestLogger();

        RemoteConnectionException failure = Assert.Throws<RemoteConnectionException>(() => Open("NUL", log));

        Assert.Equal("The serial port NUL could not be opened: it is no serial port (Windows error 1).", failure.Message);
        AssertOpenFailure(failure, NoPort, isTransient: false);
        // To refuse longer queues is no failure of the open.
        Assert.Equal(
            "Debug: The driver of the serial port NUL keeps its own queues (Windows error 1).",
            Assert.Single(log.Lines)
        );
    }

    // The far end of a pipe sees whether the handle is closed.
    [Fact]
    public async Task A_device_that_is_refused_is_closed_again()
    {
        string name = $"darkraise-serial-test-{Guid.NewGuid():N}";
        await using var far = new NamedPipeServerStream(
            name,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous
        );
        Task opened = far.WaitForConnectionAsync();

        RemoteConnectionException failure = Assert.Throws<RemoteConnectionException>(() => Open(@"pipe\" + name));

        AssertOpenFailure(failure, NoPort, isTransient: false);
        await opened.WaitAsync(Limit);
        Task<int> reading = far.ReadAsync(new byte[1]).AsTask();
        // At once, for a handle that nobody has closed is closed by a garbage collection later.
        Assert.True(reading.IsCompleted);
        Assert.Equal(0, await reading);
    }

    [Fact]
    public void To_set_a_handle_that_is_no_port_fails()
    {
        (SafeFileHandle far, SafeFileHandle port) = PipeHandles.Open();
        using (far)
        using (port)
        {
            RemoteConnectionException failure = Assert.Throws<RemoteConnectionException>(() =>
                SerialDevice.Apply(SerialCalls.Windows, port, new SerialTerminalOptions("COM3"))
            );

            AssertOpenFailure(failure, NoPort, isTransient: false);
            Assert.False(port.IsClosed);
        }
    }

    [Fact]
    public async Task A_read_waits_while_a_write_runs()
    {
        (SafeFileHandle farHandle, SafeFileHandle port) = PipeHandles.Open();
        await using var far = new SerialDevice(farHandle);
        await using var device = new SerialDevice(port);
        byte[] received = new byte[16];

        Task<int> reading = device.ReadAsync(received, CancellationToken.None).AsTask();
        await device.WriteAsync(new byte[] { 1, 2, 3 }, CancellationToken.None).AsTask().WaitAsync(Limit);
        byte[] arrived = new byte[16];
        Assert.Equal(3, await far.ReadAsync(arrived, CancellationToken.None).AsTask().WaitAsync(Limit));
        Assert.Equal(new byte[] { 1, 2, 3 }, arrived[..3]);
        Assert.False(reading.IsCompleted);

        await far.WriteAsync(new byte[] { 9, 8 }, CancellationToken.None).AsTask().WaitAsync(Limit);
        Assert.Equal(2, await reading.WaitAsync(Limit));
        Assert.Equal(new byte[] { 9, 8 }, received[..2]);
    }

    [Fact]
    public async Task A_cancelled_read_ends_and_the_next_one_reads_on()
    {
        (SafeFileHandle farHandle, SafeFileHandle port) = PipeHandles.Open();
        await using var far = new SerialDevice(farHandle);
        await using var device = new SerialDevice(port);
        byte[] received = new byte[16];
        using var cancelling = new CancellationTokenSource();

        Task<int> reading = device.ReadAsync(received, cancelling.Token).AsTask();
        Assert.False(reading.IsCompleted);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading.WaitAsync(Limit));

        await far.WriteAsync(new byte[] { 7 }, CancellationToken.None).AsTask().WaitAsync(Limit);
        Assert.Equal(1, await device.ReadAsync(received, CancellationToken.None).AsTask().WaitAsync(Limit));
        Assert.Equal(7, received[0]);
    }

    // The pipe holds 4,096 bytes that nobody has read, so a longer write waits, as with a flow control that holds the line.
    [Fact]
    public async Task A_cancelled_write_ends()
    {
        (SafeFileHandle farHandle, SafeFileHandle port) = PipeHandles.Open();
        await using var far = new SerialDevice(farHandle);
        await using var device = new SerialDevice(port);
        using var cancelling = new CancellationTokenSource();

        Task writing = device.WriteAsync(new byte[65_536], cancelling.Token).AsTask();
        Assert.False(writing.IsCompleted);
        await cancelling.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writing.WaitAsync(Limit));
    }

    [Fact]
    public async Task Bytes_are_read_beside_a_write_that_waits_and_after_it_is_cancelled()
    {
        (SafeFileHandle farHandle, SafeFileHandle port) = PipeHandles.Open();
        await using var far = new SerialDevice(farHandle);
        await using var device = new SerialDevice(port);
        using var cancelling = new CancellationTokenSource();
        byte[] received = new byte[16];

        Task writing = device.WriteAsync(new byte[65_536], cancelling.Token).AsTask();
        await far.WriteAsync(new byte[] { 1, 2 }, CancellationToken.None).AsTask().WaitAsync(Limit);
        Assert.Equal(2, await device.ReadAsync(received, CancellationToken.None).AsTask().WaitAsync(Limit));
        Assert.Equal(new byte[] { 1, 2 }, received[..2]);
        Assert.False(writing.IsCompleted);

        // The read that waits is another call of the driver, which the cancellation leaves alone.
        Task<int> reading = device.ReadAsync(received, CancellationToken.None).AsTask();
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writing.WaitAsync(Limit));
        Assert.False(reading.IsCompleted);
        await far.WriteAsync(new byte[] { 3 }, CancellationToken.None).AsTask().WaitAsync(Limit);
        Assert.Equal(1, await reading.WaitAsync(Limit));
        Assert.Equal(3, received[0]);
    }

    // The numbers of winbase.h: SETRTS 3, CLRRTS 4, SETDTR 5, CLRDTR 6. A break has two functions of its own.
    [Fact]
    public async Task A_line_and_a_break_are_the_calls_of_Windows_with_their_numbers()
    {
        (SafeFileHandle far, SafeFileHandle port) = PipeHandles.Open();
        using (far)
        {
            var calls = new FakeSerialCalls(port);
            await using var terminal = new SerialTerminal(
                new SerialDevice(port, calls),
                new SerialTerminalOptions("COM3"),
                TimeProvider.System
            );

            await terminal.SetRtsAsync(true).AsTask().WaitAsync(Limit);
            await terminal.SetRtsAsync(false).AsTask().WaitAsync(Limit);
            await terminal.SetDtrAsync(true).AsTask().WaitAsync(Limit);
            await terminal.SetDtrAsync(false).AsTask().WaitAsync(Limit);
            Assert.True(await terminal.SendBreakAsync(TimeSpan.FromMilliseconds(1)).AsTask().WaitAsync(Limit));

            Assert.Equal(
                new[]
                {
                    "EscapeCommFunction 3",
                    "EscapeCommFunction 4",
                    "EscapeCommFunction 5",
                    "EscapeCommFunction 6",
                    "SetCommBreak",
                    "ClearCommBreak",
                },
                // The question whether the port is there comes every two seconds, also between these.
                calls.Calls.Where(call => call != "ClearCommError").ToArray()
            );
        }
    }

    [Fact]
    public async Task Without_a_far_end_a_read_gives_nothing_and_a_probe_fails()
    {
        (SafeFileHandle far, SafeFileHandle port) = PipeHandles.Open();
        await using var device = new SerialDevice(port);

        Task<int> reading = device.ReadAsync(new byte[16], CancellationToken.None).AsTask();
        far.Dispose();

        Assert.Equal(0, await reading.WaitAsync(Limit));
        Assert.Equal(NoPort, Assert.Throws<Win32Exception>(() => device.Probe()).NativeErrorCode);
    }

    [Fact]
    public async Task What_a_device_does_not_have_fails_with_its_number()
    {
        (SafeFileHandle far, SafeFileHandle port) = PipeHandles.Open();
        using (far)
        {
            await using var device = new SerialDevice(port);
            Action[] calls =
            [
                () => device.SetBreak(true),
                () => device.SetBreak(false),
                () => device.SetDtr(true),
                () => device.SetDtr(false),
                () => device.SetRts(true),
                () => device.SetRts(false),
            ];

            Assert.All(calls, call => Assert.Equal(NoPort, Assert.Throws<Win32Exception>(call).NativeErrorCode));
        }
    }

    [Fact]
    public async Task To_dispose_it_closes_the_handle()
    {
        (SafeFileHandle farHandle, SafeFileHandle port) = PipeHandles.Open();
        await using var far = new SerialDevice(farHandle);
        var device = new SerialDevice(port);

        await device.DisposeAsync().AsTask().WaitAsync(Limit);

        Assert.True(port.IsClosed);
        Assert.Equal(0, await far.ReadAsync(new byte[16], CancellationToken.None).AsTask().WaitAsync(Limit));
    }

    // Through the whole terminal: the bytes of a real handle both ways, and the loss when the far end goes.
    [Fact]
    public async Task A_terminal_runs_over_a_real_handle_until_the_far_end_is_gone()
    {
        (SafeFileHandle farHandle, SafeFileHandle port) = PipeHandles.Open();
        await using var far = new SerialDevice(farHandle);
        await using var terminal = new SerialTerminal(
            new ProbedDevice(new SerialDevice(port)),
            new SerialTerminalOptions("COM3"),
            TimeProvider.System
        );
        byte[] sent = [.. Enumerable.Range(0, 10_000).Select(i => (byte)(i * 7))];

        Task writing = terminal.WriteAsync(sent).AsTask();
        Assert.Equal(sent, await ReadExactlyAsync(far.ReadAsync, sent.Length));
        await writing.WaitAsync(Limit);
        await far.WriteAsync(sent.AsMemory(0, 4096), CancellationToken.None).AsTask().WaitAsync(Limit);
        Assert.Equal(sent[..4096], await ReadExactlyAsync(terminal.ReadAsync, 4096));

        await far.DisposeAsync();
        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            terminal.ReadAsync(new byte[16]).AsTask().WaitAsync(Limit)
        );
        Assert.Equal("The serial port COM3 was lost (Windows error 109).", loss.Message);
        Assert.Same(loss, await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(Limit)));
    }

    private static async Task<byte[]> ReadExactlyAsync(Func<Memory<byte>, CancellationToken, ValueTask<int>> read, int length)
    {
        byte[] bytes = new byte[length];
        for (int filled = 0; filled < length; )
        {
            int count = await read(bytes.AsMemory(filled), CancellationToken.None).AsTask().WaitAsync(Limit);
            Assert.True(count > 0);
            filled += count;
        }

        return bytes;
    }

    private static SerialTerminalOptions SettingsOfFailures() =>
        new("COM42")
        {
            BaudRate = 1200,
            DataBits = 7,
            Parity = SerialParity.Even,
            StopBits = SerialStopBits.Two,
            FlowControl = SerialFlowControl.RtsCts,
        };

    private static void Open(string name, SerialTestLogger? log = null)
    {
        SerialDevice device = SerialDevice.Open(new SerialTerminalOptions(name) { Logger = log });
        // It is not reached, but a test leaves no port open.
        device.DisposeAsync().AsTask().Wait(Limit);
    }

    private static void AssertOpenFailure(RemoteConnectionException failure, int error, bool isTransient)
    {
        Assert.Equal(isTransient, failure.IsTransient);
        Assert.Equal(RemotePhase.Connecting, failure.Phase);
        Assert.Null(failure.Endpoint);
        Assert.Equal(error, Assert.IsType<Win32Exception>(failure.InnerException).NativeErrorCode);
    }

    // A pipe has no line errors to ask for, so its probe always fails. This one asks whether the far end has gone instead.
    private sealed class ProbedDevice(SerialDevice device) : ISerialDevice
    {
        private volatile bool _isGone;

        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            int read = await device.ReadAsync(buffer, cancellationToken);
            _isGone = read == 0;
            return read;
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) =>
            device.WriteAsync(data, cancellationToken);

        public uint Probe() => _isGone ? throw new Win32Exception(109) : 0u;

        public void SetBreak(bool active) => device.SetBreak(active);

        public void SetDtr(bool active) => device.SetDtr(active);

        public void SetRts(bool active) => device.SetRts(active);

        public ValueTask DisposeAsync() => device.DisposeAsync();
    }
}
