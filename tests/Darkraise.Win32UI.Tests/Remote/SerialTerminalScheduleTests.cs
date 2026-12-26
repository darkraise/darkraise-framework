using System.ComponentModel;
using System.Runtime.InteropServices;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;
using Microsoft.Extensions.Time.Testing;

namespace Darkraise.Win32UI.Tests.Remote;

// All that a terminal can do at once: what the other tests show one by one has to hold in any order too.
public sealed class SerialTerminalScheduleTests
{
    [Fact(Timeout = 60_000)]
    public async Task No_schedule_breaks_a_rule()
    {
        const int Seeds = 60;
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var broken = new List<string>();
        for (int seed = 1; seed <= Seeds; seed++)
        {
            // Everything of a schedule that hangs ends with this.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await SerialSchedule.RunAsync(seed, limit.Token);
            }
            catch (Exception e)
            {
                broken.Add($"Seed {seed}: {e}");
                if (limit.IsCancellationRequested)
                {
                    // A few more like it, and the test would be over before it could name a seed.
                    break;
                }
            }
        }

        Assert.Empty(broken);
    }
}

/// <summary>
/// Writers, one that sends breaks and sets lines, and a reader, whose calls are cancelled now and then, over a driver that takes
/// its time, until the port is lost or the terminal is disposed. All that is chosen comes from the seed.
/// </summary>
internal sealed class SerialSchedule
{
    private const int Writers = 3;
    private const int WritesEach = 12;
    private const int Breaks = 10;

    // Each write is a run of one byte of its own, from here on. What a caller has back is filled with 0, which nobody writes.
    private const byte FirstMark = 1;

    private readonly CancellationToken _token;
    private readonly FakeTimeProvider _clock = new();
    private readonly ScheduledDevice _device;
    private readonly bool _isToBeLost;
    private readonly int[] _lengths = new int[Writers * WritesEach];
    private readonly bool[] _isAccepted = new bool[Writers * WritesEach];
    private readonly bool[] _isCancelled = new bool[Writers * WritesEach];
    private readonly List<byte> _read = [];
    private readonly List<string> _lines = [];
    private readonly List<RemoteConnectionException> _losses = [];
    private int _breaks;
    private volatile bool _isDisposing;

    // The terminal closes the device.
    private SerialSchedule(ScheduledDevice device, bool isToBeLost, CancellationToken token)
    {
        _token = token;
        _isToBeLost = isToBeLost;
        _device = device;
    }

    // What stood still when the limit ran out.
    private string? Hanging { get; set; }

    public static async Task RunAsync(int seed, CancellationToken token)
    {
        var random = new Random(seed);
        bool isToBeLost = random.Next(2) == 0;
        var schedule = new SerialSchedule(new ScheduledDevice(random, isToBeLost, token), isToBeLost, token);
        try
        {
            await schedule.RunAsync(random).WaitAsync(token);
        }
        catch (OperationCanceledException e) when (token.IsCancellationRequested)
        {
            throw new TimeoutException(schedule.Hanging, e);
        }
    }

    public static async Task PauseAsync(int turns)
    {
        for (int i = 0; i < turns; i++)
        {
            await Task.Yield();
        }
    }

    private async Task RunAsync(Random random)
    {
        var terminal = new SerialTerminal(_device, new SerialTerminalOptions("COM3"), _clock);
        int disposesAfter = random.Next(3) == 0 ? random.Next(2_000) : -1;
        string step = "calls";
        Random[] sources = [.. Enumerable.Range(0, Writers + 2).Select(_ => new Random(random.Next()))];
        Task ticking = Task.Run(TickAsync, _token);
        Task reading = Task.Run(() => ReadAsync(terminal, sources[0]), _token);
        Task breaking = Task.Run(() => BreakAsync(terminal, sources[1]), _token);
        Task writing = Task.WhenAll(
            Enumerable.Range(0, Writers).Select(i => Task.Run(() => WriteAsync(terminal, i, sources[2 + i]), _token))
        );
        Task calling = Task.WhenAll(writing, breaking);
        using CancellationTokenRegistration hanging = _token.Register(() =>
            Hanging =
                $"It hung at '{step}', to be lost: {_isToBeLost}, disposed after {disposesAfter}, read {ReadSoFar()} of "
                + $"{_device.Total}, writing {writing.Status}, breaking {breaking.Status}, reading {reading.Status}, ticking "
                + $"{ticking.Status}, completion {terminal.Completion.Status}, {_device.Describe()}"
        );
        if (disposesAfter >= 0)
        {
            await PauseAsync(disposesAfter);
        }
        else if (_isToBeLost)
        {
            // It shows without a call and without a reader.
            await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(_token));
            await reading;
        }
        else
        {
            // Nothing cuts it short, so all that the port has received can be read.
            await calling;
            while (ReadSoFar() < _device.Total)
            {
                await Task.Delay(1, _token);
            }
        }

        step = "disposal";
        _isDisposing = true;
        await Task.WhenAll(terminal.DisposeAsync().AsTask(), terminal.DisposeAsync().AsTask()).WaitAsync(_token);
        step = "end";
        await Task.WhenAll(calling, reading, ticking);
        await CheckEndAsync(terminal);
        CheckReceived();
        CheckSent();
        CheckBreaksAndLines();
    }

    // The clock goes on until the end begins. From then on it stands, for no driver hangs here: the end has to come without the
    // help of its limits, and a limit that runs out would hide what it waits for.
    private async Task TickAsync()
    {
        while (!_isDisposing && !_device.HasShownLoss)
        {
            _token.ThrowIfCancellationRequested();
            _clock.Advance(TimeSpan.FromMilliseconds(25));
            await PauseAsync(4);
        }
    }

    // Up to three at a time, called one behind the other.
    private async Task WriteAsync(SerialTerminal terminal, int writer, Random random)
    {
        for (int i = 0; i < WritesEach; )
        {
            var sending = new List<Task<bool>>();
            for (int batch = random.Next(1, 4); batch > 0 && i < WritesEach; batch--, i++)
            {
                int length = random.Next(4) == 0 ? random.Next(1, 20_000) : random.Next(1, 400);
                int cancelsAfter = random.Next(3) == 0 ? random.Next(12) : -1;
                sending.Add(SendAsync(terminal, (writer * WritesEach) + i, length, cancelsAfter));
            }

            bool[] goesOn = await Task.WhenAll(sending);
            if (goesOn.Contains(false))
            {
                return;
            }
        }
    }

    // Whether the terminal goes on.
    private async Task<bool> SendAsync(SerialTerminal terminal, int number, int length, int cancelsAfter)
    {
        byte[] data = new byte[length];
        Array.Fill(data, (byte)(FirstMark + number));
        _lengths[number] = length;
        using var cancel = new CancellationTokenSource();
        try
        {
            Task write = terminal.WriteAsync(data, cancel.Token).AsTask();
            if (cancelsAfter >= 0)
            {
                await PauseAsync(cancelsAfter);
                _isCancelled[number] = true;
                await cancel.CancelAsync();
            }

            await write;
            _isAccepted[number] = true;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception e) when (IsEnd(e))
        {
            return false;
        }
        finally
        {
            Array.Clear(data);
        }

        return true;
    }

    private async Task BreakAsync(SerialTerminal terminal, Random random)
    {
        for (int i = 0; i < Breaks; i++)
        {
            using var cancel = new CancellationTokenSource();
            try
            {
                bool active = random.Next(2) == 0;
                await terminal.SetDtrAsync(active, _token);
                _lines.Add(active ? "DTR on" : "DTR off");

                Task<bool> sending = terminal.SendBreakAsync(TimeSpan.FromMilliseconds(random.Next(400)), cancel.Token).AsTask();
                if (random.Next(3) == 0)
                {
                    await PauseAsync(random.Next(12));
                    await cancel.CancelAsync();
                }

                Assert.True(await sending, "The device has a break.");
                _breaks++;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception e) when (IsEnd(e))
            {
                return;
            }
        }
    }

    private async Task ReadAsync(SerialTerminal terminal, Random random)
    {
        byte[] buffer = new byte[random.Next(16, 40_000)];
        // Now and then so late that the terminal has 1 MiB for it, where the port receives as much.
        await PauseAsync(random.Next(3) == 0 ? random.Next(5_000) : 0);
        while (true)
        {
            using var cancel = new CancellationTokenSource();
            try
            {
                Task<int> pending = terminal.ReadAsync(buffer, cancel.Token).AsTask();
                if (random.Next(8) == 0)
                {
                    await PauseAsync(1);
                    await cancel.CancelAsync();
                }

                int read = await pending;
                Assert.True(read > 0, "A read of a serial port gave 0.");
                lock (_read)
                {
                    _read.AddRange(buffer.AsSpan(0, read));
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception e) when (IsEnd(e))
            {
                if (e is RemoteConnectionException)
                {
                    // The loss comes behind all that was received.
                    Assert.Equal(_device.Received, ReadSoFar());
                }

                return;
            }
        }
    }

    private int ReadSoFar()
    {
        lock (_read)
        {
            return _read.Count;
        }
    }

    // Whether a call may end so by now.
    private bool IsEnd(Exception e)
    {
        if (e is ObjectDisposedException)
        {
            return _isDisposing;
        }

        if (e is RemoteConnectionException loss && _device.HasShownLoss)
        {
            lock (_losses)
            {
                _losses.Add(loss);
            }

            return true;
        }

        return false;
    }

    // One loss for all, and nothing works any more.
    private async Task CheckEndAsync(SerialTerminal terminal)
    {
        Assert.True(terminal.Completion.IsCompleted, "The terminal has no end after its disposal.");
        Exception? end = await Record.ExceptionAsync(() => terminal.Completion);
        Assert.All(_losses, loss => Assert.Same(end, loss));
        Assert.True(end is null || _device.HasShownLoss, $"The port was lost although it is there: {end}");
        Assert.Equal(1, _device.Closes);
        Assert.Empty(_device.Faults);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => terminal.ReadAsync(new byte[1], _token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => terminal.WriteAsync(new byte[1], _token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => terminal.SendBreakAsync(TimeSpan.Zero, _token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => terminal.SetDtrAsync(true, _token).AsTask());
    }

    // In its order and without a gap. That nothing is missing at the end, the reader and the schedule have seen already.
    private void CheckReceived() =>
        Assert.True(
            _device.Source.AsSpan().StartsWith(CollectionsMarshal.AsSpan(_read)),
            "What was read is not what the port has received."
        );

    // The driver had each write in one piece and those of each writer in their order, and an accepted one whole. One is cut only
    // where it was cancelled or the terminal has ended.
    private void CheckSent()
    {
        int[] arrived = new int[_lengths.Length];
        int[] last = [-1, -1, -1];
        ReadOnlySpan<byte> rest = CollectionsMarshal.AsSpan(_device.Sent);
        while (!rest.IsEmpty)
        {
            byte mark = rest[0];
            int number = mark - FirstMark;
            Assert.True(number >= 0 && number < _lengths.Length, $"The driver was given {mark}, and nobody wrote that.");
            (int writer, int index) = Math.DivRem(number, WritesEach);
            Assert.True(
                index > last[writer],
                $"Write {index} of writer {writer} came behind write {last[writer]}, or in two pieces."
            );
            last[writer] = index;
            int end = rest.IndexOfAnyExcept(mark);
            arrived[number] = end < 0 ? rest.Length : end;
            rest = rest[arrived[number]..];
        }

        for (int number = 0; number < _lengths.Length; number++)
        {
            Assert.True(arrived[number] <= _lengths[number], $"Write {number} was sent twice, in part or whole.");
            Assert.True(!_isAccepted[number] || arrived[number] == _lengths[number], $"Write {number} was accepted and cut.");
            Assert.True(
                _isAccepted[number] || _isCancelled[number] || _isDisposing || _device.HasShownLoss,
                $"Write {number} was refused without a reason."
            );
        }
    }

    private void CheckBreaksAndLines()
    {
        Assert.True(_device.Breaks >= _breaks, "A break was reported and not sent.");
        // One more may have reached the driver when the end took its caller away.
        Assert.Equal(_lines, _device.Lines.Take(_lines.Count));
        Assert.True(_device.Lines.Count <= _lines.Count + 1, "A line was set that nobody has asked for.");
    }
}

/// <summary>
/// A driver that takes its time, gives out what it has received in parts of any length, and may lose its port. It notes what no
/// driver may be asked: two reads or two writes at once, a break in a break, or a call after the close or beside it.
/// </summary>
internal sealed class ScheduledDevice : ISerialDevice
{
    private const int LongestRead = 4096;

    private readonly Lock _gate = new();
    private readonly Random _reads;
    private readonly Random _writes;
    private readonly CancellationToken _limit;
    private readonly TaskCompletionSource _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<string> _faults = [];

    // How many bytes the port receives before it is gone, or -1.
    private readonly int _lostAfter;

    // Whether only the question for the port shows that it is gone, while a read and a write wait for ever.
    private readonly bool _isSilent;
    private int _received;
    private bool _isReading;
    private bool _isWriting;
    private bool _isBreaking;
    private volatile bool _hasShownLoss;

    public ScheduledDevice(Random random, bool isToBeLost, CancellationToken limit)
    {
        _limit = limit;
        _reads = new Random(random.Next());
        _writes = new Random(random.Next());
        // Some more than the terminal keeps unread.
        Source = new byte[random.Next(3) == 0 ? random.Next(1_100_000, 1_600_000) : random.Next(1, 100_000)];
        random.NextBytes(Source);
        _lostAfter = isToBeLost ? random.Next(Source.Length) : -1;
        _isSilent = random.Next(2) == 0;
    }

    /// <summary>All that the port receives when nothing ends it.</summary>
    public byte[] Source { get; }

    public int Total => Source.Length;

    /// <summary>How much of it the terminal was given.</summary>
    public int Received => Volatile.Read(ref _received);

    /// <summary>What the driver has taken, also of writes that were cancelled in it.</summary>
    public List<byte> Sent { get; } = [];

    public List<string> Lines { get; } = [];

    public int Breaks { get; private set; }

    public int Closes { get; private set; }

    /// <summary>What it was asked that no driver may be.</summary>
    public IReadOnlyList<string> Faults => _faults;

    /// <summary>Whether a call has failed because the port is gone, from which the terminal knows it.</summary>
    public bool HasShownLoss => _hasShownLoss;

    public string Describe() =>
        $"received {Received}, lost after {_lostAfter}: {_lost.Task.IsCompleted}, silent {_isSilent}, shown {HasShownLoss}, "
        + $"reading {_isReading}, writing {_isWriting}, in a break {_isBreaking}, closed {Closes}";

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        Enter(ref _isReading, "read");
        try
        {
            await SerialSchedule.PauseAsync(_reads.Next(4));
            if (_reads.Next(30) == 0)
            {
                return 0;
            }

            if (_received >= _lostAfter && _lostAfter >= 0)
            {
                _lost.TrySetResult();
                try
                {
                    await FailAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (_received < Source.Length && _reads.Next(2) == 0)
                {
                    // Some drivers give the last bytes only now, together with the end of the read.
                }
            }

            if (_received == Source.Length)
            {
                await WaitAsync(cancellationToken);
            }

            // It has them also when it is cancelled by now, as a driver that was just done.
            int length = Math.Min(Math.Min(_reads.Next(1, LongestRead + 1), buffer.Length), Source.Length - _received);
            Source.AsSpan(_received, length).CopyTo(buffer.Span);
            Volatile.Write(ref _received, _received + length);
            return length;
        }
        finally
        {
            Leave(ref _isReading);
        }
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        Enter(ref _isWriting, "write");
        try
        {
            int kind = _writes.Next(4);
            await SerialSchedule.PauseAsync(_writes.Next(12));
            if (_lost.Task.IsCompleted)
            {
                await FailAsync(cancellationToken);
            }

            bool isCut = cancellationToken.IsCancellationRequested && kind != 0;
            // A driver reads the memory for as long as it has the write, and may have taken a part of one that it gives up.
            byte[] taken = data[..(isCut ? _writes.Next(data.Length) : data.Length)].ToArray();
            lock (_gate)
            {
                Sent.AddRange(taken);
            }

            if (isCut)
            {
                throw kind == 1 ? new Win32Exception(1) : new OperationCanceledException(cancellationToken);
            }
        }
        finally
        {
            Leave(ref _isWriting);
        }
    }

    public uint Probe()
    {
        ThrowIfLost("probe", _lost.Task.IsCompleted);
        return 0;
    }

    public void SetBreak(bool active)
    {
        // Asked once, for the port may go at any time: a break that fails has not begun, and one that works has.
        bool isLost = _lost.Task.IsCompleted;
        lock (_gate)
        {
            if (_isBreaking == active)
            {
                _faults.Add(active ? "a break in a break" : "the end of no break");
            }

            // Also where it fails: one that has not begun is not ended either.
            _isBreaking = active && !isLost;
            Breaks += _isBreaking ? 1 : 0;
        }

        ThrowIfLost("break", isLost);
    }

    public void SetDtr(bool active)
    {
        ThrowIfLost("line", _lost.Task.IsCompleted);
        lock (_gate)
        {
            Lines.Add(active ? "DTR on" : "DTR off");
        }
    }

    public void SetRts(bool active) => throw new NotSupportedException();

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            Closes++;
            if (_isReading || _isWriting || _isBreaking)
            {
                _faults.Add($"a close beside a read ({_isReading}), a write ({_isWriting}) or a break ({_isBreaking})");
            }
        }

        return ValueTask.CompletedTask;
    }

    private void Enter(ref bool isRunning, string call)
    {
        lock (_gate)
        {
            if (isRunning || Closes > 0)
            {
                _faults.Add($"a {call} beside another or after the close");
            }

            isRunning = true;
        }
    }

    private void Leave(ref bool isRunning)
    {
        lock (_gate)
        {
            isRunning = false;
        }
    }

    private void ThrowIfLost(string call, bool isLost)
    {
        lock (_gate)
        {
            if (Closes > 0)
            {
                _faults.Add($"a {call} after the close");
            }
        }

        if (isLost)
        {
            // A break or a line that fails is no loss yet, but the question that follows it is.
            _hasShownLoss = true;
            throw new Win32Exception(22);
        }
    }

    private async Task FailAsync(CancellationToken cancellationToken)
    {
        if (_isSilent)
        {
            await WaitAsync(cancellationToken);
        }

        _hasShownLoss = true;
        throw new Win32Exception(31);
    }

    // For what never comes.
    private async Task WaitAsync(CancellationToken cancellationToken)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _limit);
        await Task.Delay(Timeout.InfiniteTimeSpan, either.Token);
    }
}
