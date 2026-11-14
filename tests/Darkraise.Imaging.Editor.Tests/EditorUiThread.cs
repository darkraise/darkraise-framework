using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Xunit.Sdk;
using Xunit.v3;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// The single-threaded synchronization context of one <see cref="EditorUiThread"/>: posts queue in order and run on
/// that thread, as production's message loop runs them.
/// </summary>
public sealed class EditorUiContext : SynchronizationContext
{
    private readonly object _gate = new();
    private readonly Queue<WorkItem> _queue = new();
    private readonly List<Exception> _faults = [];
    private int _threadId;
    private int _droppedPosts;
    private bool _bodyDone;
    private bool _working;
    private bool _closed;

    public bool IsOnUiThread => Environment.CurrentManagedThreadId == Volatile.Read(ref _threadId);

    public int DroppedPosts => Volatile.Read(ref _droppedPosts);

    public void PostOrRun(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsOnUiThread)
        {
            action();
        }
        else
        {
            Post(static state => ((Action)state!)(), action);
        }
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        lock (_gate)
        {
            if (_closed)
            {
                _droppedPosts++;
                return;
            }

            _queue.Enqueue(new WorkItem(d, state, null));
            Monitor.Pulse(_gate);
        }
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (IsOnUiThread)
        {
            d(state);
            return;
        }

        using var done = new ManualResetEventSlim();
        ExceptionDispatchInfo? error = null;
        var abandoned = false;
        lock (_gate)
        {
            if (_closed)
            {
                throw Closed();
            }

            _queue.Enqueue(
                new WorkItem(
                    _ =>
                    {
                        try
                        {
                            d(state);
                        }
                        catch (Exception ex)
                        {
                            error = ExceptionDispatchInfo.Capture(ex);
                        }
                        finally
                        {
                            done.Set();
                        }
                    },
                    null,
                    () =>
                    {
                        abandoned = true;
                        done.Set();
                    }
                )
            );
            Monitor.Pulse(_gate);
        }

        done.Wait();
        if (abandoned)
        {
            throw Closed();
        }

        error?.Throw();
    }

    public override SynchronizationContext CreateCopy() => this;

    internal void Attach() => Volatile.Write(ref _threadId, Environment.CurrentManagedThreadId);

    internal void SetWorking(bool working)
    {
        lock (_gate)
        {
            _working = working;
        }
    }

    internal void MarkBodyDone()
    {
        lock (_gate)
        {
            _bodyDone = true;
            Monitor.Pulse(_gate);
        }
    }

    internal Exception[] Faults()
    {
        lock (_gate)
        {
            return [.. _faults];
        }
    }

    /// <summary>
    /// Runs posted callbacks in order, recording what they throw, until the body has completed and the queue is empty
    /// (true) or the watchdog closed the context (false).
    /// </summary>
    internal bool Pump()
    {
        while (true)
        {
            WorkItem item;
            lock (_gate)
            {
                while (_queue.Count == 0 && !_bodyDone && !_closed)
                {
                    Monitor.Wait(_gate);
                }

                if (_closed)
                {
                    return false;
                }

                if (_queue.Count == 0)
                {
                    _closed = true;
                    return true;
                }

                item = _queue.Dequeue();
                _working = true;
            }

            try
            {
                item.Callback(item.State);
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _faults.Add(ex);
                }
            }
            finally
            {
                SetWorking(false);
            }
        }
    }

    /// <summary>
    /// Closes the context for the watchdog unless the thread already finished: returns what the thread was doing and
    /// the faults recorded so far, and releases every queued <see cref="Send"/> waiter.
    /// </summary>
    internal (string State, Exception[] Faults)? TryTimeOut()
    {
        WorkItem[] abandoned;
        (string State, Exception[] Faults) result;
        lock (_gate)
        {
            if (_closed)
            {
                return null;
            }

            _closed = true;
            var state =
                !_working ? "idle"
                : _bodyDone ? "draining"
                : "inside a callback";
            result = (state, [.. _faults]);
            abandoned = [.. _queue];
            _queue.Clear();
            _droppedPosts += abandoned.Count(item => item.Abandon is null);
            Monitor.Pulse(_gate);
        }

        foreach (var item in abandoned)
        {
            item.Abandon?.Invoke();
        }

        return result;
    }

    private static InvalidOperationException Closed() =>
        new("The editor UI thread has exited or timed out; nothing can be sent to it.");

    private readonly record struct WorkItem(SendOrPostCallback Callback, object? State, Action? Abandon);
}

/// <summary>
/// One test's UI thread: a background thread that runs the test body under an <see cref="EditorUiContext"/> and
/// pumps that context until the body and everything it posted have finished, or its watchdog fires.
/// </summary>
public sealed class EditorUiThread
{
    public static readonly TimeSpan DefaultWatchdog = TimeSpan.FromSeconds(120);

    private readonly string _name;
    private readonly TimeSpan _watchdog;

    public EditorUiThread(string name, TimeSpan watchdog)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(watchdog, TimeSpan.Zero);
        _name = name;
        _watchdog = watchdog;
    }

    public EditorUiContext Context { get; } = new();

    public Task RunAsync(Func<object?> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var executionContext = ExecutionContext.Capture();
        var run = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => ThreadMain(body, executionContext, run)) { IsBackground = true, Name = _name };
        thread.Start();
        return run.Task;
    }

    private void ThreadMain(Func<object?> body, ExecutionContext? executionContext, TaskCompletionSource run)
    {
        Context.Attach();
        SynchronizationContext.SetSynchronizationContext(Context);

        using var watchdog = Debugger.IsAttached
            ? null
            : new Timer(_ => OnWatchdog(run), null, _watchdog, Timeout.InfiniteTimeSpan);

        Context.SetWorking(true);
        var bodyTask = StartBody(body, executionContext);
        Context.SetWorking(false);
        bodyTask.ContinueWith(
            _ => Context.MarkBodyDone(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

        if (!Context.Pump())
        {
            return;
        }

        Exception? bodyError = null;
        try
        {
            bodyTask.GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // xUnit invokes a synchronous test method through reflection, which wraps what the method throws.
            bodyError = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
        }

        var faults = Context.Faults();
        if (faults.Length > 0)
        {
            run.TrySetException(new AggregateException(bodyError is null ? faults : [bodyError, .. faults]));
        }
        else if (bodyError is not null)
        {
            run.TrySetException(bodyError);
        }
        else
        {
            run.TrySetResult();
        }
    }

    private void OnWatchdog(TaskCompletionSource run)
    {
        if (Context.TryTimeOut() is not { } timedOut)
        {
            return;
        }

        var timeout = new EditorUiTimeoutException(_name, timedOut.State, _watchdog);
        run.TrySetException(timedOut.Faults.Length == 0 ? timeout : new AggregateException([timeout, .. timedOut.Faults]));
    }

    private static Task StartBody(Func<object?> body, ExecutionContext? executionContext)
    {
        try
        {
            object? result = null;
            if (executionContext is null)
            {
                result = body();
            }
            else
            {
                ExecutionContext.Run(executionContext, _ => result = body(), null);
            }

            return result is null
                ? Task.CompletedTask
                : AsyncUtility.TryConvertToValueTask(result)?.AsTask() ?? Task.CompletedTask;
        }
        catch (Exception ex)
        {
            return Task.FromException(ex);
        }
    }
}

/// <summary>An editor test's UI thread outlived its watchdog; xUnit reports it as a timeout.</summary>
public sealed class EditorUiTimeoutException(string threadName, string state, TimeSpan limit)
    : TimeoutException(
        string.Format(
            CultureInfo.InvariantCulture,
            "The test '{0}' did not finish within {1} seconds; its UI thread was {2}.",
            threadName,
            limit.TotalSeconds,
            state
        )
    ),
        ITestTimeoutException;
