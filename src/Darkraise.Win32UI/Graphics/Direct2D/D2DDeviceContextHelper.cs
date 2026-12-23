namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

/// <summary>
/// Provides access to <c>ID2D1DeviceContext</c> methods via raw vtable calls.
/// Avoids declaring the 80+ stub methods that a full <c>[GeneratedComInterface]</c> would require.
/// </summary>
/// <remarks>
/// Obtain an instance via <see cref="TryCreate"/> after the <see cref="ID2D1HwndRenderTarget"/>
/// has been created. On Windows 7 or when the render target was created with a software device,
/// QueryInterface will fail and <see cref="IsAvailable"/> will be <c>false</c>.
/// </remarks>
internal sealed class D2DDeviceContextHelper : IDisposable
{
    // {e8f7fe7a-191c-466d-ad95-975678bda998}
    private static readonly Guid IID_ID2D1DeviceContext = new("e8f7fe7a-191c-466d-ad95-975678bda998");

    // {1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5}
    internal static readonly Guid CLSID_D2D1GaussianBlur = new("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5");

    // {C67EA361-1863-4E69-89DB-695D3E9A5B6B}
    internal static readonly Guid CLSID_D2D1Shadow = new("C67EA361-1863-4E69-89DB-695D3E9A5B6B");

    private IntPtr _deviceContext;

    private D2DDeviceContextHelper(IntPtr deviceContext)
    {
        _deviceContext = deviceContext;
    }

    /// <summary>
    /// Whether the <c>ID2D1DeviceContext</c> interface was obtained successfully.
    /// When <c>false</c>, callers must fall back to the render-target-level approximation.
    /// </summary>
    public bool IsAvailable => _deviceContext != IntPtr.Zero;

    /// <summary>The raw <c>ID2D1DeviceContext*</c> for vtable calls (CreateEffect/DrawImage).</summary>
    internal IntPtr Handle => _deviceContext;

    /// <summary>
    /// Try to obtain <c>ID2D1DeviceContext</c> from an existing render target via QueryInterface.
    /// Returns <c>null</c> if the render target does not support the interface (Windows 7 or a
    /// software rasterizer without the D3D 10.1+ runtime).
    /// </summary>
    /// <remarks>
    /// The native render-target pointer is obtained with <see cref="ComInterfaceMarshaller{T}"/>
    /// — which UNWRAPS the source-generated RCW to the real COM object — NOT
    /// <c>GetOrCreateComInterfaceForObject</c>, which builds a CCW around the managed wrapper that
    /// only exposes the declared interface (so the <c>ID2D1DeviceContext</c> QI always failed).
    /// </remarks>
    public static unsafe D2DDeviceContextHelper? TryCreate(ID2D1RenderTarget renderTarget)
    {
        IntPtr rtPtr = (IntPtr)ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged(renderTarget);
        if (rtPtr == IntPtr.Zero)
            return null;

        try
        {
            int hr = Marshal.QueryInterface(rtPtr, in IID_ID2D1DeviceContext, out IntPtr dcPtr);
            if (hr != 0 || dcPtr == IntPtr.Zero)
                return null;

            // dcPtr carries its own AddRef from QueryInterface — store it.
            return new D2DDeviceContextHelper(dcPtr);
        }
        finally
        {
            ComInterfaceMarshaller<ID2D1RenderTarget>.Free((void*)rtPtr);
        }
    }

    public void Dispose()
    {
        if (_deviceContext != IntPtr.Zero)
        {
            Marshal.Release(_deviceContext);
            _deviceContext = IntPtr.Zero;
        }
    }
}
