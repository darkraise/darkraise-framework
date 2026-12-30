namespace Darkraise.Win32UI.Core;

/// <summary>Reads what a drag from another program carries when it is no file: the address of a link or of a text.</summary>
internal static class DropTextReader
{
    private const uint DVASPECT_CONTENT = 1;
    private const uint TYMED_HGLOBAL = 1;
    private const int MaxCharacters = 8192;

    /// <summary>The dragged paths, or else the http or https address of the link or the text as one entry; empty for neither.</summary>
    public static IReadOnlyList<string> ReadFilesOrLink(IDataObject? dataObject)
    {
        if (HDropReader.ReadFileDropList(dataObject) is { Count: > 0 } files)
            return files;
        if (dataObject is null)
            return [];
        ushort link = (ushort)NativeMethods.RegisterClipboardFormatW("UniformResourceLocatorW");
        string? text = Read(dataObject, link) ?? Read(dataObject, (ushort)NativeConstants.CF_UNICODETEXT);
        return WebAddress(text) is { } address ? [address] : [];
    }

    /// <summary>
    /// The first line that holds something, when that is an http or https address; else null. No path gets through: Windows signs
    /// in to the server that a path such as <c>\\server\share</c> names, and a dragged link comes from anywhere.
    /// </summary>
    internal static string? WebAddress(string? text)
    {
        string? line = text
            ?.Split(['\r', '\n', '\0'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        return
            line is not null
            && !line.Any(char.IsControl)
            && Uri.TryCreate(line, UriKind.Absolute, out Uri? address)
            && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps)
            ? line
            : null;
    }

    private static string? Read(IDataObject dataObject, ushort clipboardFormat)
    {
        if (clipboardFormat == 0)
            return null;
        var format = new FORMATETC
        {
            cfFormat = clipboardFormat,
            ptd = IntPtr.Zero,
            dwAspect = DVASPECT_CONTENT,
            lindex = -1,
            tymed = TYMED_HGLOBAL,
        };
        if (dataObject.GetData(in format, out var medium) < 0)
            return null;
        try
        {
            return medium.tymed == TYMED_HGLOBAL ? ReadText(medium.unionMember) : null;
        }
        finally
        {
            NativeMethods.ReleaseStgMedium(ref medium);
        }
    }

    // The other program may have left out the character that ends the text.
    private static unsafe string? ReadText(IntPtr memory)
    {
        IntPtr start = memory == IntPtr.Zero ? IntPtr.Zero : NativeMethods.GlobalLock(memory);
        if (start == IntPtr.Zero)
            return null;
        try
        {
            int length = (int)Math.Min(NativeMethods.GlobalSize(memory) / sizeof(char), MaxCharacters);
            var characters = new ReadOnlySpan<char>((void*)start, length);
            int end = characters.IndexOf('\0');
            return new string(end < 0 ? characters : characters[..end]);
        }
        finally
        {
            NativeMethods.GlobalUnlock(memory);
        }
    }
}
