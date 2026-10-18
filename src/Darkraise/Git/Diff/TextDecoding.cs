using System.Globalization;
using System.Text;
using System.Text.Unicode;

namespace Darkraise.Git.Diff;

public static class TextDecoding
{
    // git's own heuristic (buffer_is_binary): a NUL byte in the first 8000 bytes.
    internal const int BinarySniffLength = 8000;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly UTF32Encoding Utf32BigEndian = new(bigEndian: true, byteOrderMark: true);

    static TextDecoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    // The ANSI code page of the current culture, used for text that is not valid UTF-8.
    internal static int DefaultFallbackCodePage
    {
        get
        {
            var codePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return codePage is <= 0 or 65001 ? 1252 : codePage;
        }
    }

    public static string Decode(ReadOnlySpan<byte> bytes, string? workingTreeEncoding = null) =>
        Decode(bytes, workingTreeEncoding, DefaultFallbackCodePage);

    internal static string Decode(ReadOnlySpan<byte> bytes, string? workingTreeEncoding, int fallbackCodePage)
    {
        if (TryDetectBom(bytes, out var bomEncoding, out var bomLength))
            return bomEncoding.GetString(bytes[bomLength..]);
        if (TryGetEncoding(workingTreeEncoding, out var declared))
            return declared.GetString(bytes);
        return Utf8.IsValid(bytes) ? Utf8NoBom.GetString(bytes) : Fallback(fallbackCodePage).GetString(bytes);
    }

    public static bool LooksBinary(ReadOnlySpan<byte> bytes)
    {
        // UTF-16 and UTF-32 text is full of NUL bytes; a byte-order mark says it is text all the same.
        if (TryDetectBom(bytes, out var encoding, out _) && encoding is not UTF8Encoding)
            return false;
        return bytes[..Math.Min(bytes.Length, BinarySniffLength)].IndexOf((byte)0) >= 0;
    }

    internal static Encoding Fallback(int codePage)
    {
        try
        {
            return Encoding.GetEncoding(codePage);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }

    internal static bool TryDetectBom(ReadOnlySpan<byte> bytes, out Encoding encoding, out int length)
    {
        // UTF-32 LE must be tested before UTF-16 LE: FF FE 00 00 starts with the UTF-16 LE mark.
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00]))
            (encoding, length) = (Encoding.UTF32, 4);
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF]))
            (encoding, length) = (Utf32BigEndian, 4);
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            (encoding, length) = (Utf8NoBom, 3);
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            (encoding, length) = (Encoding.Unicode, 2);
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            (encoding, length) = (Encoding.BigEndianUnicode, 2);
        else
        {
            (encoding, length) = (Utf8NoBom, 0);
            return false;
        }
        return true;
    }

    // working-tree-encoding takes iconv names such as UTF-16LE-BOM or SHIFT-JIS.
    private static bool TryGetEncoding(string? name, out Encoding encoding)
    {
        encoding = Utf8NoBom;
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var trimmed = name.Trim();
        if (trimmed.EndsWith("-BOM", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        foreach (var candidate in new[] { trimmed, trimmed.Replace('-', '_') })
        {
            try
            {
                encoding = Encoding.GetEncoding(candidate);
                return true;
            }
            catch (ArgumentException)
            {
                // Try the next spelling.
            }
        }
        return false;
    }
}
