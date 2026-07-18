namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

/// <summary>
/// Helper for releasing COM objects created via <c>[GeneratedComInterface]</c>.
/// Generated COM wrappers implement <see cref="IDisposable"/> which calls
/// <c>IUnknown::Release</c> on the underlying native pointer.
/// </summary>
internal static class ComHelper
{
    /// <summary>Release a source-generated COM object and null the reference.</summary>
    public static void Release<T>(ref T? comObject)
        where T : class
    {
        if (comObject is null)
            return;
        if (comObject is IDisposable d)
            d.Dispose();
        comObject = null;
    }

    /// <summary>
    /// Release a raw (non-source-generated) COM pointer, e.g. an <c>ID2D1Bitmap*</c> obtained via an
    /// <c>out IntPtr</c> parameter. No-op for <see cref="IntPtr.Zero"/>.
    /// </summary>
    public static void ReleaseRaw(IntPtr comPtr)
    {
        if (comPtr != IntPtr.Zero)
            Marshal.Release(comPtr);
    }
}
