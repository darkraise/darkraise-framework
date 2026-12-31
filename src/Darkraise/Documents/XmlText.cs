using System.Text;
using System.Text.RegularExpressions;

namespace Darkraise.Documents;

/// <summary>Finds the encoding of an XML file, also where the file is wrong about it.</summary>
internal static partial class XmlText
{
    /// <summary>The text of a file, in the encoding it has.</summary>
    internal static string Decode(byte[] bytes)
    {
        switch (bytes)
        {
            case [0xEF, 0xBB, 0xBF, ..]:
                return Encoding.UTF8.GetString(bytes.AsSpan(3));
            case [0xFF, 0xFE, ..]:
                return Encoding.Unicode.GetString(bytes.AsSpan(2));
            case [0xFE, 0xFF, ..]:
                return Encoding.BigEndianUnicode.GetString(bytes.AsSpan(2));
            case [(byte)'<', 0, ..]:
                return Encoding.Unicode.GetString(bytes);
            case [0, (byte)'<', ..]:
                return Encoding.BigEndianUnicode.GetString(bytes);
        }

        Match declared = EncodingPattern().Match(Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 256)));
        if (declared.Success && Find(declared.Groups[1].Value) is { } encoding)
            return encoding.GetString(bytes);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Most old books are Russian, and their files say UTF-8 when a program did not know better.
            return Find("windows-1251")!.GetString(bytes);
        }
    }

    // Null for UTF-8, which is checked, and for ASCII, which is UTF-8 where the file is right about it; for a name nobody knows;
    // and for an encoding that is not the file's: in one that does not have the letters of ASCII, such as UTF-16, the declaration
    // would not have been found.
    private static Encoding? Find(string name)
    {
        try
        {
            Encoding? found = CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
            return
                found.CodePage != Encoding.UTF8.CodePage
                && found.CodePage != Encoding.ASCII.CodePage
                && found.GetString("<?xml"u8) == "<?xml"
                ? found
                : null;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    [GeneratedRegex("""^\s*<\?xml[^>]*?encoding\s*=\s*["']([^"']+)["']""")]
    private static partial Regex EncodingPattern();
}
