using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Win32UI.Remote;

/// <summary>One call of the application on its way to the driver.</summary>
/// <remarks>
/// Its caller leaves when the call is cancelled or the terminal ends, and waits for nothing more. What the driver has begun ends
/// without it, and from then on nothing reads the memory of the caller.
/// </remarks>
/// <param name="work">
/// What the call does. It answers null when the terminal has ended. What it throws is thrown to the caller.
/// </param>
/// <param name="left">Cancelled when the caller leaves. It has no timer and no handle, so nothing disposes it.</param>
[Experimental("DRREMOTE001")]
internal sealed class SerialTerminalCall(Func<SerialTerminalCall, Task<bool?>> work, CancellationTokenSource left)
{
    // Guards the caller's memory: it is read under the lock that leaving takes.
    private readonly Lock _gate = new();

    private readonly TaskCompletionSource<bool?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _hasLeft;

    /// <summary>What the work answered, or null when the terminal ended before it.</summary>
    public Task<bool?> Answer => _answer.Task;

    /// <summary>Cancelled when the caller has left.</summary>
    public CancellationToken Left => left.Token;

    private bool HasLeft
    {
        get
        {
            lock (_gate)
            {
                return _hasLeft;
            }
        }
    }

    /// <summary>Copies memory of the caller, or nothing when the caller has left.</summary>
    /// <returns>Whether it was copied.</returns>
    public bool TryCopy(ReadOnlyMemory<byte> source, Span<byte> destination)
    {
        lock (_gate)
        {
            if (_hasLeft)
            {
                return false;
            }

            source.Span.CopyTo(destination);
            return true;
        }
    }

    /// <summary>Does the work, unless the caller has left before its turn. It never throws.</summary>
    public async Task RunAsync()
    {
        if (HasLeft)
        {
            return;
        }

        try
        {
            bool? answer = await work(this).ConfigureAwait(false);
            // Work that was cut short answers null as well. A caller who left has its answer from the one who sent it away.
            if (!HasLeft)
            {
                _answer.TrySetResult(answer);
            }
        }
        catch (Exception e)
        {
            if (!HasLeft)
            {
                _answer.TrySetException(e);
            }
        }
    }

    /// <summary>Sends the caller away with the cancellation it asked for.</summary>
    public void Cancel(CancellationToken cancellationToken)
    {
        Leave();
        _answer.TrySetCanceled(cancellationToken);
    }

    /// <summary>Sends the caller away because the terminal ends.</summary>
    public void End()
    {
        Leave();
        _answer.TrySetResult(null);
    }

    private void Leave()
    {
        lock (_gate)
        {
            _hasLeft = true;
        }

        // To cancel is work of the driver too, and the thread here may be the one of a window.
        _ = left.CancelAsync();
    }
}
