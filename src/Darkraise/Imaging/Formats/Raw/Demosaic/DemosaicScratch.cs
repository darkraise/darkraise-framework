using System.Buffers;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// One worker's memory: a rented buffer, pinned while the worker lives and handed out in aligned pieces. What a piece holds
// at first is whatever the buffer held before.
internal sealed unsafe class DemosaicScratch : IDisposable
{
    private const int Alignment = 64;

    private readonly byte* _end;
    private byte[]? _buffer;
    private MemoryHandle _pin;
    private byte* _next;

    public DemosaicScratch(int bytes)
    {
        _buffer = CodecBuffers.Rent(bytes);
        _pin = _buffer.AsMemory().Pin();
        _next = (byte*)_pin.Pointer;
        _end = _next + bytes;
    }

    // What Take uses at most for a piece of so many elements.
    public static long Bytes<T>(long count)
        where T : unmanaged => count * sizeof(T) + Alignment;

    public T* Take<T>(long count)
        where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_buffer is null, this);
        byte* start = (byte*)(((nuint)_next + Alignment - 1) & ~(nuint)(Alignment - 1));
        if (count * sizeof(T) > _end - start)
            throw new InvalidOperationException("The worker takes more memory than its plan counted.");

        _next = start + count * sizeof(T);
        return (T*)start;
    }

    public void Dispose()
    {
        if (_buffer is null)
            return;

        _pin.Dispose();
        CodecBuffers.Return(_buffer);
        _buffer = null;
    }
}
