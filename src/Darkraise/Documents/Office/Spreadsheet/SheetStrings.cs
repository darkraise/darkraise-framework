using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>The texts of a workbook.</summary>
internal static class SheetStrings
{
    private static readonly SearchValues<char> s_hexadecimal = SearchValues.Create("0123456789ABCDEFabcdef");

    /// <summary>Reads the texts that cells share.</summary>
    internal static List<string> Read(OfficePackage package, string? path)
    {
        var strings = new List<string>();
        using PartReader? xml = package.OpenXml(path);
        if (xml is null)
            return strings;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "si")
                continue;
            package.Count();
            strings.Add(ReadText(xml));
        }

        return strings;
    }

    /// <summary>Reads a text that may be in pieces of different looks. How it is pronounced is left out.</summary>
    internal static string ReadText(PartReader xml)
    {
        string text = "";
        StringBuilder? longer = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "t")
                Add(xml.ReadText());
            else if (xml.Name == "r")
            {
                int inner = xml.Depth;
                while (xml.NextChild(inner))
                {
                    if (xml.Name == "t")
                        Add(xml.ReadText());
                }
            }
        }

        return Decode(longer?.ToString() ?? text);

        void Add(string piece)
        {
            if (text.Length == 0)
                text = piece;
            else
                (longer ??= new StringBuilder(text)).Append(piece);
        }
    }

    /// <summary>Reads characters that XML does not have, which are written as <c>_x000D_</c>.</summary>
    internal static string Decode(string text)
    {
        if (!text.Contains("_x", StringComparison.Ordinal))
            return text;
        var plain = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (IsEscape(text, i))
            {
                plain.Append((char)ushort.Parse(text.AsSpan(i + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 6;
            }
            else
                plain.Append(text[i]);
        }

        return plain.ToString();
    }

    internal static string Encode(string text)
    {
        var escaped = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is < ' ' and not ('\t' or '\n') or '\uFFFE' or '\uFFFF' || (text[i] == '_' && IsEscape(text, i)))
                escaped.Append(CultureInfo.InvariantCulture, $"_x{(int)text[i]:X4}_");
            else
                escaped.Append(text[i]);
        }

        return escaped.ToString();
    }

    private static bool IsEscape(string text, int at) =>
        at + 6 < text.Length
        && text[at] == '_'
        && text[at + 1] == 'x'
        && text[at + 6] == '_'
        && text.AsSpan(at + 2, 4).IndexOfAnyExcept(s_hexadecimal) < 0;
}
