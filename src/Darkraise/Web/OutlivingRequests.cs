namespace Darkraise.Web;

/// <summary>
/// The requests of a window that go on when their page is gone, those of its frames included: 64 KiB of bodies together, as the
/// Fetch standard has it (§4.6), and a number. Each counts until it has ended, whatever became of its page. Any thread.
/// </summary>
internal sealed class OutlivingRequests
{
    internal const int MaxBytes = 64 * 1024;
    internal const int MaxCount = 64;

    private readonly Lock _gate = new();
    private long _bytes;
    private int _count;

    public bool HasRoomFor(long bytes)
    {
        lock (_gate)
            return _count < MaxCount && _bytes + bytes <= MaxBytes;
    }

    public void Take(long bytes)
    {
        lock (_gate)
            (_bytes, _count) = (_bytes + bytes, _count + 1);
    }

    public void Give(long bytes)
    {
        lock (_gate)
            (_bytes, _count) = (_bytes - bytes, _count - 1);
    }
}
