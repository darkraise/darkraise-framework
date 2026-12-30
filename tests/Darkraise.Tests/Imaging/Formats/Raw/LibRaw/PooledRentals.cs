using System.Diagnostics.Tracing;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

// The arrays of the shared pools rented since it was made, by the code that made it or on a thread that works for that
// code, and not returned yet. Other tests rent at the same time and are not counted. The runtime raises the events before
// Rent and Return end. The codecs' buffers over 512 KB are not of these pools.
internal sealed class PooledRentals : EventListener
{
    private const int Rented = 1;
    private const int Returned = 3;

    // The base constructor may already raise events, so these are set before it runs.
    private readonly AsyncLocal<bool> _isCounted = new();
    private readonly Dictionary<int, int> _held = [];
    private int _count;

    public PooledRentals() => _isCounted.Value = true;

    public int Count
    {
        get
        {
            lock (_held)
                return _count;
        }
    }

    // The sizes of the arrays still held.
    public int[] Held
    {
        get
        {
            lock (_held)
                return [.. _held.Values];
        }
    }

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
            EnableEvents(eventSource, EventLevel.Verbose);
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventId is not (Rented or Returned) || eventData.Payload is not [int array, int length, ..])
            return;

        lock (_held)
        {
            if (eventData.EventId == Returned)
            {
                _held.Remove(array);
            }
            else if (_isCounted.Value)
            {
                _held[array] = length;
                _count++;
            }
        }
    }
}
