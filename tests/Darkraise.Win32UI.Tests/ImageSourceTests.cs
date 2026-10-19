using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// T-1.3: ImageSource — the single decode + GPU-residency owner. CPU factory paths run fully headless;
// residency and device-loss ride the HWND-free software-DC harness exactly like
// RetainedBitmapPaintContractTests (the headless-valid device-loss teeth: upload counts, the
// IsContentLost set→cleared round-trip, and re-uploaded pixels drawn back correctly).
[Collection("ThemeManager")]
public class ImageSourceTests
{
    public ImageSourceTests() => ThemeManager.Initialize();

    // 2x2 solid RGB(200,100,50) PNG, generated once via System.Drawing (same technique as
    // ImageDecoderTests' JPEG constant) and committed under Win32UI/Assets.
    private const string EmbeddedPngName = "Darkraise.Win32UI.Tests.Assets.solid.png";

    /// <summary>Two-tone 8x8 PNG: top half RGB(200,100,50), bottom half RGB(10,20,30).</summary>
    private static byte[] TwoTonePng()
    {
        const int w = 8,
            h = 8;
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            var (r, g, b) = y < h / 2 ? ((byte)200, (byte)100, (byte)50) : ((byte)10, (byte)20, (byte)30);
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 3;
                rgb[o] = r;
                rgb[o + 1] = g;
                rgb[o + 2] = b;
            }
        }
        return PngEncoder.EncodeRgb(rgb, w, h);
    }

    private static (byte B, byte G, byte R, byte A) ShadowPixel(ImageSource source, int x, int y)
    {
        var shadow = source.ShadowForTest!;
        int o = (y * source.Width + x) * 4;
        return (shadow[o], shadow[o + 1], shadow[o + 2], shadow[o + 3]);
    }

    [Fact]
    public void CopyPixels_returns_an_independent_copy_of_the_decoded_bgra()
    {
        using var source = ImageSource.FromBytes(TwoTonePng())!;

        var pixels = source.CopyPixels();
        pixels[0] = 0;

        Assert.Equal(source.Width * source.Height * 4, pixels.Length);
        Assert.NotEqual(0, ShadowPixel(source, 0, 0).B);
        Assert.Equal(ShadowPixel(source, 0, source.Height - 1), (pixels[^4], pixels[^3], pixels[^2], pixels[^1]));
    }

    [Fact]
    public void CopyPixels_after_dispose_throws()
    {
        var source = ImageSource.FromBytes(TwoTonePng())!;
        source.Dispose();

        Assert.Throws<ObjectDisposedException>(() => source.CopyPixels());
    }

    // ── CPU factory paths ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void FromBytes_DecodesPngToPremultipliedShadow()
    {
        using var source = ImageSource.FromBytes(TwoTonePng());

        Assert.NotNull(source);
        Assert.Equal(8, source!.Width);
        Assert.Equal(8, source.Height);
        Assert.Equal(8 * 8 * 4, source.ShadowForTest!.Length);
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), ShadowPixel(source, 0, 0)); // top-left, no flip
        Assert.Equal(((byte)30, (byte)20, (byte)10, (byte)255), ShadowPixel(source, 7, 7)); // bottom-right
    }

    [Fact]
    public void FromBytes_HonoursMaxDim()
    {
        var png = PngEncoder.EncodeRgb(new byte[1000 * 400 * 3], 1000, 400);

        using var source = ImageSource.FromBytes(png, maxDim: 256);

        Assert.NotNull(source);
        Assert.Equal(256, source!.Width);
        Assert.Equal(102, source.Height); // 400 * 256/1000 = 102.4 -> 102
    }

    [Fact]
    public void FromBytes_Garbage_ReturnsNull() => Assert.Null(ImageSource.FromBytes(new byte[64]));

    [Fact]
    public void FromBytes_NonPositiveMaxDim_ReturnsNull() => Assert.Null(ImageSource.FromBytes(TwoTonePng(), maxDim: 0));

    [Fact]
    public void FromFile_DecodesPng()
    {
        var path = Path.Combine(Path.GetTempPath(), "drui_src_" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, TwoTonePng());
        try
        {
            using var source = ImageSource.FromFile(path);

            Assert.NotNull(source);
            Assert.Equal(8, source!.Width);
            Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), ShadowPixel(source, 0, 0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FromFile_MissingFile_ReturnsNull() =>
        Assert.Null(
            ImageSource.FromFile(Path.Combine(Path.GetTempPath(), "drui_missing_" + Guid.NewGuid().ToString("N") + ".png"))
        );

    [Fact]
    public void FromStream_DecodesNonSeekableStream()
    {
        using var stream = new ChunkedReadOnlyStream(TwoTonePng(), chunkSize: 7);

        using var source = ImageSource.FromStream(stream);

        Assert.NotNull(source);
        Assert.Equal(8, source!.Width);
        Assert.Equal(8, source.Height);
        Assert.Equal(((byte)30, (byte)20, (byte)10, (byte)255), ShadowPixel(source, 7, 7));
    }

    [Fact]
    public void FromStream_UnreadableStream_ReturnsNull() => Assert.Null(ImageSource.FromStream(new ThrowingStream()));

    [Fact]
    public void FromResource_DecodesEmbeddedPng()
    {
        using var source = ImageSource.FromResource(typeof(ImageSourceTests).Assembly, EmbeddedPngName);

        Assert.NotNull(source);
        Assert.Equal(2, source!.Width);
        Assert.Equal(2, source.Height);
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), ShadowPixel(source, 0, 0));
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), ShadowPixel(source, 1, 1));
    }

    [Fact]
    public void FromResource_MissingResource_ReturnsNull() =>
        Assert.Null(ImageSource.FromResource(typeof(ImageSourceTests).Assembly, "Darkraise.Win32UI.Tests.NoSuch.Resource.png"));

    [Fact]
    public void FactoryNullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => ImageSource.FromFile(null!));
        Assert.Throws<ArgumentNullException>(() => ImageSource.FromStream(null!));
        Assert.Throws<ArgumentNullException>(() => ImageSource.FromResource(null!, "name"));
        Assert.Throws<ArgumentNullException>(() => ImageSource.FromResource(typeof(ImageSourceTests).Assembly, null!));
    }

    // ── Clipboard DIB path (the conversion core FromClipboard feeds through) ────────────────────

    // 3x2 top-down straight-alpha BGRA rows for a 24bpp DIB (alpha byte ignored at 24bpp).
    private static readonly byte[] DibBgr =
    [
        10,
        20,
        30,
        255,
        40,
        50,
        60,
        255,
        70,
        80,
        90,
        255,
        100,
        110,
        120,
        255,
        130,
        140,
        150,
        255,
        160,
        170,
        180,
        255,
    ];

    [Fact]
    public void FromDib_ConvertsPackedDibToOpaqueShadow()
    {
        var dib = ImageDecoderTests.BuildDib(3, 2, 24, topDown: false, DibBgr);

        using var source = ImageSource.FromDib(dib, maxDim: 4096);

        Assert.NotNull(source);
        Assert.Equal(3, source!.Width);
        Assert.Equal(2, source.Height);
        Assert.Equal(((byte)10, (byte)20, (byte)30, (byte)255), ShadowPixel(source, 0, 0));
        Assert.Equal(((byte)160, (byte)170, (byte)180, (byte)255), ShadowPixel(source, 2, 1));
    }

    [Fact]
    public void FromDib_LargerThanMaxDim_Downscales()
    {
        const int w = 40,
            h = 16;
        var bgra = new byte[w * h * 4];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = 30;
            bgra[i + 1] = 60;
            bgra[i + 2] = 90;
            bgra[i + 3] = 255;
        }
        var dib = ImageDecoderTests.BuildDib(w, h, 32, topDown: true, bgra);

        using var source = ImageSource.FromDib(dib, maxDim: 20);

        Assert.NotNull(source);
        Assert.Equal(20, source!.Width); // longest side capped, aspect kept
        Assert.Equal(8, source.Height);
        Assert.Equal(((byte)30, (byte)60, (byte)90, (byte)255), ShadowPixel(source, 10, 4)); // solid colour survives resample
    }

    [Fact]
    public void FromDib_Malformed_ReturnsNull() => Assert.Null(ImageSource.FromDib(new byte[16], maxDim: 4096));

    // ── URL path (loopback socket — no live network) ────────────────────────────────────────────

    private static TcpListener ServeOnce(byte[] body, string status, out Uri url)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        url = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/image");
        _ = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var request = new byte[8192];
            int total = 0;
            while (total < request.Length)
            {
                int read = await stream.ReadAsync(request.AsMemory(total));
                if (read <= 0)
                    break;
                total += read;
                if (Encoding.ASCII.GetString(request, 0, total).Contains("\r\n\r\n", StringComparison.Ordinal))
                    break;
            }
            var header = $"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
            await stream.WriteAsync(body);
        });
        return listener;
    }

    [Fact]
    public async Task FromUrlAsync_FetchesAndDecodes()
    {
        var listener = ServeOnce(TwoTonePng(), "200 OK", out var url);
        try
        {
            using var source = await ImageSource.FromUrlAsync(url);

            Assert.NotNull(source);
            Assert.Equal(8, source!.Width);
            Assert.Equal(8, source.Height);
            Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), ShadowPixel(source, 0, 0));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task FromUrlAsync_HttpError_ReturnsNull()
    {
        var listener = ServeOnce([], "404 Not Found", out var url);
        try
        {
            Assert.Null(await ImageSource.FromUrlAsync(url));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task FromUrlAsync_PositionalUrlAndToken_FetchesAndDecodes()
    {
        // The brief's two-argument call shape must compile positionally and behave like the long form.
        var listener = ServeOnce(TwoTonePng(), "200 OK", out var url);
        try
        {
            using var source = await ImageSource.FromUrlAsync(url, CancellationToken.None);

            Assert.NotNull(source);
            Assert.Equal(8, source!.Width);
            Assert.Equal(8, source.Height);
            Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), ShadowPixel(source, 0, 0));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task FromUrlAsync_Cancellation_Propagates()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); // accepts but never responds
        listener.Start();
        var url = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/image");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ImageSource.FromUrlAsync(url, cts.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task FromUrlAsync_NullUrl_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => ImageSource.FromUrlAsync(null!));

    // ── GPU residency (software-DC targets, RetainedBitmapPaintContractTests precedent) ─────────

    [Fact]
    public void GetBitmap_UploadsShadowOnce_AndDrawsDecodedPixels()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        using var ctx = new Direct2DDrawingContext(scope.RenderTarget, deviceContext: null, renderTargetManager: manager);
        using var source = ImageSource.FromBytes(TwoTonePng())!;

        RetainedBitmap bmp = source.GetBitmap(ctx);
        long afterFirst = bmp.UploadedByteCount;
        Assert.Equal(8L * 8 * 4, afterFirst); // exactly one full-surface upload

        // Simulated frames: repeated paints must reuse the same resident bitmap and upload nothing.
        Assert.Same(bmp, source.GetBitmap(ctx));
        Assert.Same(bmp, source.GetBitmap(ctx));
        Assert.Equal(afterFirst, bmp.UploadedByteCount);

        D2DOffscreenHarness.Surface surface = scope.Capture(
            c =>
                c.DrawRetainedBitmap(
                    bmp,
                    dx: 0,
                    dy: 0,
                    dw: 8,
                    dh: 8,
                    sx: 0,
                    sy: 0,
                    sw: 8,
                    sh: 8,
                    BitmapInterpolation.NearestNeighbor
                ),
            manager
        );
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), surface.At(1, 1)); // decoded top tone
        Assert.Equal(((byte)30, (byte)20, (byte)10, (byte)255), surface.At(6, 6)); // decoded bottom tone
    }

    [Fact]
    public void GetBitmap_ViaFakeContext_CreatesExactlyOneBitmap()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        var fake = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h),
        };
        using var source = ImageSource.FromBytes(TwoTonePng())!;

        RetainedBitmap bmp = source.GetBitmap(fake);
        long afterFirst = bmp.UploadedByteCount;
        for (int frame = 0; frame < 3; frame++)
            source.GetBitmap(fake);

        Assert.Equal(1, fake.RetainedBitmapCreations); // residency is created through the CONTEXT, once
        Assert.Equal(afterFirst, bmp.UploadedByteCount); // and never re-uploaded per frame
    }

    [Fact]
    public void DeviceLoss_ReuploadsFromShadow_AndRedrawsCorrectPixels()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var rt1 = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        using var rt2 = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        using var ctx1 = new Direct2DDrawingContext(rt1.RenderTarget, deviceContext: null, renderTargetManager: manager);
        using var source = ImageSource.FromBytes(TwoTonePng())!;

        RetainedBitmap bmp = source.GetBitmap(ctx1);
        long afterFirst = bmp.UploadedByteCount;

        manager.SimulateDeviceLoss(rt2.RenderTarget);

        // The framework keeps no CPU copy — the source's ContentLost subscription must have re-supplied
        // the whole surface from its shadow already (raised inline headless: no message loop pumping).
        Assert.False(bmp.IsContentLost);
        Assert.Equal(2 * afterFirst, bmp.UploadedByteCount);

        D2DOffscreenHarness.Surface surface = rt2.Capture(
            c =>
                c.DrawRetainedBitmap(
                    bmp,
                    dx: 0,
                    dy: 0,
                    dw: 8,
                    dh: 8,
                    sx: 0,
                    sy: 0,
                    sw: 8,
                    sh: 8,
                    BitmapInterpolation.NearestNeighbor
                ),
            manager
        );
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), surface.At(1, 1)); // pixels restored, not blank
        Assert.Equal(((byte)30, (byte)20, (byte)10, (byte)255), surface.At(6, 6));
    }

    [Fact]
    public void GetBitmap_FirstUploadFailure_DoesNotWedgeTheSource()
    {
        // If the initial upload throws after the bitmap was created, the source must roll the bitmap
        // back entirely — otherwise IsContentLost stays false on a blank bitmap and every later paint
        // silently draws nothing, with no retry path.
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        var fake = new RecordingDrawingContext
        {
            // Wrong-sized bitmap: the full-surface upload of the 8x8 shadow into a 2x2 bitmap throws.
            RetainedBitmapFactory = (_, _) => manager.CreateRetainedBitmap(scope.RenderTarget, 2, 2),
        };
        using var source = ImageSource.FromBytes(TwoTonePng())!;

        Assert.Throws<ArgumentOutOfRangeException>(() => source.GetBitmap(fake));

        fake.RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h);
        RetainedBitmap bmp = source.GetBitmap(fake);

        Assert.Equal(2, fake.RetainedBitmapCreations); // a fresh bitmap was created, not the wedged one reused
        Assert.Equal(8, bmp.Width);
        Assert.Equal(8L * 8 * 4, bmp.UploadedByteCount); // and the shadow actually reached it
    }

    [Fact]
    public void GetBitmap_WhenContentLostFlagStillSet_ReuploadsLazily()
    {
        // Covers the marshalled-ContentLost race: with a live message loop the re-upload callback is
        // queued via BeginInvoke, so a paint can observe IsContentLost before the callback ran. GetBitmap
        // must then restore the content itself rather than hand out a blank bitmap.
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        using var ctx = new Direct2DDrawingContext(scope.RenderTarget, deviceContext: null, renderTargetManager: manager);
        using var source = ImageSource.FromBytes(TwoTonePng())!;

        RetainedBitmap bmp = source.GetBitmap(ctx);
        long afterFirst = bmp.UploadedByteCount;
        bmp.IsContentLost = true;

        Assert.Same(bmp, source.GetBitmap(ctx));

        Assert.False(bmp.IsContentLost);
        Assert.Equal(2 * afterFirst, bmp.UploadedByteCount);
    }

    // ── Dispose semantics ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void Dispose_IsIdempotent_AndDisposesTheOwnedBitmap()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        using var ctx = new Direct2DDrawingContext(scope.RenderTarget, deviceContext: null, renderTargetManager: manager);
        var source = ImageSource.FromBytes(TwoTonePng())!;
        RetainedBitmap bmp = source.GetBitmap(ctx);

        source.Dispose();
        source.Dispose(); // idempotent

        var pixel = new byte[4];
        Assert.Throws<ObjectDisposedException>(() => bmp.CopyFromMemory(pixel, 4, 0, 0, 1, 1)); // bitmap went with the source
        Assert.Throws<ObjectDisposedException>(() => source.GetBitmap(ctx));
    }

    [Fact]
    public void Dispose_BeforeAnyPaint_IsSafe()
    {
        var source = ImageSource.FromBytes(TwoTonePng())!;
        source.Dispose();
        source.Dispose();
    }

    [Fact]
    public void Dispose_ThenDeviceLoss_DoesNotThrow()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var rt1 = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        using var rt2 = D2DOffscreenHarness.CreateStandaloneRenderTarget(8);
        using var ctx1 = new Direct2DDrawingContext(rt1.RenderTarget, deviceContext: null, renderTargetManager: manager);
        var source = ImageSource.FromBytes(TwoTonePng())!;
        source.GetBitmap(ctx1);

        source.Dispose();

        // The recreate walk skips disposed handles, so no ContentLost handler can fire. Note this
        // does NOT prove the source unsubscribed ContentLost on dispose — the event cannot be raised
        // on a disposed bitmap at all, so the unsubscribe is unobservable from here.
        manager.SimulateDeviceLoss(rt2.RenderTarget);
    }

    // ── Stream fakes ────────────────────────────────────────────────────────────────────────────

    /// <summary>Read-only, non-seekable, length-less stream that hands out a few bytes per read.</summary>
    private sealed class ChunkedReadOnlyStream(byte[] data, int chunkSize) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(chunkSize, Math.Min(count, data.Length - _position));
            Array.Copy(data, _position, buffer, offset, n);
            _position += n;
            return n;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ThrowingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("broken stream");

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
