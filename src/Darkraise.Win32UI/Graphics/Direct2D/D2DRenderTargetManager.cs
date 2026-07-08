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

    // Opt into CPU (WARP) rendering via DRUI_SOFTWARE_RENDER=1. Hardware D2D
    // surfaces are not reliably readable by GDI BitBlt/PrintWindow on some
    // configurations (headless/CI, screenshot harnesses, degraded GPU state);
    // the software target renders deterministically and is GDI-capturable.
    private static readonly bool s_softwareRender = Environment.GetEnvironmentVariable("DRUI_SOFTWARE_RENDER") is "1" or "true";

    public D2DRenderTargetManager(IntPtr hwnd)
    {
        _hwnd = hwnd;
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

    /// <summary>Create the render target for the HWND.</summary>
    public void Create()
    {
        if (_renderTarget is not null)
            return;

        // The window's own per-monitor DPI (not 0 = system DPI): layout, hit-testing and
        // drawing all run in logical units, and this DPI makes D2D map them to physical
        // pixels. At 96 DPI this degrades to the old 1-DIP == 1-px behavior.
        uint dpi = Core.NativeMethods.GetDpiForWindow(_hwnd);
        if (dpi == 0)
            dpi = 96;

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
            PresentOptions = D2D1_PRESENT_OPTIONS.None,
        };

        int hr = D2DFactoryManager.D2DFactory.CreateHwndRenderTarget(in rtProps, in hwndProps, out var rt);
        System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
        _renderTarget = rt;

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

    /// <summary>Adopt a new DPI (call on WM_DPICHANGED) so logical drawing units keep mapping to physical pixels.</summary>
    public void SetDpi(uint dpi)
    {
        _renderTarget?.SetDpi(dpi, dpi);
    }

    /// <summary>Check if device is lost and needs recreation.</summary>
    public bool CheckDeviceLost(int endDrawHr)
    {
        return endDrawHr == D2DErrors.D2DERR_RECREATE_TARGET;
    }

    /// <summary>Recreate after device loss.</summary>
    public void Recreate()
    {
        Dispose();
        Create();
    }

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
