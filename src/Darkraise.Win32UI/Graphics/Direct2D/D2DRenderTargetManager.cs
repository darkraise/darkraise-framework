namespace Darkraise.Win32UI.Graphics.Direct2D;

/// <summary>
/// Manages an <see cref="ID2D1HwndRenderTarget"/> for a specific HWND.
/// Handles creation, resize, and device loss recovery.
/// </summary>
internal sealed class D2DRenderTargetManager : IDisposable
{
    private ID2D1HwndRenderTarget? _renderTarget;
    private readonly IntPtr _hwnd;

    public D2DRenderTargetManager(IntPtr hwnd)
    {
        _hwnd = hwnd;
    }

    public ID2D1HwndRenderTarget RenderTarget => _renderTarget
        ?? throw new InvalidOperationException("Render target not created");

    public bool IsCreated => _renderTarget is not null;

    /// <summary>Create the render target for the HWND.</summary>
    public void Create()
    {
        if (_renderTarget is not null) return;

        var rtProps = new D2D1_RENDER_TARGET_PROPERTIES
        {
            Type = D2D1_RENDER_TARGET_TYPE.Default,
            PixelFormat = new D2D1_PIXEL_FORMAT
            {
                Format = DxgiFormat.B8G8R8A8_UNORM,
                AlphaMode = D2D1_ALPHA_MODE.Premultiplied,
            },
            DpiX = 0, DpiY = 0,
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

        int hr = D2DFactoryManager.D2DFactory.CreateHwndRenderTarget(
            in rtProps, in hwndProps, out var rt);
        System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
        _renderTarget = rt;
    }

    /// <summary>Resize the render target (call on WM_SIZE).</summary>
    public void Resize(uint width, uint height)
    {
        if (_renderTarget is null) return;
        var size = new D2D1_SIZE_U(width, height);
        _renderTarget.Resize(in size);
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
        if (_renderTarget is not null)
        {
            ComHelper.Release(ref _renderTarget);
        }
    }
}
