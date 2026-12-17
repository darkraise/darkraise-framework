namespace Darkraise.Win32UI.Graphics.Direct2D;

/// <summary>
/// Manages an <see cref="ID2D1HwndRenderTarget"/> for a specific HWND.
/// Handles creation, resize, and device loss recovery.
/// </summary>
internal sealed class D2DRenderTargetManager : IDisposable
{
    private ID2D1HwndRenderTarget? _renderTarget;
    private D2DDeviceContextHelper? _deviceContextHelper;
    private readonly IntPtr _hwnd;

    // FX-01: retained-bitmap registry + device generation. Weak references so a caller forgetting to
    // Dispose a RetainedBitmap doesn't keep it (and its native ID2D1Bitmap) alive from here. The
    // generation counter is bumped on device-loss recreation (a later FX-01 part); Task 9 only stamps
    // and exposes it.
    private readonly List<WeakReference<RetainedBitmap>> _retainedBitmaps = new();
    private int _deviceGeneration;

    // Opt into CPU (WARP) rendering via DRUI_SOFTWARE_RENDER=1. Hardware D2D
    // surfaces are not reliably readable by GDI BitBlt/PrintWindow on some
    // configurations (headless/CI, screenshot harnesses, degraded GPU state);
    // the software target renders deterministically and is GDI-capturable.
    private static readonly bool s_softwareRender = Environment.GetEnvironmentVariable("DRUI_SOFTWARE_RENDER") is "1" or "true";

    // Present without waiting for the display's vertical sync via
    // DRUI_PRESENT_IMMEDIATELY=1. A diagnostic for measuring what presentation
    // costs inside a paint; frames may tear, so it is not a setting for normal use.
    private static readonly D2D1_PRESENT_OPTIONS s_presentOptions = PresentOptionsFor(
        Environment.GetEnvironmentVariable("DRUI_PRESENT_IMMEDIATELY")
    );

    internal static D2D1_PRESENT_OPTIONS PresentOptionsFor(string? value) =>
        value is "1" or "true" ? D2D1_PRESENT_OPTIONS.Immediately : D2D1_PRESENT_OPTIONS.None;

    private readonly Func<float>? _scaleSource;

    /// <param name="hwnd">The window the render target draws into.</param>
    /// <param name="scaleSource">The owner's UI scale. Null keeps the HWND's own monitor DPI.</param>
    public D2DRenderTargetManager(IntPtr hwnd, Func<float>? scaleSource = null)
    {
        _hwnd = hwnd;
        _scaleSource = scaleSource;
    }

    /// <summary>
    /// The DPI drawing maps through: 96 times the owner's UI scale, or the HWND's own DPI without a scale
    /// source. <see cref="Create"/>, <see cref="Recreate"/> and <see cref="ApplyScale"/> all read it, so a
    /// device-loss recreation cannot drop the zoom.
    /// </summary>
    internal float RenderDpi()
    {
        if (_scaleSource is not null)
            return 96f * _scaleSource();
        uint dpi = Core.DpiUtil.WindowDpi(_hwnd);
        return dpi == 0 ? 96f : dpi;
    }

    public ID2D1HwndRenderTarget RenderTarget =>
        _renderTarget ?? throw new InvalidOperationException("Render target not created");

    /// <summary>
    /// The <c>ID2D1DeviceContext</c> wrapper, or <c>null</c> if QueryInterface failed.
    /// Available after <see cref="Create"/> succeeds; check <see cref="D2DDeviceContextHelper.IsAvailable"/>
    /// before calling effect APIs.
    /// </summary>
    public D2DDeviceContextHelper? DeviceContext => _deviceContextHelper;

    public bool IsCreated => _renderTarget is not null;

    /// <summary>
    /// True once a whole paint has been presented on the current target, so its retained pixels may
    /// back a partial paint. A new, recreated or resized target, or a failed EndDraw, clears it.
    /// </summary>
    internal bool ContentValid { get; set; }

    /// <summary>Create the render target for the HWND.</summary>
    public void Create()
    {
        if (_renderTarget is not null)
            return;

        // Layout, hit-testing and drawing all run in logical units, and this DPI makes D2D map them to
        // physical pixels. At 96 DPI and zoom 1.0 this degrades to the old 1-DIP == 1-px behavior.
        float dpi = RenderDpi();

        var rtProps = new D2D1_RENDER_TARGET_PROPERTIES
        {
            Type = s_softwareRender ? D2D1_RENDER_TARGET_TYPE.Software : D2D1_RENDER_TARGET_TYPE.Default,
            PixelFormat = new D2D1_PIXEL_FORMAT { Format = DxgiFormat.B8G8R8A8_UNORM, AlphaMode = D2D1_ALPHA_MODE.Premultiplied },
            DpiX = dpi,
            DpiY = dpi,
            Usage = D2D1_RENDER_TARGET_USAGE.None,
            MinLevel = D2D1_FEATURE_LEVEL.Default,
        };

        Core.NativeMethods.GetClientRect(_hwnd, out var rect);

        var hwndProps = new D2D1_HWND_RENDER_TARGET_PROPERTIES
        {
            Hwnd = _hwnd,
            PixelSize = new D2D1_SIZE_U((uint)rect.Width, (uint)rect.Height),
            // Retained always: a partial repaint draws over the last frame.
            PresentOptions = D2D1_PRESENT_OPTIONS.RetainContents | s_presentOptions,
        };

        int hr = D2DFactoryManager.D2DFactory.CreateHwndRenderTarget(in rtProps, in hwndProps, out var rt);
        System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
        _renderTarget = rt;
        ContentValid = false;

        // Attempt to upgrade to ID2D1DeviceContext (Windows 8+).
        // Failure is expected on Windows 7 or software devices — not a fatal error.
        _deviceContextHelper = D2DDeviceContextHelper.TryCreate(rt);
    }

    /// <summary>Resize the render target (call on WM_SIZE).</summary>
    /// <returns>true if the render target was resized; false if device loss triggered recreation.</returns>
    public bool Resize(uint width, uint height)
    {
        if (_renderTarget is null)
            return true;
        ContentValid = false;
        var size = new D2D1_SIZE_U(width, height);
        int hr = _renderTarget.Resize(in size);
        if (hr == D2DErrors.D2DERR_RECREATE_TARGET)
        {
            Recreate();
            return false;
        }
        System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
        return true;
    }

    /// <summary>
    /// Resize the render target to <paramref name="width"/>×<paramref name="height"/> physical pixels and,
    /// when the resize hit device loss and forced a recreation, rebuild <paramref name="context"/> against
    /// the fresh target.
    /// </summary>
    /// <remarks>
    /// Every HWND that owns a render target should resize through here rather than calling
    /// <see cref="Resize"/> directly: <see cref="Resize"/> recreates the target internally on device loss
    /// and reports it only through its return value, so a caller that ignores the result silently leaves
    /// <paramref name="context"/> wrapping a released native pointer — a resize would then mask (and
    /// outlive) the device-loss recovery.
    /// </remarks>
    public void ResizeAndRebind(ref Direct2DDrawingContext? context, uint width, uint height)
    {
        if (Resize(width, height))
            return;

        context?.Dispose();
        // Pass the manager: a context this method hands back must not be less capable than one built
        // by hand, and retained-bitmap allocation goes through the manager's registry.
        context = new Direct2DDrawingContext(RenderTarget, DeviceContext, this);
    }

    /// <summary>Re-read <see cref="RenderDpi"/> after the owner's scale changed (a monitor move or a zoom
    /// change) so logical drawing units keep mapping to physical pixels.</summary>
    public void ApplyScale()
    {
        float dpi = RenderDpi();
        _renderTarget?.SetDpi(dpi, dpi);
    }

    /// <summary>Check if device is lost and needs recreation.</summary>
    public static bool CheckDeviceLost(int endDrawHr)
    {
        return endDrawHr == D2DErrors.D2DERR_RECREATE_TARGET;
    }

    /// <summary>Recreate after device loss, repopulating every live retained bitmap (D28).</summary>
    public void Recreate()
    {
        Dispose();
        Create();
        RecreateBitmaps(RenderTarget);
    }

    /// <summary>
    /// Repopulate every live, non-disposed retained bitmap against <paramref name="renderTarget"/> at a
    /// freshly-bumped device generation: release each handle's stale native pointer, allocate a fresh
    /// one, and raise <see cref="RetainedBitmap.ContentLost"/> (D28 — the framework keeps no CPU shadow
    /// copy, so the bitmap comes back empty and the owner re-uploads the whole frame).
    ///
    /// Prunes dead weak references AND disposed handles. A disposed handle's <c>Dispose()</c> already
    /// ran and will never release a pointer allocated for it after the fact — so
    /// <c>NativeBitmap == IntPtr.Zero</c> (the disposed marker) is checked and the handle is skipped
    /// BEFORE calling CreateBitmap, not filtered out afterward, or a fresh native bitmap would leak into
    /// a handle nothing will ever release.
    /// </summary>
    private unsafe void RecreateBitmaps(ID2D1RenderTarget renderTarget)
    {
        _deviceGeneration++;
        PruneRetainedBitmaps();
        // Content-loss callbacks may dispose and allocate other images, changing the registry.
        var pending = _retainedBitmaps.ToArray();
        for (int i = pending.Length - 1; i >= 0; i--)
        {
            if (!pending[i].TryGetTarget(out var handle) || handle.NativeBitmap == IntPtr.Zero)
                continue;

            var size = new D2D1_SIZE_U((uint)handle.Width, (uint)handle.Height);
            var props = new D2D1_BITMAP_PROPERTIES
            {
                PixelFormat = new D2D1_PIXEL_FORMAT
                {
                    Format = DxgiFormat.B8G8R8A8_UNORM,
                    AlphaMode = D2D1_ALPHA_MODE.Premultiplied,
                },
                DpiX = 96f,
                DpiY = 96f,
            };

            int hr = renderTarget.CreateBitmap(size, IntPtr.Zero, 0, (IntPtr)(&props), out IntPtr native);
            if (hr < 0)
            {
                // Device-loss recovery is best-effort: one bitmap that fails to recreate (device still
                // resetting, transient OOM) must not abort recovery of the remaining handles or escape
                // into the paint handler and wedge rendering permanently. Flag it content-lost so nothing
                // trusts its stale surface; it stays registered and is retried on the next recreation.
                handle.IsContentLost = true;
                continue;
            }

            handle.RecreateNative(native, _deviceGeneration); // releases the old pointer; raises ContentLost
        }
    }

    /// <summary>
    /// Test seam (FX-01 part 5): drives the device-loss recreate walk against an explicit render target
    /// instead of the HWND-bound <see cref="Create"/> path — <see cref="Create"/> calls
    /// <c>CreateHwndRenderTarget</c>, which needs a real HWND, and the suite's HwndGuard throws on any
    /// <c>NativeWindow.CreateHandle</c>. Tests pass a second, distinct offscreen render target (see
    /// <c>D2DOffscreenHarness.CreateStandaloneRenderTarget</c>) so recreation is proven against a
    /// genuinely new target, matching the shape of real device loss, without ever creating a window.
    /// </summary>
    internal void SimulateDeviceLoss(ID2D1RenderTarget renderTarget) => RecreateBitmaps(renderTarget);

    /// <summary>Current device generation, bumped on device-loss recreation (FX-01, later part). Test hook.</summary>
    internal int DeviceGeneration => _deviceGeneration;

    /// <summary>Count of registry entries whose weak reference still resolves to a live bitmap. Test hook.</summary>
    internal int LiveRetainedBitmapCount
    {
        get
        {
            int count = 0;
            foreach (var wr in _retainedBitmaps)
            {
                if (wr.TryGetTarget(out _))
                    count++;
            }
            return count;
        }
    }

    /// <summary>
    /// Allocate a native <c>ID2D1Bitmap</c> against <paramref name="renderTarget"/>, register it in the
    /// live-bitmap registry, and stamp it with the current device generation (FX-01 part 1; device-loss
    /// recreation lands in a later part). Takes the render target explicitly rather than reading the
    /// HWND-bound <see cref="RenderTarget"/> property, so a <see cref="Direct2DDrawingContext"/> wrapping
    /// a non-HWND target — e.g. the software DC render target the offscreen test harness binds — can
    /// still allocate through this manager's registry/generation bookkeeping without a real window.
    /// </summary>
    internal unsafe RetainedBitmap CreateRetainedBitmap(ID2D1RenderTarget renderTarget, int width, int height)
    {
        int max = (int)renderTarget.GetMaximumBitmapSize();
        RetainedBitmap.ValidateDimensions(width, height, max);

        var size = new D2D1_SIZE_U((uint)width, (uint)height);
        var props = new D2D1_BITMAP_PROPERTIES
        {
            PixelFormat = new D2D1_PIXEL_FORMAT { Format = DxgiFormat.B8G8R8A8_UNORM, AlphaMode = D2D1_ALPHA_MODE.Premultiplied },
            DpiX = 96f,
            DpiY = 96f,
        };

        int hr = renderTarget.CreateBitmap(size, IntPtr.Zero, 0, (IntPtr)(&props), out IntPtr native);
        System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);

        return AdoptRetainedBitmap(native, width, height);
    }

    internal RetainedBitmap AdoptRetainedBitmap(IntPtr native, int width, int height)
    {
        try
        {
            var handle = new RetainedBitmap(native, width, height, _deviceGeneration, this);
            PruneRetainedBitmaps();
            _retainedBitmaps.Add(new WeakReference<RetainedBitmap>(handle));
            return handle;
        }
        catch
        {
            ComHelper.ReleaseRaw(native);
            throw;
        }
    }

    private void PruneRetainedBitmaps() =>
        _retainedBitmaps.RemoveAll(static reference =>
            !reference.TryGetTarget(out var bitmap) || bitmap.NativeBitmap == IntPtr.Zero
        );

    public void Dispose()
    {
        _deviceContextHelper?.Dispose();
        _deviceContextHelper = null;

        if (_renderTarget is not null)
        {
            ComHelper.Release(ref _renderTarget);
        }
        GC.SuppressFinalize(this);
    }
}
