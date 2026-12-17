using System.Buffers;
using System.Diagnostics.Tracing;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Memory;
using Xunit;

namespace Darkraise.Imaging.Tests.Serving;

[Collection(ServingMemoryGroup.Name)]
[Trait("Category", "ServingMemory")]
public sealed class LiveBytesMeterTests
{
    private const int Length = 4 * 1024 * 1024;
    private const long Bytes = Length * sizeof(long);
    private const long Slack = 4 * 1024 * 1024;

    // A pool allocates a fresh array, then raises BufferRented, then BufferAllocated. The probe samples at both
    // events, so one sample lands between them whichever listener the event source calls first.
    [Fact]
    public void A_fresh_rental_counts_once_between_its_rented_and_allocated_events()
    {
        MeasuredPlatform.SkipUnlessLinuxX64();
        using var meter = new LiveBytesMeter(256L * 1024 * 1024);
        using var probe = new FreshRentalProbe(Bytes, () => meter.Current());
        var held = new List<long[]>();
        try
        {
            meter.Reset();
            while (!probe.Fired && held.Count < 8)
                held.Add(ArrayPool<long>.Shared.Rent(Length));
            long heldBytes = held.Count * Bytes;

            Assert.True(probe.Fired, "no fresh rental of the probed size");
            Assert.True(meter.Peak <= heldBytes + Slack, $"peak {meter.Peak} counts more than the {heldBytes} held");
        }
        finally
        {
            foreach (long[] array in held)
                ArrayPool<long>.Shared.Return(array);
        }
    }

    private sealed class FreshRentalProbe(long bytes, Action sample) : EventListener
    {
        private const int Rented = 1;
        private const int Allocated = 2;
        private const int NoBucket = -1;
        private readonly int _thread = Environment.CurrentManagedThreadId;

        public bool Fired { get; private set; }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
                EnableEvents(eventSource, EventLevel.Verbose);
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (
                eventData.EventSource.Name != "System.Buffers.ArrayPoolEventSource"
                || eventData.EventId is not (Rented or Allocated)
                || eventData.Payload is not { Count: >= 4 } payload
                || Environment.CurrentManagedThreadId != _thread
                || (int)payload[1]! * (long)sizeof(long) != bytes
                || (int)payload[3]! != NoBucket
            )
                return;
            sample();
            Fired = true;
        }
    }
}
