using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Viewports;

internal sealed class FramePool(MemoryManager memory) : IDisposable
{
    private const int BufferCount = 3; // doc 01: 3 full-viewport frame buffers
    private readonly byte[]?[] _buffers = new byte[BufferCount][];
    private readonly RectI[] _cumulativeDirty = new RectI[BufferCount];
    private readonly bool[] _inFlight = new bool[BufferCount];
    private readonly Lock _gate = new();

    // Set when a frame was turned away for want of a free slot, and cleared by the next Return, which
    // then raises SlotFreedAfterStarvation. Both halves under _gate, so a return racing the refusal
    // cannot lose the wake-up.
    private bool _starved;
    private SizeI _size;
    private int _stride;
    private int _disposed;

    public int Stride => _stride;

    /// <summary>
    /// Raised, outside the pool's lock, when a slot comes back after at least one frame was refused
    /// because all were in flight. The refused publish parked its dirt and returned; nothing else would
    /// render it again, so without this the canvas keeps the older picture until an unrelated edit.
    /// </summary>
    public Action? SlotFreedAfterStarvation { get; init; }

    public void Resize(SizeI output)
    {
        lock (_gate)
        {
            if (_size == output && _buffers[0] is not null)
                return;
            long old = (long)_stride * _size.Height;
            _size = output;
            _stride = output.Width * 4;
            long each = (long)_stride * output.Height;
            for (int i = 0; i < BufferCount; i++)
            {
                _buffers[i] = new byte[each];
                _cumulativeDirty[i] = new RectI(0, 0, output.Width, output.Height); // whole frame stale
                memory.DebitResident(each);
                if (old > 0)
                    memory.CreditResident(old);
            }
        }
    }

    public bool TryBeginFrame(
        RectI newDirty,
        bool fullFrame,
        out int index,
        out byte[] buffer,
        out RectI copyRegion
    )
    {
        lock (_gate)
        {
            index = -1;
            for (int i = 0; i < BufferCount; i++)
                if (!_inFlight[i])
                {
                    index = i;
                    break;
                }
            if (index < 0)
            {
                _starved = true;
                buffer = null!;
                copyRegion = default;
                return false;
            } // exhausted
            _inFlight[index] = true;
            buffer = _buffers[index]!;
            RectI whole = new(0, 0, _size.Width, _size.Height);
            copyRegion = fullFrame ? whole : RectI.Union(_cumulativeDirty[index], newDirty);
            return true;
        }
    }

    public void EndFrame(int index, RectI newDirty)
    {
        lock (_gate)
        {
            _cumulativeDirty[index] = default; // this buffer is now current
            for (int i = 0; i < BufferCount; i++) // every other buffer is now stale there
                if (i != index)
                    _cumulativeDirty[i] = RectI.Union(_cumulativeDirty[i], newDirty);
        }
    }

    // Re-declare a slot fully stale: used when a frame's fill aborted, so the slot's clean claim from
    // EndFrame was false and its next reuse must repaint the whole viewport (no torn frame).
    public void Invalidate(int index)
    {
        lock (_gate)
            _cumulativeDirty[index] = new RectI(0, 0, _size.Width, _size.Height);
    }

    public void Return(int index)
    {
        bool wake;
        lock (_gate)
        {
            _inFlight[index] = false;
            wake = _starved && Volatile.Read(ref _disposed) == 0;
            _starved = false;
        }
        if (wake)
            SlotFreedAfterStarvation?.Invoke();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        lock (_gate)
        {
            // A lease returned after this point must not wake a renderer that no longer exists.
            _starved = false;
            if (_buffers[0] is null)
                return; // never resized → nothing was debited
            long each = (long)_stride * _size.Height;
            for (int i = 0; i < BufferCount; i++)
                memory.CreditResident(each);
        }
    }
}
