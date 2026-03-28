namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

/// <summary>
/// Helper for releasing COM objects created via <c>[GeneratedComInterface]</c>.
/// <c>Marshal.ReleaseComObject</c> does not work with source-generated COM (SYSLIB1099);
/// instead, obtain the IUnknown pointer and call <c>Marshal.Release</c>.
/// </summary>
internal static class ComHelper
{
    /// <summary>Release a source-generated COM object and null the reference.</summary>
    public static void Release<T>(ref T? comObject) where T : class
    {
        if (comObject is null) return;

        IntPtr punk = Marshal.GetIUnknownForObject(comObject);
        // GetIUnknownForObject adds a reference, so release twice:
        // once for the AddRef from GetIUnknownForObject, once for the original reference.
        Marshal.Release(punk);
        Marshal.Release(punk);
        comObject = null;
    }
}
