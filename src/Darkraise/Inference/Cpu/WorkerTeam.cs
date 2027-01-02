using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// Threads that share the chunks of a job with the thread that starts it. There is one job at a time, and a chunk starts no
/// other. A job allocates nothing.
/// </summary>
/// <remarks>
/// The ticket holds the job's number in its upper half and the chunks nobody has claimed in the lower one. A chunk is claimed by
/// exchanging the whole ticket, so a late thread never gets a chunk of another job, and a job cannot end, nor its fields change,
/// while a claimed chunk runs. A thread that the system has stopped delays nobody unless it holds a chunk.
/// </remarks>
internal sealed unsafe class WorkerTeam : IDisposable
{
    private const int MicrosecondsBeforeSleep = 50;
    private const int SpinsBeforeYield = 2000;

    private static readonly long TicksBeforeSleep = Stopwatch.Frequency * MicrosecondsBeforeSleep / 1_000_000;

    private readonly Worker[] _workers;
    private Shared _shared;
    private delegate* <void*, int, int, void> _body;
    private void* _arguments;
    private int _chunks;
    private int _threads;
    private Exception? _failure;
    private bool _stopped;

    /// <param name="threads">The threads of a job at most, the caller's included.</param>
    internal WorkerTeam(int threads)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threads, 1);
        Threads = threads;
        _workers = new Worker[threads - 1];
        for (int i = 0; i < _workers.Length; i++)
            _workers[i] = new Worker(this, i + 1);
        foreach (Worker worker in _workers)
            worker.Thread.Start();
    }

    internal int Threads { get; }

    /// <summary>
    /// Runs every chunk and comes back when the last one is done. After an exception the chunks that have not begun are left
    /// out, and it is thrown here again.
    /// </summary>
    /// <param name="chunks">How many chunks there are.</param>
    /// <param name="threads">The most threads that take part.</param>
    /// <param name="body">Gets the arguments, the number of the chunk, and that of the thread, which is below
    /// <paramref name="threads"/> and at work on one chunk at a time.</param>
    /// <param name="arguments">What the body needs; it has to stay until this method returns.</param>
    internal void Run(int chunks, int threads, delegate* <void*, int, int, void> body, void* arguments)
    {
        ObjectDisposedException.ThrowIf(_stopped, this);
        threads = Math.Min(threads, Threads);
        if (threads <= 1 || chunks <= 1)
        {
            for (int chunk = 0; chunk < chunks; chunk++)
                body(arguments, chunk, 0);
            return;
        }

        _body = body;
        _arguments = arguments;
        _chunks = chunks;
        _threads = threads;
        _shared.Unfinished = chunks;
        uint job = (uint)(_shared.Ticket >>> 32) + 1;
        Interlocked.Exchange(ref _shared.Ticket, (long)job << 32 | (uint)chunks);

        int helpers = Math.Min(threads, chunks) - 1;
        for (int i = 0; i < helpers; i++)
            _workers[i].Wake();

        Drain(0);
        for (int spins = 0; Volatile.Read(ref _shared.Unfinished) != 0; spins++)
        {
            if (spins < SpinsBeforeYield)
                Thread.SpinWait(4);
            else
                Thread.Yield();
        }

        if (_failure is { } failure)
        {
            _failure = null;
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    public void Dispose()
    {
        if (_stopped)
            return;
        Volatile.Write(ref _stopped, true);
        Interlocked.MemoryBarrier();
        foreach (Worker worker in _workers)
            worker.Wake();
        foreach (Worker worker in _workers)
        {
            worker.Thread.Join();
            worker.Dispose();
        }
    }

    // The ticket is read before the number of threads: when that belongs to a newer job, the ticket is outdated, and claiming
    // with it fails.
    private bool TryPeek(int thread, out long ticket)
    {
        ticket = Volatile.Read(ref _shared.Ticket);
        return (uint)ticket != 0 && thread < Volatile.Read(ref _threads);
    }

    private void Drain(int thread)
    {
        while (TryPeek(thread, out long ticket))
        {
            if (Interlocked.CompareExchange(ref _shared.Ticket, ticket - 1, ticket) != ticket)
                continue;
            if (Volatile.Read(ref _failure) is null)
            {
                try
                {
                    _body(_arguments, _chunks - (int)(uint)ticket, thread);
                }
                catch (Exception e)
                {
                    Interlocked.CompareExchange(ref _failure, e, null);
                }
            }

            Interlocked.Decrement(ref _shared.Unfinished);
        }
    }

    // Each field that all threads write has a cache line of its own.
    [StructLayout(LayoutKind.Explicit, Size = 192)]
    private struct Shared
    {
        [FieldOffset(64)]
        internal long Ticket;

        [FieldOffset(128)]
        internal int Unfinished;
    }

    private sealed class Worker : IDisposable
    {
        private readonly WorkerTeam _team;
        private readonly int _number;
        private readonly SemaphoreSlim _wake = new(0);
        private int _asleep;

        internal Worker(WorkerTeam team, int number)
        {
            _team = team;
            _number = number;
            Thread = new Thread(Work) { IsBackground = true, Name = $"Darkraise inference {number}" };
        }

        internal Thread Thread { get; }

        // Whoever takes the mark back decides: the one that wakes releases once, and the worker waits once. Both sides write
        // before they read what the other writes, with a full fence between, so no wake is lost.
        internal void Wake()
        {
            if (Volatile.Read(ref _asleep) != 0 && Interlocked.Exchange(ref _asleep, 0) != 0)
                _wake.Release();
        }

        public void Dispose() => _wake.Dispose();

        private void Work()
        {
            long idleSince = Stopwatch.GetTimestamp();
            while (!Volatile.Read(ref _team._stopped))
            {
                if (_team.TryPeek(_number, out _))
                {
                    _team.Drain(_number);
                    idleSince = Stopwatch.GetTimestamp();
                }
                else if (Stopwatch.GetTimestamp() - idleSince < TicksBeforeSleep)
                {
                    Thread.SpinWait(8);
                }
                else
                {
                    Sleep();
                    idleSince = Stopwatch.GetTimestamp();
                }
            }
        }

        private void Sleep()
        {
            Interlocked.Exchange(ref _asleep, 1);
            bool isWanted = _team.TryPeek(_number, out _) || Volatile.Read(ref _team._stopped);
            if (!isWanted || Interlocked.Exchange(ref _asleep, 0) == 0)
                _wake.Wait();
        }
    }
}
