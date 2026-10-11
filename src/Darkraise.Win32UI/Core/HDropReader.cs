namespace Darkraise.Win32UI.Core;

/// <summary>Pulls the CF_HDROP file list out of a drag's data object.</summary>
internal static class HDropReader
{
    private const ushort CF_HDROP = 15;
    private const uint DVASPECT_CONTENT = 1;
    private const uint TYMED_HGLOBAL = 1;

    /// <summary>The dragged paths, or an empty list when the data object carries no file-drop list.</summary>
    public static IReadOnlyList<string> ReadFileDropList(IDataObject? dataObject)
    {
        if (dataObject is null)
            return [];

        var format = new FORMATETC
        {
            cfFormat = CF_HDROP,
            ptd = IntPtr.Zero,
            dwAspect = DVASPECT_CONTENT,
            lindex = -1,
            tymed = TYMED_HGLOBAL,
        };

        if (dataObject.GetData(in format, out var medium) < 0)
            return [];

        try
        {
            return medium.tymed == TYMED_HGLOBAL ? ReadHDrop(medium.unionMember) : [];
        }
        finally
        {
            NativeMethods.ReleaseStgMedium(ref medium);
        }
    }

    /// <summary>The paths inside an HDROP handle.</summary>
    public static IReadOnlyList<string> ReadHDrop(IntPtr hDrop)
    {
        if (hDrop == IntPtr.Zero)
            return [];

        var count = NativeMethods.DragQueryFileW(hDrop, 0xFFFFFFFF, IntPtr.Zero, 0);
        if (count == 0)
            return [];

        var files = new string[count];
        for (uint i = 0; i < count; i++)
        {
            // Returns the character count excluding the terminator, so the buffer needs one more.
            var length = NativeMethods.DragQueryFileW(hDrop, i, IntPtr.Zero, 0);
            var buffer = new char[length + 1];
            uint copied;
            unsafe
            {
                fixed (char* p = buffer)
                    copied = NativeMethods.DragQueryFileW(hDrop, i, (IntPtr)p, (uint)buffer.Length);
            }
            files[i] = new string(buffer, 0, (int)copied);
        }
        return files;
    }
}
