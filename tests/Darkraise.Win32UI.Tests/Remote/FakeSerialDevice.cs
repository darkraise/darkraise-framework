using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Channels;
using Darkraise.Logging;
using Darkraise.Win32UI.Remote;
using Microsoft.Extensions.Time.Testing;

namespace Darkraise.Win32UI.Tests.Remote;

/// <summary>
/// The driver of a serial port, played by a test. A call that hangs does so until <see cref="LetGo"/>, and for no longer than
/// <see cref="SerialTestPort.Limit"/>, so that none outlives its test.
/// </summary>
internal sealed class FakeSerialDevice : ISerialDevice
{
    /// <summary>An async local of the caller, which no call of the driver may see.</summary>
    public static readonly AsyncLocal<string?> CallersLocal = new();

    private readonly Lock _gate = new();
    private readonly Channel<Func<byte[]>> _incoming = Channel.CreateUnbounded<Func<byte[]>>();
    private readonly SemaphoreSlim _writes = new(0);
    private readonly ManualResetEventSlim _letGo = new();
    private readonly List<string> _calls = [];
    private readonly List<byte> _sent = [];
    private readonly List<int> _pieces = [];
    private int _reads;
    private int _probes;
    private int _cancelledReads;

    /// <summary>Breaks, lines, writes and the close, in the order they came.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>The bytes of the writes that have completed.</summary>
    public byte[] Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    /// <summary>How long each write was that has completed.</summary>
    public IReadOnlyList<int> Pieces
    {
        get
        {
            lock (_gate)
            {
                return [.. _pieces];
            }
        }
    }

    public int Reads => Volatile.Read(ref _reads);

    public int CancelledReads => Volatile.Read(ref _cancelledReads);

    public int Probes => Volatile.Read(ref _probes);

    public bool HasSeenCallersLocal { get; private set; }

    /// <summary>The line errors that each probe reports.</summary>
    public uint LineErrors { get; set; }

    public int? ProbeError { get; set; }

    public int? BreakError { get; set; }

    public int? ClearBreakError { get; set; }

    public int? LineError { get; set; }

    public Exception? WriteFailure { get; set; }

    public Exception? CloseFailure { get; set; }

    /// <summary>What a read brings that is cancelled, as when a driver gives the last bytes together with the end.</summary>
    public byte[]? BroughtByCancelledRead { get; set; }

    /// <summary>Whether reads and writes go on when they are cancelled.</summary>
    public bool IgnoresTokens { get; set; }

    /// <summary>Whether each write waits for <see cref="FinishWrite"/>.</summary>
    public bool HoldsWrites { get; set; }

    /// <summary>The one of <see cref="Calls"/> that blocks its thread.</summary>
    public string? HangingCall { get; set; }

    public void Receive(params byte[] bytes) => _incoming.Writer.TryWrite(() => bytes);

    public void ReceiveNothing() => _incoming.Writer.TryWrite(() => []);

    public void FailRead(Exception failure) => _incoming.Writer.TryWrite(() => throw failure);

    public void FinishWrite() => _writes.Release();

    /// <summary>Ends the call that hangs. No later one does.</summary>
    public void Resume()
    {
        HangingCall = null;
        _letGo.Set();
    }

    /// <summary>
    /// Ends every call that hangs or waits, and those that come later at once. The read then fails, so this is for the end of a
    /// test.
    /// </summary>
    public void LetGo()
    {
        Resume();
        HoldsWrites = false;
        _writes.Release(1000);
        _incoming.Writer.TryComplete();
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        NoteContext();
        Interlocked.Increment(ref _reads);
        byte[] received;
        try
        {
            Func<byte[]> next = await _incoming.Reader.ReadAsync(IgnoresTokens ? CancellationToken.None : cancellationToken);
            received = next();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Interlocked.Increment(ref _cancelledReads);
            if (BroughtByCancelledRead is null)
            {
                throw;
            }

            received = BroughtByCancelledRead;
        }

        received.CopyTo(buffer);
        return received.Length;
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        Enter("write");
        if (HoldsWrites)
        {
            try
            {
                await _writes.WaitAsync(IgnoresTokens ? CancellationToken.None : cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Enter("write cancelled");
                throw;
            }
        }

        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        // Read only now, as a driver does that still has the memory of a write it holds.
        byte[] sent = data.ToArray();
        lock (_gate)
        {
            _sent.AddRange(sent);
            _pieces.Add(sent.Length);
        }
    }

    public uint Probe()
    {
        NoteContext();
        int? error = ProbeError;
        uint errors = LineErrors;
        Interlocked.Increment(ref _probes);
        ThrowIf(error);
        return errors;
    }

    public void SetBreak(bool active)
    {
        Enter(active ? "break on" : "break off");
        ThrowIf(active ? BreakError : ClearBreakError);
    }

    public void SetDtr(bool active)
    {
        Enter(active ? "DTR on" : "DTR off");
        ThrowIf(LineError);
    }

    public void SetRts(bool active)
    {
        Enter(active ? "RTS on" : "RTS off");
        ThrowIf(LineError);
    }

    public ValueTask DisposeAsync()
    {
        Enter("close");
        return CloseFailure is null ? ValueTask.CompletedTask : ValueTask.FromException(CloseFailure);
    }

    private static void ThrowIf(int? error)
    {
        if (error is { } number)
        {
            throw new Win32Exception(number);
        }
    }

    private void Enter(string call)
    {
        NoteContext();
        lock (_gate)
        {
            _calls.Add(call);
        }

        if (HangingCall == call)
        {
            _letGo.Wait(SerialTestPort.Limit);
        }
    }

    private void NoteContext()
    {
        if (CallersLocal.Value is not null)
        {
            HasSeenCallersLocal = true;
        }
    }
}

/// <summary>A clock that stands still, and knows which timers were asked of it.</summary>
internal sealed class SerialTestClock : FakeTimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<TimeSpan> _armed = [];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = base.CreateTimer(callback, state, dueTime, period);
        lock (_gate)
        {
            _armed.Add(dueTime);
        }

        return timer;
    }

    /// <summary>Waits until a timer of this length is asked for, and lets the time pass. Each timer counts once.</summary>
    public Task PassAsync(TimeSpan time) => SerialTestPort.EventuallyAsync(() => TryPass(time));

    /// <summary>Waits for the work, and lets a second pass whenever somebody waits for one.</summary>
    public Task RunUntilAsync(Task work) =>
        SerialTestPort.EventuallyAsync(() =>
        {
            TryPass(TimeSpan.FromSeconds(1));
            return work.IsCompleted;
        });

    private bool TryPass(TimeSpan time)
    {
        lock (_gate)
        {
            if (!_armed.Remove(time))
            {
                return false;
            }
        }

        Advance(time);
        return true;
    }
}

/// <summary>A logger that keeps its lines, or throws.</summary>
internal sealed class SerialTestLogger : ISimpleLogger
{
    private readonly ConcurrentQueue<string> _lines = new();

    public string CategoryName => "Serial";

    public bool ThrowsWhenAsked { get; set; }

    public bool ThrowsWhenWritten { get; set; }

    public Action<string>? OnWritten { get; set; }

    /// <summary>The lines so far, each as its level and its text.</summary>
    public IReadOnlyList<string> Lines => [.. _lines];

    public bool IsEnabled(LogLevel level) => ThrowsWhenAsked ? throw new IOException("The disk is full.") : true;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        if (ThrowsWhenWritten)
        {
            throw new IOException("The disk is full.");
        }

        OnWritten?.Invoke(message);
        _lines.Enqueue($"{level}: {message}");
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => throw new NotSupportedException();
}

/// <summary>
/// A serial terminal over a driver and a clock that a test plays. To dispose it lets go of all that the driver holds, also when
/// the test has failed.
/// </summary>
internal sealed class SerialTestPort : IAsyncDisposable
{
    /// <summary>How long a test waits for what must happen, in real time.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2);

    public SerialTestPort(Action<SerialTerminalOptions>? configure = null)
    {
        var options = new SerialTerminalOptions("COM3") { Logger = Log };
        configure?.Invoke(options);
        Terminal = new SerialTerminal(Device, options, Clock);
    }

    public FakeSerialDevice Device { get; } = new();

    public SerialTestClock Clock { get; } = new();

    public SerialTestLogger Log { get; } = new();

    public SerialTerminal Terminal { get; }

    public static byte[] Pattern(int length)
    {
        byte[] bytes = new byte[length];
        new Random(20261223).NextBytes(bytes);
        return bytes;
    }

    public static async Task EventuallyAsync(Func<bool> condition)
    {
        long start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (Stopwatch.GetElapsedTime(start) > Limit)
            {
                throw new TimeoutException("What the test waits for did not happen.");
            }

            await Task.Delay(2);
        }
    }

    /// <summary>
    /// Loses the port by a probe that fails, and waits until the terminal has ended. The clock stands meanwhile, so the end has
    /// to come without a limit that runs out: for a driver that hangs there is <see cref="LoseHangingAsync"/>.
    /// </summary>
    public async Task LoseAsync(int error)
    {
        Device.ProbeError = error;
        Clock.Advance(ProbeInterval);
        await EventuallyAsync(() => Terminal.Completion.IsCompleted);
    }

    /// <summary>The same with a driver that does not let go, which the terminal leaves once its limits have passed.</summary>
    public async Task LoseHangingAsync(int error)
    {
        Device.ProbeError = error;
        Clock.Advance(ProbeInterval);
        await EndedAsync();
    }

    public Task EndedAsync() => Clock.RunUntilAsync(Terminal.Completion);

    public Task CalledAsync(string call) => EventuallyAsync(() => Device.Calls.Contains(call));

    public async ValueTask DisposeAsync()
    {
        Device.LetGo();
        await Clock.RunUntilAsync(Terminal.DisposeAsync().AsTask());
    }
}

/// <summary>Memory whose owner has taken it back.</summary>
internal sealed class BrokenMemory(int length) : MemoryManager<byte>
{
    // The base makes a span for it, which fails here, so the length is given.
    public override Memory<byte> Memory => CreateMemory(length);

    public override Span<byte> GetSpan() => throw new NotSupportedException();

    public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

    public override void Unpin() => throw new NotSupportedException();

    protected override void Dispose(bool disposing) { }
}
