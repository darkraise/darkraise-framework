namespace Darkraise.Imaging.Effects;

/// <summary>
/// Lets work on several threads in until its sizes add up to the capacity; more waits for some of it to leave. Work
/// larger than the capacity runs alone. Work inside the gate must not enter it again.
/// </summary>
internal sealed class WorkGate(long capacity)
{
    private readonly object _lock = new();
    private long _inside;

    public void Enter(long size, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            while (_inside > 0 && _inside + size > capacity)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Monitor.Wait(_lock, TimeSpan.FromMilliseconds(100));
            }
            _inside += size;
        }
    }

    public void Leave(long size)
    {
        lock (_lock)
        {
            _inside -= size;
            Monitor.PulseAll(_lock);
        }
    }
}
