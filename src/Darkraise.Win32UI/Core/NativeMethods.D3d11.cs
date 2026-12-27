using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // Direct3D 11 — the device of the model renderer and of the window capture

    [LibraryImport("d3d11.dll")]
    internal static partial int D3D11CreateDevice(
        IntPtr adapter,
        int driverType,
        IntPtr software,
        uint flags,
        IntPtr featureLevels,
        uint featureLevelCount,
        uint sdkVersion,
        out IntPtr device,
        out int featureLevel,
        out IntPtr immediateContext
    );

    /// <summary>Wraps an <c>IDXGIDevice</c> as the <c>IDirect3DDevice</c> the Windows Runtime takes.</summary>
    [LibraryImport("d3d11.dll")]
    internal static unsafe partial int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, nint* graphicsDevice);
}
