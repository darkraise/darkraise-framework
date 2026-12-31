using System.Buffers;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.IO;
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

    // CodecBuffers keeps returned large buffers alive, so a rental from that store allocates nothing and raises no pool
    // event: the meter sees it only through the store's own count. The peak comes from the poller, since the rental's
    // allocation-hook sample is taken before the buffer leaves the store.
    [Fact]
    public void A_rental_from_the_codec_large_buffer_store_counts()
    {
        MeasuredPlatform.SkipUnlessLinuxX64();
        const int large = 8 * 1024 * 1024;
        CodecBuffers.Return(CodecBuffers.Rent(large));
        Assert.True(CodecBuffers.LargeBytesForTest >= large, "the store kept no buffer");
        using var meter = new LiveBytesMeter(256L * 1024 * 1024);
        meter.Reset();

        byte[] buffer = CodecBuffers.Rent(large);
        try
        {
            bool seen = SpinWait.SpinUntil(() => meter.Peak >= large - Slack, TimeSpan.FromSeconds(10));
            Assert.True(seen, $"peak {meter.Peak} never counted the {buffer.Length}-byte rental");
            long current = meter.Current();
            Assert.True(current >= large - Slack, $"measure {current} leaves out the {buffer.Length}-byte rental");
        }
        finally
        {
            CodecBuffers.Return(buffer);
        }
        long returned = meter.Current();
        Assert.True(returned <= Slack, $"measure {returned} still counts the returned buffer");
    }

    // The pool keeps 32 arrays of a size for each processor and one for each thread, and lets the rest go as they come back.
    [Fact]
    public void A_pool_that_lets_go_of_arrays_older_than_the_meter_does_not_lower_the_measure()
    {
        MeasuredPlatform.SkipUnlessLinuxX64();
        const int length = 64 * 1024;
        const int dropped = 512;
        var older = new byte[(Environment.ProcessorCount * 32) + 1 + dropped][];
        for (int i = 0; i < older.Length; i++)
            older[i] = ArrayPool<byte>.Shared.Rent(length);
        using var meter = new LiveBytesMeter(256L * 1024 * 1024);
        meter.Reset();
        long before = GC.GetTotalMemory(false);

        for (int i = 0; i < older.Length; i++)
        {
            ArrayPool<byte>.Shared.Return(older[i]);
            older[i] = [];
        }
        long current = meter.Current();

        long freed = before - GC.GetTotalMemory(false);
        Assert.True(freed >= (dropped * (long)length) - Slack, $"the pool let go of {freed} bytes only");
        Assert.InRange(current, -Slack, Slack);
    }

    [Fact]
    public void A_run_in_which_older_memory_goes_unseen_is_measured_again()
    {
        MeasuredPlatform.SkipUnlessLinuxX64();
        const int Older = 32 * 1024 * 1024;
        const int Held = 8 * 1024 * 1024;
        byte[]?[] older = HeldAlone(Older);
        int runs = 0;

        long peak = LiveBytesMeter.PeakOf(
            256L * 1024 * 1024,
            () =>
            {
                runs++;
                older[0] = null;
                AllocationHook.Report(0);
                byte[] held = new byte[Held];
                AllocationHook.Report(0);
                GC.KeepAlive(held);
            }
        );

        Assert.Equal(2, runs);
        // The runtime counts a thread's memory in blocks of some kilobytes, so a reading can be one short.
        Assert.InRange(peak, Held - (64 * 1024), Held + Slack);
    }

    // In a frame of its own, or unoptimised code keeps the array alive after the caller lets go of it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[]?[] HeldAlone(int length) => [new byte[length]];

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
