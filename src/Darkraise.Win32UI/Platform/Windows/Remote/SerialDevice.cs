using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Darkraise.Logging;
using Darkraise.Remote;
using Microsoft.Win32.SafeHandles;
using static Darkraise.Win32UI.Core.NativeMethods;

namespace Darkraise.Win32UI.Remote;

/// <summary>An open serial port of Windows.</summary>
[Experimental("DRREMOTE001")]
internal sealed class SerialDevice : ISerialDevice
{
    // Windows' own driver opens with 4,096 bytes for what is received, which are full after 44 ms at 921,600 baud. A garbage
    // collection can last longer.
    private const uint ReceiveQueue = 65_536;
    private const uint SendQueue = 4_096;

    // Windows' errors for a path that does not exist and for a file that is open already; those of a driver that does not know a
    // call, as when the device is no port; and the one for settings that it does not take.
    private const int PathNotFound = 3;
    private const int SharingViolation = 32;
    private const int InvalidFunction = 1;
    private const int NotSupported = 50;
    private const int InvalidParameter = 87;

    // Bits of DCB.Flags. The lowest 15 are settings, and the others stay as the driver gave them.
    private const uint Settings = 0x7FFF;
    private const uint Binary = 1 << 0;
    private const uint CheckParity = 1 << 1;
    private const uint SendWhileCts = 1 << 2;
    private const uint SendWhileDsr = 1 << 3;
    private const uint SendAndReceiveXonXoff = (1 << 8) | (1 << 9);
    private const int DtrShift = 4;
    private const int RtsShift = 12;

    private const byte Xon = 0x11;
    private const byte Xoff = 0x13;

    private readonly ISerialCalls _calls;
    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;

    /// <summary>Takes over an open handle, made for overlapped calls.</summary>
    /// <param name="handle">The handle, which is closed with the device.</param>
    /// <param name="calls">What answers in the place of Windows, for a test.</param>
    public SerialDevice(SafeFileHandle handle, ISerialCalls? calls = null)
    {
        _calls = calls ?? SerialCalls.Windows;
        _handle = handle;
        // Without a buffer each call is one call of the driver, and a read can wait while a write runs.
        _stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
    }

    /// <summary>
    /// With these a read returns what is there, or else waits for the first byte, and a write takes as long as the flow control
    /// holds it. The three values for a read have this meaning together ("COMMTIMEOUTS", Remarks); 0xFFFFFFFF as the constant is
    /// refused.
    /// </summary>
    public static COMMTIMEOUTS Timeouts =>
        new()
        {
            ReadIntervalTimeout = uint.MaxValue,
            ReadTotalTimeoutMultiplier = uint.MaxValue,
            ReadTotalTimeoutConstant = uint.MaxValue - 1,
            WriteTotalTimeoutMultiplier = 0,
            WriteTotalTimeoutConstant = 0,
        };

    /// <summary>Opens a port and sets it. It blocks, for many seconds with the port of a Bluetooth device.</summary>
    /// <param name="options">Which port, and how.</param>
    /// <param name="calls">What answers in the place of Windows, for a test.</param>
    /// <exception cref="RemoteConnectionException">The port could not be opened.</exception>
    public static SerialDevice Open(SerialTerminalOptions options, ISerialCalls? calls = null)
    {
        calls ??= SerialCalls.Windows;
        // Without \\.\ Windows finds the ports up to COM9 alone.
        int error = calls.Open(
            @"\\.\" + options.PortName,
            GENERIC_READ | GENERIC_WRITE,
            0,
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED,
            out SafeFileHandle handle
        );
        Require(error, nameof(CreateFileW), options);
        try
        {
            Apply(calls, handle, options);
            return new SerialDevice(handle, calls);
        }
        catch (Exception)
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Sets an open port. Windows hands on what the last program left, so everything is set each time.</summary>
    /// <exception cref="RemoteConnectionException">The driver refused, or the handle is no serial port.</exception>
    public static void Apply(ISerialCalls calls, SafeFileHandle handle, SerialTerminalOptions options)
    {
        // First, because the driver sets the limits of XON/XOFF, which GetCommState reads, from the length of the queue.
        int refusal = calls.SetupComm(handle, ReceiveQueue, SendQueue);
        if (refusal != 0)
        {
            SerialTerminalLog.Write(
                options.Logger,
                LogLevel.Debug,
                $"The driver of the serial port {options.PortName} keeps its own queues (Windows error {refusal})."
            );
        }

        var current = new DCB { DCBlength = (uint)Unsafe.SizeOf<DCB>() };
        Require(calls.GetCommState(handle, ref current), nameof(GetCommState), options);
        DCB wanted = Configure(current, options);
        Require(calls.SetCommState(handle, in wanted), nameof(SetCommState), options);
        COMMTIMEOUTS timeouts = Timeouts;
        Require(calls.SetCommTimeouts(handle, in timeouts), nameof(SetCommTimeouts), options);
        // A driver without this call must fail here, and not when it is first asked whether the port is still there.
        Require(calls.ClearCommError(handle, out _), nameof(ClearCommError), options);
    }

    /// <summary>Gives the settings of a port, which are <paramref name="current"/> but for what the options say.</summary>
    /// <remarks>
    /// A line error never stops the port, and no byte that is received is dropped or replaced, whatever the last program had set.
    /// </remarks>
    public static DCB Configure(DCB current, SerialTerminalOptions options)
    {
        uint flags = Binary;
        if (options.Parity != SerialParity.None)
        {
            flags |= CheckParity;
        }

        flags |= options.FlowControl switch
        {
            SerialFlowControl.RtsCts => SendWhileCts,
            SerialFlowControl.DsrDtr => SendWhileDsr,
            SerialFlowControl.XonXoff => SendAndReceiveXonXoff,
            _ => 0,
        };
        flags |= LineControl(options.DtrActive, options.FlowControl == SerialFlowControl.DsrDtr) << DtrShift;
        flags |= LineControl(options.RtsActive, options.FlowControl == SerialFlowControl.RtsCts) << RtsShift;

        current.Flags = (current.Flags & ~Settings) | flags;
        current.BaudRate = (uint)options.BaudRate;
        current.ByteSize = (byte)options.DataBits;
        current.Parity = (byte)options.Parity;
        current.StopBits = (byte)options.StopBits;
        current.XonChar = Xon;
        current.XoffChar = Xoff;
        return current;
    }

    /// <summary>Says why a port could not be opened.</summary>
    /// <remarks>
    /// A port may be gone for a moment: an adapter that is plugged in again, or a board with USB of its own that restarts. So it
    /// is transient when there is no such port, and also when a driver whose device is just coming or going fails with any other
    /// number than the one for a call or for settings that it does not know.
    /// </remarks>
    /// <param name="call">The name of the function that failed.</param>
    /// <param name="error">Its Windows error.</param>
    /// <param name="options">The options of the port.</param>
    public static RemoteConnectionException OpenFailure(string call, int error, SerialTerminalOptions options)
    {
        (string reason, bool isTransient) = (call, error) switch
        {
            (nameof(CreateFileW), ERROR_FILE_NOT_FOUND or PathNotFound) => (": there is no such port now", true),
            (nameof(CreateFileW), ERROR_ACCESS_DENIED or SharingViolation) => (
                ": it is open already, here or in another program",
                true
            ),
            (nameof(GetCommState) or nameof(ClearCommError), InvalidFunction or NotSupported) => (
                ": it is no serial port",
                false
            ),
            (nameof(SetCommState), InvalidParameter) => ($": its driver refuses these settings, {options.Describe()}", false),
            (nameof(SetCommState), _) => ($" with {options.Describe()}", true),
            _ => ("", true),
        };
        return new RemoteConnectionException(
            FormattableString.Invariant(
                $"The serial port {options.PortName} could not be opened{reason} (Windows error {error})."
            ),
            isTransient,
            innerException: new Win32Exception(error)
        )
        {
            Phase = RemotePhase.Connecting,
        };
    }

    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
        _stream.ReadAsync(buffer, cancellationToken);

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) =>
        _stream.WriteAsync(data, cancellationToken);

    public uint Probe()
    {
        Require(_calls.ClearCommError(_handle, out uint errors));
        return errors;
    }

    public void SetBreak(bool active) => Require(active ? _calls.SetCommBreak(_handle) : _calls.ClearCommBreak(_handle));

    public void SetDtr(bool active) => Require(_calls.EscapeCommFunction(_handle, active ? SETDTR : CLRDTR));

    public void SetRts(bool active) => Require(_calls.EscapeCommFunction(_handle, active ? SETRTS : CLRRTS));

    // It closes the handle too, and does not wait for bytes that are still to be sent.
    public ValueTask DisposeAsync() => _stream.DisposeAsync();

    // What drives a line: 0 keeps it down, 1 raises it, and 2 leaves it to the flow control.
    private static uint LineControl(bool isActive, bool isDriven) =>
        isDriven ? 2u
        : isActive ? 1u
        : 0u;

    private static void Require(int error, string call, SerialTerminalOptions options)
    {
        if (error != 0)
        {
            throw OpenFailure(call, error, options);
        }
    }

    private static void Require(int error)
    {
        if (error != 0)
        {
            throw new Win32Exception(error);
        }
    }
}
