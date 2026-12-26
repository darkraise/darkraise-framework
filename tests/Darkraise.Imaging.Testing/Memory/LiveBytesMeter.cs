using System.Buffers;
using System.Diagnostics.Tracing;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Memory;

/// <summary>
/// The serving spec's live-bytes measure (section 4): managed bytes live after a forced full collection, less the
/// arrays the shared pools and <see cref="CodecBuffers"/>' large-buffer store own and less a baseline, plus the bytes
/// rented from the shared pools and not yet returned at their rented length.
/// Meaningful only in a process that runs nothing else, such as <c>darkraise-memory-probe</c>.
/// </summary>
/// <remarks>
/// Samples are taken at every pool event that raises the running peak, at every <see cref="AllocationHook"/> request on
/// the thread that started the meter, and once per <c>budget / 32</c> bytes allocated, seen by a thread polling
/// <see cref="GC.GetTotalAllocatedBytes(bool)"/>, and whenever the large-buffer store shrinks, which is a rental that
/// allocates nothing. The runtime's allocation-tick event is not used: it reaches an
/// <see cref="EventListener"/> through the EventPipe dispatcher thread, late enough to miss a short-lived array.
/// </remarks>
public sealed class LiveBytesMeter : IDisposable
{
    private readonly object _gate = new();
    private readonly PoolListener _listener;
    private readonly long _tick;
    private readonly Thread _poller;
    private readonly Action<long>? _previousHook;
    private volatile bool _stopping;
    private long _baseline;
    private long _lastN;
    private long _peak;
    private int _samples;
    private long _nextTickAt;

    /// <summary>Starts measuring, with a sample at least once per <paramref name="budget"/> / 32 bytes allocated.</summary>
    public LiveBytesMeter(long budget)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(budget, 32);
        _tick = budget / 32;
        _listener = new PoolListener(this);
        _listener.LearnPools();
        _previousHook = AllocationHook.Requested;
        AllocationHook.Requested = bytes =>
        {
            _previousHook?.Invoke(bytes);
            Sample();
        };
        Reset();
        // Read here, not by the thread: a rental made before it first runs would go unseen.
        long kept = CodecBuffers.LargeBytesForTest;
        _poller = new Thread(() => Poll(kept)) { IsBackground = true, Name = "live-bytes poller" };
        _poller.Start();
    }

    /// <summary>Runs <paramref name="work"/> and returns its peak; the work leaves nothing live behind.</summary>
    /// <remarks>
    /// A worker thread that ends takes the arrays it kept for the shared pools with it, and no event tells: whatever an
    /// earlier test left there is in the baseline, and the measure reads that much low from then on. It then ends below
    /// zero, and the work is measured again.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Memory older than the measure went in each of ten runs.</exception>
    public static long PeakOf(long budget, Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        const long Drift = 1024 * 1024;
        for (int run = 0; run < 10; run++)
        {
            using var meter = new LiveBytesMeter(budget);
            meter.Reset();
            work();
            long peak = meter.Peak;
            if (meter.Current() >= -Drift)
                return peak;
        }

        throw new InvalidOperationException("The process let go of older memory in every run, so none could be measured.");
    }

    /// <summary>The highest measure since the last <see cref="Reset"/>.</summary>
    public long Peak
    {
        get
        {
            lock (_gate)
                return _peak;
        }
    }

    /// <summary>The samples taken since the last <see cref="Reset"/>.</summary>
    public int Samples
    {
        get
        {
            lock (_gate)
                return _samples;
        }
    }

    /// <summary>The largest array, in bytes, a pool of a known element size rented since the last <see cref="Reset"/>.</summary>
    public long LargestRental => _listener.LargestRental;

    /// <summary>A pool id no element size is known for, seen since the meter started; null when none was.</summary>
    public int? UnknownPool => _listener.UnknownPool;

    /// <summary>
    /// A pool id no element size is known for that the given managed thread rented from since the meter started; null
    /// when it rented from none. Other threads' rentals (a host's timers) do not count.
    /// </summary>
    public int? UnknownPoolOn(int managedThreadId) => _listener.UnknownPoolOn(managedThreadId);

    /// <summary>Takes a sample now and returns the measure.</summary>
    public long Current()
    {
        Sample();
        lock (_gate)
            return _lastN + _listener.OutstandingBytes;
    }

    /// <summary>Takes a new baseline and clears the peak and the sample count.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _baseline = 0;
            _baseline = LiveBytes();
            _lastN = 0;
            _peak = _listener.OutstandingBytes;
            _samples = 0;
            _listener.LargestRental = 0;
            _nextTickAt = GC.GetTotalAllocatedBytes(false) + _tick;
        }
    }

    /// <summary>Stops the poller and restores the allocation hook it replaced.</summary>
    public void Dispose()
    {
        _stopping = true;
        _poller.Join();
        AllocationHook.Requested = _previousHook;
        _listener.Dispose();
    }

    private void Poll(long kept)
    {
        while (!_stopping)
        {
            long nowKept = CodecBuffers.LargeBytesForTest;
            if (nowKept < kept || GC.GetTotalAllocatedBytes(false) >= Volatile.Read(ref _nextTickAt))
                Sample();
            else
                Thread.SpinWait(64);
            kept = nowKept;
        }
    }

    private void Sample()
    {
        lock (_gate)
        {
            _lastN = LiveBytes();
            _samples++;
            _nextTickAt = GC.GetTotalAllocatedBytes(false) + _tick;
            RaisePeak(_lastN + _listener.OutstandingBytes);
        }
    }

    // Called with the outstanding total after a pool event: a sample when it would raise the peak.
    private void OnPoolChange(long outstanding)
    {
        lock (_gate)
        {
            if (_lastN + outstanding > _peak)
                Sample();
        }
    }

    private void RaisePeak(long measure)
    {
        if (measure > _peak)
            _peak = measure;
    }

    // The large-buffer store's arrays stay live between rentals: left in, a rental from it would be part of the
    // baseline and never be seen, as a shared pool's would be without its events.
    // An array a pool let go of is live until the next collection, so only those from before this one add up.
    private long LiveBytes()
    {
        long released = _listener.ReleasedBytes;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
        return GC.GetTotalMemory(false) - _listener.AllocatedBytes + released - CodecBuffers.LargeBytesForTest - _baseline;
    }

    private sealed class PoolListener : EventListener
    {
        private const string SourceName = "System.Buffers.ArrayPoolEventSource";
        private const int Rented = 1;
        private const int Allocated = 2;
        private const int Returned = 3;
        private const int Trimmed = 4;
        private const int Dropped = 6;
        private const int NoBucket = -1;

        private readonly object _gate = new();
        private readonly Dictionary<int, int> _elementSize = [];
        private readonly Dictionary<int, long> _rented = [];

        private LiveBytesMeter? _meter;
        private EventSource? _source;
        private int? _learning;
        private int _learnedPool;
        private long _largestRental;
        private long _allocated;
        private long _released;

        public PoolListener(LiveBytesMeter meter)
        {
            _meter = meter;
            if (_source is not null)
                EnableEvents(_source, EventLevel.Verbose);
        }

        public long OutstandingBytes
        {
            get
            {
                lock (_gate)
                    return _rented.Values.Sum();
            }
        }

        /// <summary>The bytes the pools allocated since the meter started.</summary>
        public long AllocatedBytes
        {
            get
            {
                lock (_gate)
                    return _allocated;
            }
        }

        /// <summary>
        /// The bytes the pools let go of since the meter started. An array may be older than the meter: it was live in the
        /// baseline, and a measure that left it out would read that much low from then on.
        /// </summary>
        public long ReleasedBytes
        {
            get
            {
                lock (_gate)
                    return _released;
            }
        }

        public int? UnknownPool { get; private set; }

        private readonly Dictionary<int, int> _unknownByThread = [];

        public int? UnknownPoolOn(int managedThreadId)
        {
            lock (_gate)
                return _unknownByThread.TryGetValue(managedThreadId, out int pool) ? pool : null;
        }

        public long LargestRental
        {
            get
            {
                lock (_gate)
                    return _largestRental;
            }
            set
            {
                lock (_gate)
                    _largestRental = value;
            }
        }

        public void LearnPools()
        {
            Learn<byte>(1);
            Learn<sbyte>(1);
            Learn<bool>(1);
            Learn<char>(2);
            Learn<short>(2);
            Learn<ushort>(2);
            Learn<int>(4);
            Learn<uint>(4);
            Learn<float>(4);
            Learn<long>(8);
            Learn<ulong>(8);
            Learn<double>(8);
            Learn<Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream.JxlToken>(
                System.Runtime.CompilerServices.Unsafe.SizeOf<Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream.JxlToken>()
            );
            // LINQ's ToArray rents from the shared pool of the element type: the still PNG encoder orders its
            // candidate forms this way.
            Learn<(Darkraise.Imaging.Codecs.Png.PngColorType Type, int Depth)>(
                System.Runtime.CompilerServices.Unsafe.SizeOf<(Darkraise.Imaging.Codecs.Png.PngColorType, int)>()
            );
            // HeifMeta lists a meta box's infe children through LINQ, which rents past eight items: a HEIC grid.
            Learn<Darkraise.IO.Containers.IsoBox>(
                System.Runtime.CompilerServices.Unsafe.SizeOf<Darkraise.IO.Containers.IsoBox>()
            );
        }

        public override void Dispose()
        {
            _meter = null;
            base.Dispose();
        }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name != SourceName)
                return;
            // The base constructor reports existing sources before this class's fields are set.
            _source = eventSource;
            if (_meter is not null)
                EnableEvents(eventSource, EventLevel.Verbose);
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventSource.Name != SourceName || eventData.Payload is null)
                return;
            int id = eventData.EventId;
            if (id is not (Rented or Allocated or Returned or Trimmed or Dropped))
                return;
            int buffer = (int)eventData.Payload[0]!;
            int length = (int)eventData.Payload[1]!;
            int pool = (int)eventData.Payload[2]!;
            bool fresh = id == Rented && (int)eventData.Payload[3]! == NoBucket;
            long bytes;
            lock (_gate)
            {
                if (_learning is { } size && id == Rented)
                {
                    _elementSize[pool] = size;
                    _learnedPool = pool;
                    return;
                }
                if (!_elementSize.TryGetValue(pool, out int elementSize))
                {
                    // A return, trim or drop only frees, so it cannot raise a peak: a Gen2 collection trims every
                    // pool an earlier test filled, whatever its element type.
                    if (id is Rented or Allocated)
                    {
                        UnknownPool ??= pool;
                        _unknownByThread.TryAdd(Environment.CurrentManagedThreadId, pool);
                    }
                    return;
                }
                bytes = (long)length * elementSize;
                if (id is Rented or Allocated)
                    _largestRental = Math.Max(_largestRental, bytes);
            }
            lock (_gate)
            {
                switch (id)
                {
                    case Rented:
                        _rented[buffer] = bytes;
                        // A fresh array is allocated before BufferRented and its BufferAllocated comes after: the
                        // pool's from the rental on, or a sample between the two events, the poller's included,
                        // counts it as live and as rented.
                        if (fresh)
                            _allocated += bytes;
                        break;
                    case Allocated:
                        break;
                    case Returned:
                        _rented.Remove(buffer);
                        break;
                    default:
                        _released += bytes;
                        _rented.Remove(buffer);
                        break;
                }
            }
            if (id == Rented)
                CheckPeak();
        }

        private void CheckPeak() => _meter?.OnPoolChange(OutstandingBytes);

        private void Learn<T>(int size)
        {
            lock (_gate)
                _learning = size;
            T[] probe = ArrayPool<T>.Shared.Rent(1);
            lock (_gate)
                _learning = null;
            ArrayPool<T>.Shared.Return(probe);
            lock (_gate)
            {
                if (UnknownPool == _learnedPool)
                    UnknownPool = null;
                foreach (KeyValuePair<int, int> entry in _unknownByThread)
                {
                    if (entry.Value == _learnedPool)
                        _unknownByThread.Remove(entry.Key);
                }
            }
        }
    }
}
