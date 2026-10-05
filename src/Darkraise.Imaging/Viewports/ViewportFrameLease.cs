using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;

namespace Darkraise.Imaging.Viewports;

public sealed class ViewportFrameLease : IDisposable
{
    private readonly FramePool _pool;
    private readonly int _index;
    private readonly byte[] _buffer;
    private int _disposed;

    internal ViewportFrameLease(
        FramePool pool,
        int index,
        byte[] buffer,
        int stride,
        RectI dirty,
        bool preview,
        SelectionOutline? selection
    )
    {
        _pool = pool;
        _index = index;
        _buffer = buffer;
        Stride = stride;
        DirtyRect = dirty;
        IsPreviewQuality = preview;
        Selection = selection;
    }

    public ReadOnlySpan<byte> PixelsBgra => _buffer; // premultiplied BGRA8, display-ready (D3)
    public int Stride { get; }
    public RectI DirtyRect { get; }
    public bool IsPreviewQuality { get; }
    public SelectionOutline? Selection { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            _pool.Return(_index);
    }
}
