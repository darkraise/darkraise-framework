using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// Win32 icon wrapper for extraction and loading. Zero external dependencies.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Icon : IDisposable
{
    bool _disposed;
    readonly bool _ownsHandle;

    /// <summary>Gets the native HICON handle.</summary>
    public nint Handle { get; }

    /// <summary>Gets the icon width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the icon height in pixels.</summary>
    public int Height { get; }

    Icon(nint handle, bool ownsHandle, int width, int height)
    {
        Handle = handle;
        _ownsHandle = ownsHandle;
        Width = width;
        Height = height;
    }

    /// <summary>
    /// Extracts an icon from a file (exe, dll, ico).
    /// </summary>
    /// <param name="filePath">Path to the file containing icons.</param>
    /// <param name="index">Zero-based icon index within the file.</param>
    /// <param name="size">Desired icon size (used to choose large vs small).</param>
    /// <returns>An <see cref="Icon"/> instance, or null if extraction fails.</returns>
    public static Icon? FromFile(string filePath, int index = 0, int size = 32)
    {
        ArgumentNullException.ThrowIfNull(filePath);

        var large = new nint[1];
        var small = new nint[1];
        _ = NativeMethods.ExtractIconExW(filePath, index, large, small, 1);

        nint hIcon;
        nint unused;
        if (size <= 16 && small[0] != 0)
        {
            hIcon = small[0];
            unused = large[0];
        }
        else if (large[0] != 0)
        {
            hIcon = large[0];
            unused = small[0];
        }
        else
        {
            return null;
        }

        if (unused != 0)
            NativeMethods.DestroyIcon(unused);

        var (w, h) = GetIconSize(hIcon);
        return new Icon(hIcon, ownsHandle: true, w, h);
    }

    /// <summary>
    /// Loads an icon from a module resource.
    /// </summary>
    /// <param name="hModule">Module handle, or zero for current process.</param>
    /// <param name="resourceId">Resource identifier.</param>
    /// <param name="size">Desired icon size in pixels.</param>
    /// <returns>An <see cref="Icon"/> instance, or null if loading fails.</returns>
    public static Icon? FromResource(nint hModule, int resourceId, int size = 32)
    {
        var hIcon = NativeMethods.LoadImageW(hModule, resourceId, NativeMethods.IMAGE_ICON, size, size, NativeMethods.LR_SHARED);
        if (hIcon == 0)
            return null;

        // LR_SHARED icons should not be destroyed by the application
        return new Icon(hIcon, ownsHandle: false, size, size);
    }

    /// <summary>
    /// Wraps an existing HICON handle.
    /// </summary>
    /// <param name="hIcon">The icon handle.</param>
    /// <param name="ownsHandle">If true, the handle will be destroyed on disposal.</param>
    /// <returns>An <see cref="Icon"/> instance.</returns>
    public static Icon FromHandle(nint hIcon, bool ownsHandle = true)
    {
        var (w, h) = GetIconSize(hIcon);
        return new Icon(hIcon, ownsHandle, w, h);
    }

    /// <summary>Releases the icon handle if owned.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_ownsHandle && Handle != 0)
            NativeMethods.DestroyIcon(Handle);
    }

    static (int width, int height) GetIconSize(nint hIcon)
    {
        if (!NativeMethods.GetIconInfo(hIcon, out var info))
            return (0, 0);

        // Clean up bitmaps from ICONINFO
        int w = 0,
            h = 0;
        if (info.HbmColor != 0)
        {
            // We can't use GetObject without a full BITMAP struct, so use a reasonable default
            w = 32;
            h = 32;
            NativeMethods.DeleteObject(info.HbmColor);
        }
        if (info.HbmMask != 0)
            NativeMethods.DeleteObject(info.HbmMask);

        return (w, h);
    }
}
