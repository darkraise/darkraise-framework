using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Win32UI.Remote;

/// <summary>The calls of one kind. They reach the driver one after the other, in the order they were made.</summary>
/// <remarks>
/// A call whose caller has left keeps its turn until the driver has let go of it. So the next one never runs beside it.
/// </remarks>
[Experimental("DRREMOTE001")]
internal sealed class SerialTerminalQueue
{
    private readonly Lock _gate = new();
    private readonly LinkedList<SerialTerminalCall> _waiting = new();
    private SerialTerminalCall? _running;
    private Task _serving = Task.CompletedTask;
    private bool _isServing;
    private bool _hasEnded;

    // Starts work that outlives the call, so that it does not carry the async locals of its caller along.
    public static Task Detach(Func<Task> work)
    {
        if (ExecutionContext.IsFlowSuppressed())
        {
            return Task.Run(work);
        }

        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(work);
        }
    }

    /// <summary>Waits for a turn and does the work, all of it on the thread pool.</summary>
    /// <returns>What the work answered, or null when the terminal ended first.</returns>
    public async Task<bool?> RunAsync(Func<SerialTerminalCall, Task<bool?>> work, CancellationToken cancellationToken)
    {
        var call = new SerialTerminalCall(work, new CancellationTokenSource());
        var place = new LinkedListNode<SerialTerminalCall>(call);
        lock (_gate)
        {
            if (_hasEnded)
            {
                return null;
            }

            _waiting.AddLast(place);
            if (!_isServing)
            {
                _isServing = true;
                _serving = Detach(ServeAsync);
            }
        }

        try
        {
            using CancellationTokenRegistration leaving = cancellationToken.UnsafeRegister(
                static (state, cancelled) => ((SerialTerminalCall)state!).Cancel(cancelled),
                call
            );
            return await call.Answer.ConfigureAwait(false);
        }
        finally
        {
            // A cancelled call may still wait for its turn.
            lock (_gate)
            {
                if (place.List is not null)
                {
                    _waiting.Remove(place);
                }
            }
        }
    }

    /// <summary>Sends every caller away, and takes no call any more.</summary>
    /// <returns>A task that completes when the driver has let go of the last call.</returns>
    public Task End()
    {
        List<SerialTerminalCall> calls;
        Task serving;
        lock (_gate)
        {
            _hasEnded = true;
            calls = [.. _waiting];
            _waiting.Clear();
            if (_running is not null)
            {
                calls.Add(_running);
            }

            serving = _serving;
        }

        foreach (SerialTerminalCall call in calls)
        {
            call.End();
        }

        return serving;
    }

    private async Task ServeAsync()
    {
        while (TakeNext() is { } call)
        {
            await call.RunAsync().ConfigureAwait(false);
        }
    }

    private SerialTerminalCall? TakeNext()
    {
        lock (_gate)
        {
            _running = _waiting.First?.Value;
            if (_running is null)
            {
                _isServing = false;
            }
            else
            {
                _waiting.RemoveFirst();
            }

            return _running;
        }
    }
}
