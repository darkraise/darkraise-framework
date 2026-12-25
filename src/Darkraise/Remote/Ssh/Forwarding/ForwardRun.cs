using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh.Forwarding;

// One time that a forward listens on one SSH connection, with the connections that come through it. It is opened once, and it
// ends in three steps, each of which may come at any time and again:
//
// - Close: nothing listens any more. What this machine listened with is closed when it returns. The forward calls it under its
//   lock, so it waits for nothing but a socket that is just being bound.
// - Abort: the live connections are cut. The sockets that this machine has accepted are closed when it returns, so that nobody
//   who has waited for the end finds a program that still takes its connection for a live one.
// - DisposeAsync: both, and then the end of everything that still runs here. It never throws.
//
// The order of the locks is: the forward's, which is that of its ForwardSet; then the one here; then that of a derived class.
// Abort has one of its own, which nobody waits for who holds another.
[Experimental("DRREMOTE001")]
internal abstract class ForwardRun(SshForward forward, SshChannelMultiplexer channels, int lastPort) : IAsyncDisposable
{
    private readonly Lock _gate = new();

    // Not disposed: it has no timer, and Abort may come after the end.
    private readonly CancellationTokenSource _aborted = new();
    private readonly Lock _aborting = new();
    private readonly TaskCompletionSource _isIdle = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // What runs here: the connections, and what waits for them.
    private int _running;
    private bool _isClosed;
    private Task? _end;

    protected SshForward Forward => forward;

    protected SshChannelMultiplexer Channels => channels;

    protected CancellationToken Aborted => _aborted.Token;

    // Listens, and returns where: at the address that was asked for, with the port that is in use. A forward that had chosen
    // no port asks for the one that it had last, which others may have been told of, and takes another only when it cannot have
    // that. It throws an SshForwardException when it cannot listen, and the connection's cause when that has ended.
    public async Task<SshForwardAddress> OpenAsync()
    {
        SshForwardAddress asked = Forward.Request.Listen;
        if (lastPort != 0 && asked is { Path: null, Port: 0 })
        {
            try
            {
                return await ListenAsync(WithPort(asked, lastPort)).ConfigureAwait(false);
            }
            catch (SshForwardException)
            {
                // Somebody else has it by now.
            }
        }

        return await ListenAsync(asked).ConfigureAwait(false);
    }

    public void Close()
    {
        lock (_gate)
        {
            _isClosed = true;
            if (_running == 0)
            {
                _isIdle.TrySetResult();
            }
        }

        StopListening();
    }

    public void Abort()
    {
        // The forward's own end and the loss of the connection may both come to it. Of two calls of Cancel the second returns
        // while the first is still closing sockets, so it waits here.
        lock (_aborting)
        {
            try
            {
                _aborted.Cancel();
            }
            catch (AggregateException)
            {
                // What a registration on the token has thrown. All of them have run.
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        lock (_gate)
        {
            _end ??= EndAsync();
            return new ValueTask(_end);
        }
    }

    protected static SshForwardAddress WithPort(SshForwardAddress address, int port) =>
        address.Host switch
        {
            "localhost" => SshForwardAddress.Loopback(port),
            "*" => SshForwardAddress.Any(port),
            string host => SshForwardAddress.Tcp(host, port),
            null => address,
        };

    // Listens at this address and returns it with the port that is in use. A run that is closed meanwhile listens nowhere.
    protected abstract Task<SshForwardAddress> ListenAsync(SshForwardAddress address);

    // See Close.
    protected abstract void StopListening();

    // Takes back what the server has granted. It neither throws nor waits for ever.
    protected virtual Task TakeBackAsync() => Task.CompletedTask;

    // Runs a connection, together with the place that was taken for it. `serve` returns what has cut it, which is only logged,
    // and throws the RemoteException that the application is told of. False when the run is closed: then nothing has begun, and
    // the place is given back.
    protected bool TryServe(SshForwardConnection connection, Func<Task<Exception?>> serve)
    {
        if (TryRun(() => ServeAsync(connection, serve)))
        {
            return true;
        }

        Forward.Places.Release();
        return false;
    }

    // Runs work on the thread pool that DisposeAsync waits for, and that does not throw. False when the run is closed: then it
    // has not begun.
    protected bool TryRun(Func<Task> work)
    {
        lock (_gate)
        {
            if (_isClosed)
            {
                return false;
            }

            _running++;
        }

        _ = Task.Run(() => RunAsync(work), CancellationToken.None);
        return true;
    }

    private async Task RunAsync(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (--_running == 0 && _isClosed)
                {
                    _isIdle.TrySetResult();
                }
            }
        }
    }

    private async Task ServeAsync(SshForwardConnection connection, Func<Task<Exception?>> serve)
    {
        Forward.Add(connection);
        ForwardLog.Begins(Forward, connection);
        Exception? end;
        RemoteException? failure = null;
        try
        {
            end = await serve().ConfigureAwait(false);
        }
        catch (RemoteException e)
        {
            end = failure = e;
        }
        catch (Exception e)
        {
            // Nothing is known to get here. If it does, it ends one connection and nothing else.
            end = e;
        }

        ForwardLog.Ended(Forward, connection, end);
        Forward.Remove(connection, failure);
    }

    private async Task EndAsync()
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        Close();
        Abort();
        await TakeBackAsync().ConfigureAwait(false);
        await _isIdle.Task.ConfigureAwait(false);
    }
}
