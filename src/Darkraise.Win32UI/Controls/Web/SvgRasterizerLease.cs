using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Svg;

namespace Darkraise.Win32UI.Controls.Web;

// The view's rasterizer, whose native objects a page's drawings use on the thread pool: disposing it refuses new drawings
// at once and disposes the rasterizer itself when the last running one ends.
internal sealed class SvgRasterizerLease(ISvgRasterizer inner) : ISvgRasterizer, IDisposable
{
    private readonly Lock _gate = new();
    private int _drawing;
    private bool _disposed;

    public IReadOnlySet<string> SupportedElements => inner.SupportedElements;

    public PixelBuffer Rasterize(
        ReadOnlyMemory<byte> document,
        SvgDocumentInfo info,
        SvgRasterRequest request,
        CancellationToken cancellationToken = default
    )
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _drawing++;
        }
        try
        {
            return inner.Rasterize(document, info, request, cancellationToken);
        }
        finally
        {
            bool last;
            lock (_gate)
                last = --_drawing == 0 && _disposed;
            if (last)
                (inner as IDisposable)?.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_drawing > 0)
                return;
        }
        (inner as IDisposable)?.Dispose();
    }
}
