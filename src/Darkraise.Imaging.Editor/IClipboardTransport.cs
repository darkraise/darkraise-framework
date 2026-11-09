using System.Collections.Immutable;
using Darkraise.Imaging.Formats.Clipboard;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Transport-level formats, which are not the codec's: CF_BITMAP has no codec form because the shell
/// normalizes an HBITMAP to DIBV5 bytes with GetDIBits before the codec sees it (doc 12 §Clipboard).
/// </summary>
public enum ClipboardSourceFormat : byte
{
    Png,
    DibV5,
    Dib,
    Bitmap,
    HdropPaths,
}

public sealed class ClipboardBusyException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The Win32 clipboard, reduced to what the shell needs. The format preference order, the CF_BITMAP
/// normalization mapping and the retry policy deliberately live in <see cref="ClipboardService"/>, not
/// here, so all three are headless-testable; the real implementation is D1.
/// </summary>
public interface IClipboardTransport
{
    IReadOnlyList<ClipboardSourceFormat> AvailableFormats();
    ReadOnlyMemory<byte> ReadBytes(ClipboardSourceFormat format);
    ImmutableArray<string> ReadPaths();
    void WriteTransaction(ClipboardPayload payload);

    /// <summary>The clipboard's Unicode text, or null when it carries none. Throws <see cref="ClipboardBusyException"/> while another process holds it.</summary>
    string? ReadText() => null;

    /// <summary>Replaces the clipboard's contents with <paramref name="text"/>. Throws <see cref="ClipboardBusyException"/> while another process holds it.</summary>
    void WriteText(string text) => throw new NotSupportedException("This clipboard does not carry text.");
}
