using System.Buffers;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipelines;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using Darkraise.Logging;
using Darkraise.Remote;
using Microsoft.Win32;

namespace Darkraise.Win32UI.Remote;

/// <summary>A serial port as a terminal: a COM port of the computer, or an adapter that has one.</summary>
/// <remarks>
/// <para>
/// A port is opened, not connected. Nobody answers when it opens, and nothing says whether a device is there. The line has no
/// orderly end either, so <see cref="ReadAsync"/> never returns 0: it waits until the port is lost or the terminal is disposed.
/// </para>
/// <para>
/// A port is lost when its adapter is pulled out. The next call then throws a transient <see cref="RemoteConnectionException"/>,
/// which <see cref="Completion"/> faults with too. A write, a break or a line change may throw it before the port is closed, so
/// await <see cref="Completion"/> or <see cref="DisposeAsync"/> before the same name is opened again, once the adapter is back.
/// A loss shows within a few seconds, whether or not anyone reads or writes, unless the driver hangs: a call that waits then
/// learns of it only when the terminal is disposed.
/// </para>
/// <para>
/// What the port receives is taken from its driver whether or not anyone reads it, up to 1 MiB. With so much unread the flow
/// control holds the far end. Without flow control, what comes in then is lost.
/// </para>
/// <para>
/// One reader at a time may use it, and any number of writers, whose writes reach the port in the order of the calls. Every
/// other member may be called from any thread at any time, also while a write waits.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SerialTerminal : ITerminalChannel
{
    // The most that one call of the driver reads or writes.
    private const int PieceSize = 4096;
    private const int PauseAt = 1024 * 1024;
    private const int ResumeAt = PauseAt / 2;

    // Windows' numbers for a full receive queue, for a character that the next one overwrote, and for a call that was cancelled.
    private const uint QueueOverflow = 0x0001;
    private const uint Overrun = 0x0002;
    private const int Aborted = 995;

    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan EmptyReadPause = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan DefaultBreak = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan LongestBreak = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(1);

    // When it is set, OpenAsync calls it in the place of SerialDevice.Open.
    internal static readonly AsyncLocal<Func<SerialTerminalOptions, ISerialDevice>?> OpenDeviceForTest = new();

    private readonly ISerialDevice _device;
    private readonly SerialFlowControl _flowControl;
    private readonly ISimpleLogger? _logger;
    private readonly TimeProvider _time;
    private readonly PeriodicTimer _probing;
    private readonly CancellationTokenSource _stop = new();
    private readonly SerialTerminalQueue _writes = new();
    private readonly SerialTerminalQueue _breaks = new();
    private readonly SerialTerminalQueue _lines = new();
    private readonly TaskCompletionSource<TerminalExit> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Pipe _output;

    // The driver writes to one and reads from the other while nobody here waits for it any more, so neither may move.
    private readonly byte[] _received = GC.AllocateUninitializedArray<byte>(PieceSize, pinned: true);
    private readonly byte[] _piece = GC.AllocateUninitializedArray<byte>(PieceSize, pinned: true);

    // Guards how the terminal ends. The first loss or the first DisposeAsync sets _ending, and nothing changes it afterwards.
    private readonly Lock _gate = new();
    private readonly Task _receiving;
    private readonly Task _watching;
    private RemoteConnectionException? _loss;
    private volatile Task? _ending;
    private volatile bool _isDisposed;

    // The loss as one task that every late call awaits. To throw the exception itself each time would make its stack trace grow
    // by every call.
    private volatile Task? _lost;

    // Guards the end of the output: a driver that was given up may still answer afterwards.
    private readonly Lock _outputGate = new();
    private bool _isOutputOver;

    private bool _isReading;
    private bool _hasOverrun;

    // The pool is where the memory of the received bytes comes from: the shared one, unless a test wants to see what goes back.
    internal SerialTerminal(ISerialDevice device, SerialTerminalOptions options, TimeProvider time, MemoryPool<byte>? pool = null)
    {
        _output = new Pipe(new PipeOptions(pool, null, null, PauseAt, ResumeAt, useSynchronizationContext: false));
        _device = device;
        _flowControl = options.FlowControl;
        _logger = options.Logger;
        _time = time;
        PortName = options.PortName;
        _probing = new PeriodicTimer(ProbeInterval, time);
        SerialTerminalLog.Write(_logger, LogLevel.Information, $"The serial port {PortName} is open ({options.Describe()}).");
        // The end waits for both loops, and it cannot begin before this lock is free.
        lock (_gate)
        {
            _receiving = SerialTerminalQueue.Detach(ReceiveAsync);
            _watching = SerialTerminalQueue.Detach(WatchAsync);
        }
    }

    /// <summary>The name of the port, as it was opened.</summary>
    public string PortName { get; }

    /// <summary>
    /// Completes when the terminal has ended. The port is free then, but for a driver that hangs, which is waited for two seconds
    /// at most. It has an empty <see cref="TerminalExit"/> when the terminal was disposed, and faults with a
    /// <see cref="RemoteConnectionException"/> when the port was lost before that.
    /// </summary>
    public Task<TerminalExit> Completion => _completion.Task;

    /// <summary>Gives the names of the serial ports there are now, <c>COM3</c> before <c>COM12</c>.</summary>
    /// <remarks>
    /// A port of the list may be open already, here or in another program. Only <see cref="OpenAsync"/> tells.
    /// </remarks>
    /// <returns>The names, or an empty list when there is no port or when Windows does not let the program look.</returns>
    public static IReadOnlyList<string> GetPortNames() => GetPortNames(Registry.LocalMachine, @"HARDWARE\DEVICEMAP\SERIALCOMM");

    internal static IReadOnlyList<string> GetPortNames(RegistryKey root, string path)
    {
        try
        {
            using RegistryKey? ports = root.OpenSubKey(path);
            return ports is null ? [] : SerialPortNames.Order(ports.GetValueNames().Select(name => ports.GetValue(name)));
        }
        catch (Exception e) when (e is IOException or SecurityException or UnauthorizedAccessException)
        {
            // Windows removes the key together with the last port, also while it is read.
            return [];
        }
    }

    /// <summary>Opens a serial port.</summary>
    /// <remarks>
    /// To open a port raises the lines DTR and RTS, and some boards restart when DTR rises.
    /// <see cref="SerialTerminalOptions.DtrActive"/> says how far the options keep it from that. A port of a Bluetooth device may
    /// take many seconds to open. The open has no time limit of its own, so pass a token that ends. A cancelled open returns at
    /// once, and the port is closed as soon as it has opened.
    /// </remarks>
    /// <param name="options">Which port, and how. They are copied, so a later change has no effect.</param>
    /// <param name="cancellationToken">Cancels the open.</param>
    /// <returns>The open terminal. Dispose it to free the port.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">A property of <paramref name="options"/> has a value that no port has.</exception>
    /// <exception cref="RemoteConnectionException">
    /// The port could not be opened. What Windows said is the <see cref="Win32Exception"/> inside: its
    /// <see cref="Win32Exception.NativeErrorCode"/> is 2 or 3 when there is no such port, and 5 or 32 when it is open already,
    /// here or in another program. It is transient when the same call may succeed later, as with a port that is in use or that
    /// is not there now, and not when the name is that of no serial port or the driver refuses the settings.
    /// <see cref="RemoteException.Endpoint"/> is null, because a port is no host, and
    /// <see cref="RemoteConnectionException.Phase"/> is <see cref="RemotePhase.Connecting"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static async Task<SerialTerminal> OpenAsync(
        SerialTerminalOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        SerialTerminalOptions copy = options.Copy();
        copy.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        Func<SerialTerminalOptions, ISerialDevice> open = OpenDeviceForTest.Value ?? (wanted => SerialDevice.Open(wanted));
        Task<ISerialDevice> opening = Task.Run(() => open(copy), CancellationToken.None);
        ISerialDevice device;
        try
        {
            device = await opening.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = Task.Run(() => CloseLateAsync(opening), CancellationToken.None);
            throw;
        }

        return new SerialTerminal(device, copy, TimeProvider.System);
    }

    /// <summary>Reads what the port has received, or waits for the first byte of it.</summary>
    /// <remarks>
    /// It never returns 0. What was received before the port was lost is returned first, and then every call throws the same
    /// exception.
    /// </remarks>
    /// <param name="buffer">The buffer that receives the bytes.</param>
    /// <param name="cancellationToken">Cancels the read. Nothing that was received is lost by it.</param>
    /// <returns>The number of bytes written to <paramref name="buffer"/>, at least 1.</returns>
    /// <exception cref="ArgumentException"><paramref name="buffer"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">Another read is waiting. A terminal has one reader at a time.</exception>
    /// <exception cref="RemoteConnectionException">The port was lost, and what it had received before is read.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
        {
            throw new ArgumentException("An empty buffer reads 0 bytes, which a serial port never gives.", nameof(buffer));
        }

        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (Interlocked.Exchange(ref _isReading, true))
        {
            throw new InvalidOperationException(
                "Another read of the serial port is waiting. A terminal has one reader at a time."
            );
        }

        try
        {
            while (true)
            {
                ReadResult result = await _output.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                int read = Take(result.Buffer, buffer);
                ObjectDisposedException.ThrowIf(_isDisposed, this);
                if (read > 0)
                {
                    return read;
                }

                if (result.IsCompleted)
                {
                    await EndedAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Volatile.Write(ref _isReading, false);
        }
    }

    /// <summary>Sends bytes to the port. Writes reach it in the order they were called.</summary>
    /// <remarks>
    /// The write waits for as long as the flow control holds the line. A cancelled write returns at once. What the driver had
    /// taken until then is sent, and the terminal goes on.
    /// </remarks>
    /// <param name="data">The bytes to send. The memory must not change until the call has ended.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>
    /// A task that completes when the driver has taken every byte. To dispose the terminal right behind it can cut off the last
    /// ones.
    /// </returns>
    /// <exception cref="RemoteConnectionException">The port was lost.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        await CheckOpenAsync(cancellationToken).ConfigureAwait(false);
        if (!data.IsEmpty)
        {
            await RunAsync(_writes, call => SendAsync(call, data), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Does nothing: a serial line carries no size.</summary>
    /// <param name="size">The new size.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A completed task.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A number of <paramref name="size"/> is negative.</exception>
    /// <exception cref="RemoteConnectionException">The port was lost.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size.Columns, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegative(size.Rows, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegative(size.PixelWidth, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegative(size.PixelHeight, nameof(size));
        await CheckOpenAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a break: the line is held for a while, which some devices take as a call for attention.</summary>
    /// <remarks>
    /// It does not wait for a write that the flow control holds. A cancelled break ends early, and the line is free again.
    /// </remarks>
    /// <param name="duration">How long the break lasts, up to 60 seconds. <see cref="TimeSpan.Zero"/> is 400 ms.</param>
    /// <param name="cancellationToken">Cancels the break.</param>
    /// <returns>True when the break was sent, false when the device has none, as with some USB adapters.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="duration"/> is negative or longer than 60 seconds.
    /// </exception>
    /// <exception cref="RemoteConnectionException">The port was lost.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(duration, LongestBreak);
        await CheckOpenAsync(cancellationToken).ConfigureAwait(false);
        TimeSpan length = duration == TimeSpan.Zero ? DefaultBreak : duration;
        return await RunAsync(_breaks, call => BreakAsync(call, length), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Raises the line DTR or lowers it. Some boards restart when it rises.</summary>
    /// <remarks>It does not wait for a write that the flow control holds.</remarks>
    /// <param name="active">Whether the line is raised.</param>
    /// <param name="cancellationToken">
    /// Cancels the wait. A change that the driver has begun is still made, so after a cancellation set the line again if its
    /// state matters.
    /// </param>
    /// <returns>A task that completes when the driver has set the line.</returns>
    /// <exception cref="InvalidOperationException">
    /// The flow control of the terminal is <see cref="SerialFlowControl.DsrDtr"/>, which drives the line.
    /// </exception>
    /// <exception cref="RemoteException">
    /// The device refused, for it may have no such line, and the terminal goes on; or, as a
    /// <see cref="RemoteConnectionException"/>, the port was lost.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask SetDtrAsync(bool active, CancellationToken cancellationToken = default) =>
        SetLineAsync("DTR", SerialFlowControl.DsrDtr, _device.SetDtr, active, cancellationToken);

    /// <summary>Raises the line RTS or lowers it.</summary>
    /// <remarks>It does not wait for a write that the flow control holds.</remarks>
    /// <param name="active">Whether the line is raised.</param>
    /// <param name="cancellationToken">
    /// Cancels the wait. A change that the driver has begun is still made, so after a cancellation set the line again if its
    /// state matters.
    /// </param>
    /// <returns>A task that completes when the driver has set the line.</returns>
    /// <exception cref="InvalidOperationException">
    /// The flow control of the terminal is <see cref="SerialFlowControl.RtsCts"/>, which drives the line.
    /// </exception>
    /// <exception cref="RemoteException">
    /// The device refused, for it may have no such line, and the terminal goes on; or, as a
    /// <see cref="RemoteConnectionException"/>, the port was lost.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask SetRtsAsync(bool active, CancellationToken cancellationToken = default) =>
        SetLineAsync("RTS", SerialFlowControl.RtsCts, _device.SetRts, active, cancellationToken);

    /// <summary>
    /// Closes the port. Every call that waits, and every later one, throws an <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <remarks>
    /// Bytes that the driver has not sent yet may be lost. With a driver that hangs it takes two seconds and leaves the driver to
    /// itself. A second call waits for the same end.
    /// </remarks>
    /// <returns>A task that completes when the port is closed. It never faults.</returns>
    public ValueTask DisposeAsync()
    {
        Task ending;
        lock (_gate)
        {
            _isDisposed = true;
            ending = _ending ??= SerialTerminalQueue.Detach(EndAsync);
        }

        _output.Reader.CancelPendingRead();
        return new ValueTask(ending);
    }

    private static async Task CloseLateAsync(Task<ISerialDevice> opening)
    {
        try
        {
            ISerialDevice device = await opening.ConfigureAwait(false);
            await device.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Nobody waits for this port any more, so nobody is told.
        }
    }

    private static string Describe(int? error) => error is null ? "" : FormattableString.Invariant($" (Windows error {error})");

    // The number is all that is shown of a failure of Windows: its text comes in the language of the user.
    private static int? ErrorOf(Exception cause) =>
        cause switch
        {
            Win32Exception e => e.NativeErrorCode,
            OperationCanceledException => Aborted,
            _ when (uint)cause.HResult >> 16 == 0x8007 => cause.HResult & 0xFFFF,
            _ => null,
        };

    private async Task ReceiveAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                int read = await _device.ReadAsync(_received, _stop.Token).ConfigureAwait(false);
                if (read > 0)
                {
                    // It has no token: what was read is kept, whatever has happened meanwhile. The end wakes it when it rests.
                    await AppendAsync(_received.AsSpan(0, read)).ConfigureAwait(false);
                    continue;
                }

                if (!IsThere())
                {
                    return;
                }

                // A driver that keeps answering with nothing must not make this loop spin.
                await Task.Delay(EmptyReadPause, _time, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            Lose(e);
        }
    }

    // Some drivers leave a read waiting for ever when their device is pulled out, so the port is asked for itself.
    private async Task WatchAsync()
    {
        try
        {
            while (await _probing.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                IsThere();
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _probing.Dispose();
        }
    }

    private ValueTask<FlushResult> AppendAsync(ReadOnlySpan<byte> received)
    {
        lock (_outputGate)
        {
            if (_isOutputOver)
            {
                return default;
            }

            _output.Writer.Write(received);
            return _output.Writer.FlushAsync(CancellationToken.None);
        }
    }

    // Moves what fits into the caller's buffer and gives its length.
    private int Take(ReadOnlySequence<byte> available, Memory<byte> buffer)
    {
        SequencePosition end = available.Start;
        try
        {
            ReadOnlySequence<byte> taken = available.Slice(0, Math.Min(available.Length, buffer.Length));
            taken.CopyTo(buffer.Span);
            Clear(taken);
            end = taken.End;
            return (int)taken.Length;
        }
        finally
        {
            _output.Reader.AdvanceTo(end);
        }
    }

    // What a session shows may be a secret, and the pool hands the memory on as it is. The memory is the pipe's own, and until
    // the reader advances nobody else uses this part of it.
    private static void Clear(ReadOnlySequence<byte> taken)
    {
        foreach (ReadOnlyMemory<byte> part in taken)
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(part).Span);
        }
    }

    private async Task<bool?> SendAsync(SerialTerminalCall call, ReadOnlyMemory<byte> data)
    {
        int length;
        for (int sent = 0; sent < data.Length; sent += length)
        {
            length = Math.Min(PieceSize, data.Length - sent);
            if (!call.TryCopy(data.Slice(sent, length), _piece))
            {
                return null;
            }

            try
            {
                await _device.WriteAsync(_piece.AsMemory(0, length), call.Left).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (call.Left.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception) when (call.Left.IsCancellationRequested)
            {
                // Some drivers end a cancelled write with an error of their own, so the port is asked for itself.
                IsThere();
                return null;
            }
            catch (Exception e)
            {
                Lose(e);
                return null;
            }
        }

        return true;
    }

    private async Task<bool?> BreakAsync(SerialTerminalCall call, TimeSpan length)
    {
        try
        {
            _device.SetBreak(true);
        }
        catch (Exception e)
        {
            if (!IsThere())
            {
                return null;
            }

            SerialTerminalLog.Write(_logger, LogLevel.Debug, $"The serial port {PortName} has no break{Describe(ErrorOf(e))}.");
            return false;
        }

        Task holding = Task.Delay(length, _time, call.Left);
        await holding.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            _device.SetBreak(false);
        }
        catch (Exception e)
        {
            // A line that stays in a break carries nothing.
            Lose(e);
            return null;
        }

        string end = holding.IsCompletedSuccessfully ? "" : ", cut short";
        SerialTerminalLog.Write(
            _logger,
            LogLevel.Debug,
            $"The serial port {PortName} sent a break of {length.TotalMilliseconds} ms{end}."
        );
        return true;
    }

    private async ValueTask SetLineAsync(
        string line,
        SerialFlowControl driving,
        Action<bool> set,
        bool active,
        CancellationToken cancellationToken
    )
    {
        await CheckOpenAsync(cancellationToken).ConfigureAwait(false);
        if (_flowControl == driving)
        {
            throw new InvalidOperationException(
                $"The {SerialTerminalOptions.NameOf(driving)} of the serial port {PortName} drives {line} itself."
            );
        }

        await RunAsync(_lines, _ => Task.FromResult(SetLine(line, set, active)), cancellationToken).ConfigureAwait(false);
    }

    private bool? SetLine(string line, Action<bool> set, bool active)
    {
        string state = active ? "on" : "off";
        try
        {
            set(active);
        }
        catch (Exception e)
        {
            if (!IsThere())
            {
                return null;
            }

            throw new RemoteException(
                $"The serial port {PortName} does not turn {line} {state}{Describe(ErrorOf(e))}.",
                isTransient: false,
                innerException: e
            );
        }

        SerialTerminalLog.Write(_logger, LogLevel.Debug, $"The serial port {PortName} has turned {line} {state}.");
        return true;
    }

    // The checks of a call that is not a read, before it does anything.
    private async ValueTask CheckOpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_ending is not null)
        {
            await EndedAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> RunAsync(
        SerialTerminalQueue queue,
        Func<SerialTerminalCall, Task<bool?>> work,
        CancellationToken cancellationToken
    )
    {
        bool? answer = await queue.RunAsync(work, cancellationToken).ConfigureAwait(false);
        if (answer is null)
        {
            await EndedAsync().ConfigureAwait(false);
        }

        return answer is true;
    }

    // Always faulted. It is called once the end has begun, so without a loss the terminal was disposed.
    private Task EndedAsync() =>
        _lost is { } lost && !_isDisposed
            ? lost
            : Task.FromException(new ObjectDisposedException(typeof(SerialTerminal).FullName));

    // Asks the driver. A probe that fails is the loss of the port.
    private bool IsThere()
    {
        uint errors;
        try
        {
            errors = _device.Probe();
        }
        catch (Exception e)
        {
            Lose(e);
            return false;
        }

        bool hasOverrun = (errors & (QueueOverflow | Overrun)) != 0;
        if (!Interlocked.Exchange(ref _hasOverrun, hasOverrun) && hasOverrun)
        {
            SerialTerminalLog.Write(
                _logger,
                LogLevel.Warning,
                $"The serial port {PortName} lost received bytes before they were read."
            );
        }

        return true;
    }

    // The first loss ends the terminal. Once the end has begun this does nothing, so nobody asks whether it is the first.
    private void Lose(Exception cause)
    {
        lock (_gate)
        {
            if (_ending is not null)
            {
                return;
            }

            _loss = new RemoteConnectionException(
                $"The serial port {PortName} was lost{Describe(ErrorOf(cause))}.",
                isTransient: true,
                innerException: cause
            );
            Task lost = Task.FromException(_loss);
            // Read, so that a loss nobody asks for is no unobserved exception.
            _ = lost.Exception;
            _lost = lost;
            _ending = SerialTerminalQueue.Detach(EndAsync);
        }
    }

    // It never throws, and nothing that hangs in the driver holds it for longer than the two limits.
    private async Task EndAsync()
    {
        Task cancelling = _stop.CancelAsync();
        _output.Writer.CancelPendingFlush();
        await WaitAtMostAsync(Task.WhenAll(_writes.End(), _breaks.End(), _lines.End(), cancelling, _receiving, _watching))
            .ConfigureAwait(false);
        await WaitAtMostAsync(Task.Run(async () => await _device.DisposeAsync().ConfigureAwait(false))).ConfigureAwait(false);
        lock (_outputGate)
        {
            _isOutputOver = true;
            // Without the cause: with it the reader would not get what is still in the pipe. The reader's side is never completed,
            // for that would give what nobody has read back to the shared pool.
            _output.Writer.Complete();
        }

        if (_loss is null)
        {
            _completion.SetResult(default);
            SerialTerminalLog.Write(_logger, LogLevel.Information, $"The serial port {PortName} is closed.");
            return;
        }

        _completion.SetException(_loss);
        _ = _completion.Task.Exception;
        SerialTerminalLog.Write(
            _logger,
            LogLevel.Information,
            $"The serial port {PortName} is closed, for it was lost{Describe(ErrorOf(_loss.InnerException!))}."
        );
    }

    private async Task WaitAtMostAsync(Task work) =>
        await SettledAsync(work).WaitAsync(EndLimit, _time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    // Work that fails after nobody waits for it any more is no unobserved exception either.
    private static async Task SettledAsync(Task work) => await work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
}
