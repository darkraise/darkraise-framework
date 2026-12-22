using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Svg;
using Darkraise.Win32UI.Controls.Web;

namespace Darkraise.Win32UI.Tests;

// A view disposes its rasterizer while its page's drawings may still run on the thread pool.
public sealed class SvgRasterizerLeaseTests
{
    private static readonly byte[] Document = Encoding.UTF8.GetBytes(
        "<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'/>"
    );

    private readonly SvgDocumentInfo _info = SvgDocument.Read(Document);

    [Fact]
    public async Task Disposing_waits_for_the_drawing_that_runs_and_refuses_the_next()
    {
        var inner = new BlockedRasterizer();
        var lease = new SvgRasterizerLease(inner);
        Task<PixelBuffer> drawing = Task.Run(() => Draw(lease));
        Assert.True(inner.Started.Wait(TimeSpan.FromSeconds(30)));

        lease.Dispose();

        Assert.Equal(0, inner.Disposals);
        Assert.Throws<ObjectDisposedException>(() => Draw(lease));
        inner.Finish.Set();
        (await drawing.WaitAsync(TimeSpan.FromSeconds(30))).Dispose();
        Assert.Equal(1, inner.Disposals);
        lease.Dispose();
        Assert.Equal(1, inner.Disposals);
    }

    [Fact]
    public void Disposing_an_idle_rasterizer_disposes_it_at_once()
    {
        var inner = new BlockedRasterizer();
        inner.Finish.Set();
        var lease = new SvgRasterizerLease(inner);
        Draw(lease).Dispose();

        lease.Dispose();

        Assert.Equal(1, inner.Disposals);
    }

    private PixelBuffer Draw(SvgRasterizerLease lease) => lease.Rasterize(Document, _info, SvgRasterRequest.Whole(_info, 4));

    private sealed class BlockedRasterizer : ISvgRasterizer, IDisposable
    {
        internal ManualResetEventSlim Started { get; } = new();

        internal ManualResetEventSlim Finish { get; } = new();

        internal int Disposals { get; private set; }

        public IReadOnlySet<string> SupportedElements { get; } = new HashSet<string> { "svg" };

        public PixelBuffer Rasterize(
            ReadOnlyMemory<byte> document,
            SvgDocumentInfo info,
            SvgRasterRequest request,
            CancellationToken cancellationToken = default
        )
        {
            Started.Set();
            Finish.Wait(cancellationToken);
            return PixelBuffer.Allocate(request.Width, request.Height, SvgDocument.PixelFormat);
        }

        public void Dispose() => Disposals++;
    }
}
