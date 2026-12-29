using System.Runtime.ExceptionServices;

namespace Darkraise.Transcoding;

/// <summary>Threads that work on the same file. When one fails, all end, and the first failure is told.</summary>
internal sealed class Crew : IDisposable
{
    private readonly CancellationToken _asked;
    private readonly CancellationTokenSource _ended;
    private readonly List<Task> _tasks = [];
    private ExceptionDispatchInfo? _failure;
    private bool _isLate;
    private bool _isDisposed;

    internal Crew(TimeSpan? maxTime, CancellationToken cancellationToken)
    {
        _asked = cancellationToken;
        _ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (maxTime is { } time)
            _ended.CancelAfter(time);
    }

    /// <summary>Ends when the work is to end, for whatever reason.</summary>
    internal CancellationToken Token => _ended.Token;

    /// <summary>Does something on a thread of its own.</summary>
    internal void Start(Action work) =>
        _tasks.Add(
            Task.Factory.StartNew(
                () =>
                {
                    try
                    {
                        work();
                    }
                    catch (Exception exception)
                    {
                        // Those that end because of another tell nothing new.
                        if (!(exception is OperationCanceledException && Token.IsCancellationRequested))
                            Interlocked.CompareExchange(ref _failure, ExceptionDispatchInfo.Capture(exception), null);
                        _ended.Cancel();
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default
            )
        );

    /// <summary>Waits for all that was started.</summary>
    /// <exception cref="TimeoutException">The time was over.</exception>
    internal void Wait()
    {
        Task.WaitAll([.. _tasks]);
        ThrowIfEnded();
    }

    /// <summary>Tells why the work has ended before it was done, if it has.</summary>
    internal void ThrowIfEnded()
    {
        _failure?.Throw();
        _asked.ThrowIfCancellationRequested();
        if (_isDisposed ? _isLate : Token.IsCancellationRequested)
            throw new TimeoutException("The time for the work was over before it was done.");
    }

    /// <summary>Ends all work, and waits for it.</summary>
    public void Dispose()
    {
        if (_isDisposed)
            return;
        // What nobody has asked for, and no failure, was the time.
        _isLate = Token.IsCancellationRequested;
        _isDisposed = true;
        _ended.Cancel();
        Task.WaitAll([.. _tasks]);
        _ended.Dispose();
    }
}
