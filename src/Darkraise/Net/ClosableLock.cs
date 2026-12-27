namespace Darkraise.Net;

/// <summary>
/// Lets one caller in at a time until its owner is disposed. Who waits then, and who comes later, gets an
/// <see cref="ObjectDisposedException"/> that names the owner.
/// </summary>
internal sealed class ClosableLock(Type owner) : IDisposable
{
    // Neither is disposed: a disposed semaphore forgets those who wait for it, and the one inside has still to leave.
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly CancellationTokenSource _closing = new();

    /// <summary>Waits for the turn. Whoever got it calls <see cref="Leave"/>.</summary>
    public void Enter()
    {
        ThrowIfClosed();
        try
        {
            _turn.Wait(_closing.Token);
        }
        catch (OperationCanceledException)
        {
            throw new ObjectDisposedException(owner.FullName);
        }
        LeaveIfClosed();
    }

    /// <summary>Waits for the turn. Whoever got it calls <see cref="Leave"/>.</summary>
    public async Task EnterAsync(CancellationToken cancellationToken)
    {
        ThrowIfClosed();
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
        try
        {
            await _turn.WaitAsync(waiting.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ObjectDisposedException(owner.FullName);
        }
        LeaveIfClosed();
    }

    /// <summary>Gives the turn on.</summary>
    public void Leave() => _turn.Release();

    /// <summary>Ends every wait. The caller inside goes on.</summary>
    public void Dispose()
    {
        // On the thread pool, so that no code of those who wait runs inside the owner's Dispose. Nothing there throws.
        _ = _closing.CancelAsync();
    }

    /// <exception cref="ObjectDisposedException">The owner was disposed.</exception>
    public void ThrowIfClosed() => ObjectDisposedException.ThrowIf(_closing.IsCancellationRequested, owner);

    // The turn may come at the moment of the close.
    private void LeaveIfClosed()
    {
        if (!_closing.IsCancellationRequested)
            return;
        Leave();
        ThrowIfClosed();
    }
}
