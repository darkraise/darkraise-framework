namespace Darkraise.Win32UI.Core;

using System.Runtime.InteropServices;

// A bounded RGNDATAHEADER followed by exactly two physical client rectangles.
// A larger region simply falls back to the bounding box from BeginPaint.
[StructLayout(LayoutKind.Sequential)]
internal struct UpdateRegion
{
    internal uint HeaderSize,
        Type,
        Count,
        RegionBytes;
    internal RECT Bounds,
        First,
        Second;

    internal static UpdateRegion ReadWindow(IntPtr hwnd)
    {
        var region = NativeMethods.CreateRectRgn(0, 0, 0, 0);
        if (region == IntPtr.Zero)
            return default;
        try
        {
            const int complexRegion = 3;
            return NativeMethods.GetUpdateRgn(hwnd, region, false) == complexRegion ? Read(region) : default;
        }
        finally
        {
            NativeMethods.DeleteObject(region);
        }
    }

    internal static unsafe UpdateRegion Read(IntPtr region)
    {
        uint bytes = (uint)sizeof(UpdateRegion);
        return NativeMethods.GetRegionData(region, bytes, out var data) == bytes ? data : default;
    }

    internal readonly bool CanSplit(RECT paint)
    {
        // BeginPaint can deliver a different update. Never trim a changed
        // bounding rectangle or a region whose decomposition we did not read.
        if (
            Count != 2
            || Type != 1
            || HeaderSize != 32
            || Bounds.Left != paint.Left
            || Bounds.Right != paint.Right
            || Bounds.Top != paint.Top
            || Bounds.Bottom != paint.Bottom
        )
            return false;
        long area = (long)paint.Width * paint.Height;
        long dirty = (long)First.Width * First.Height + (long)Second.Width * Second.Height;
        // A second traversal is only worthwhile for well separated updates.
        return dirty > 0 && dirty <= area / 3;
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [LibraryImport("user32.dll")]
    internal static partial int GetUpdateRgn(IntPtr hwnd, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool erase);

    [LibraryImport("gdi32.dll")]
    internal static partial uint GetRegionData(IntPtr region, uint size, out UpdateRegion data);
}
