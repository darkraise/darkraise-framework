using System.Runtime.ExceptionServices;
using Xunit.Sdk;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// The single-threaded synchronization context of one <see cref="EditorUiThread"/>: posts queue in order and run on
/// that thread, as production's message loop runs them.
/// </summary>
public sealed class EditorUiContext : SynchronizationContext
{
    private readonly object _gate = new();
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
    private int _threadId;
    private bool _bodyDone;
    private bool _closed;

    public bool IsOnUiThread => Environment.CurrentManagedThreadId == Volatile.Read(ref _threadId);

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
                return;
            }

            _queue.Enqueue((d, state));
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
        lock (_gate)
        {
            if (_closed)
            {
                throw new InvalidOperationException("The editor UI thread has exited; nothing can be sent to it.");
            }

            _queue.Enqueue(
                (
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
                    null
                )
            );
            Monitor.Pulse(_gate);
        }

        done.Wait();
        error?.Throw();
    }

    public override SynchronizationContext CreateCopy() => this;

    internal void Attach() => Volatile.Write(ref _threadId, Environment.CurrentManagedThreadId);

    internal void MarkBodyDone()
    {
        lock (_gate)
        {
            _bodyDone = true;
            Monitor.Pulse(_gate);
        }
    }

    internal void Close()
    {
        lock (_gate)
        {
            _closed = true;
        }
    }

    /// <summary>Runs posted callbacks in order until the body has completed and the queue is empty.</summary>
    internal void Pump()
    {
        while (true)
        {
            (SendOrPostCallback Callback, object? State) item;
            lock (_gate)
            {
                while (_queue.Count == 0 && !_bodyDone)
                {
                    Monitor.Wait(_gate);
                }

                if (_queue.Count == 0)
                {
                    _closed = true;
                    return;
                }

                item = _queue.Dequeue();
            }

            item.Callback(item.State);
        }
    }
}

/// <summary>
/// One test's UI thread: a background thread that runs the test body under an <see cref="EditorUiContext"/> and
/// pumps that context until the body and everything it posted have finished.
/// </summary>
public sealed class EditorUiThread
{
    public static readonly TimeSpan DefaultWatchdog = TimeSpan.FromSeconds(120);

    private readonly string _name;

    public EditorUiThread(string name, TimeSpan watchdog)
    {
        ArgumentNullException.ThrowIfNull(name);
        _ = watchdog;
        _name = name;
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

        var bodyTask = StartBody(body, executionContext);
        bodyTask.ContinueWith(
            _ => Context.MarkBodyDone(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

        try
        {
            Context.Pump();
        }
        catch (Exception ex)
        {
            Context.Close();
            run.TrySetException(ex);
            return;
        }

        try
        {
            bodyTask.GetAwaiter().GetResult();
            run.TrySetResult();
        }
        catch (Exception ex)
        {
            run.TrySetException(ex);
        }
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
