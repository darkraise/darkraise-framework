using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote;

namespace Darkraise.Win32UI.Remote;

// One exchange over Pageant's window at a time. The window answers one at a time in any case, and none while it asks its user,
// which takes minutes, and nothing can call an exchange back that has begun. So whoever comes meanwhile waits here, where that
// costs no thread and no shared memory.
//
// An exchange whose caller has left may go on until somebody comes to the screen. Nobody waits for that: until its thread is back
// every other exchange fails at once, so that a login goes on with its next method.
[Experimental("DRREMOTE001")]
internal sealed class PageantTurn
{
    private readonly Lock _gate = new();

    // Those that wait, the first one first. Each learns whether it has the turn, or that it is not to wait any longer.
    private readonly LinkedList<TaskCompletionSource<bool>> _waiting = [];

    // Whose exchange is under way, or null.
    private TaskCompletionSource<bool>? _holder;

    // Whether the caller of that exchange has left.
    private bool _isLeftBehind;

    // The one of all connectors, for a user has one Pageant.
    public static PageantTurn OfThisProcess { get; } = new();

    // Runs the exchange on a thread of its own once its turn has come. A cancellation ends the wait for the turn. It does not end
    // an exchange that has begun: the task completes with it, and the caller who has cancelled does not wait for the task.
    public async Task<byte[]> RunAsync(Func<byte[]> exchange, CancellationToken cancellationToken)
    {
        TaskCompletionSource<bool> turn = await EnterAsync(cancellationToken).ConfigureAwait(false);
        Task<byte[]> running;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Without the token, which would keep a task from running, and so from giving the turn back.
            running = Task.Factory.StartNew(
                () =>
                {
                    try
                    {
                        return exchange();
                    }
                    finally
                    {
                        Exit(turn);
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach,
                TaskScheduler.Default
            );
        }
        catch
        {
            // There is no thread that would do it.
            Exit(turn);
            throw;
        }

        using (cancellationToken.UnsafeRegister(_ => LeaveBehind(turn), null))
        {
            return await running.ConfigureAwait(false);
        }
    }

    private async Task<TaskCompletionSource<bool>> EnterAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var turn = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_holder is null)
            {
                _holder = turn;
                return turn;
            }

            if (_isLeftBehind)
            {
                throw StillWaits();
            }

            _waiting.AddLast(turn);
        }

        bool isOurs;
        try
        {
            isOurs = await turn.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // The turn may have come at the same moment.
            lock (_gate)
            {
                _waiting.Remove(turn);
            }

            Exit(turn);
            throw;
        }

        return isOurs ? turn : throw StillWaits();
    }

    // Gives the turn to the next one, when it is this one's.
    private void Exit(TaskCompletionSource<bool> turn)
    {
        lock (_gate)
        {
            if (_holder != turn)
            {
                return;
            }

            _isLeftBehind = false;
            _holder = _waiting.First?.Value;
            if (_holder is not null)
            {
                _waiting.RemoveFirst();
                _holder.SetResult(true);
            }
        }
    }

    // The caller has gone while its exchange goes on, unless that has just ended.
    private void LeaveBehind(TaskCompletionSource<bool> turn)
    {
        lock (_gate)
        {
            if (_holder != turn)
            {
                return;
            }

            _isLeftBehind = true;
            foreach (TaskCompletionSource<bool> waiting in _waiting)
            {
                waiting.SetResult(false);
            }

            _waiting.Clear();
        }
    }

    private static RemoteConnectionException StillWaits() => new("Pageant still waits for its user.", isTransient: true);
}
