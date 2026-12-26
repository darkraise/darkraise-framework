using System.Globalization;
using System.Text;

namespace Darkraise.Tests.Pdf;

/// <summary>Writes small PDF files. Their texts are Latin-1, a byte for each character.</summary>
internal static class PdfFiles
{
    internal const string Catalog = "<</Type/Catalog/Pages 2 0 R>>";
    internal const string Pages = "<</Type/Pages/Kids[3 0 R]/Count 1/MediaBox[0 0 200 100]>>";
    internal const string Page = "<</Type/Page/Parent 2 0 R>>";

    /// <summary>A file of one page with objects 1, 2 and 3, and what is given as objects 4 and on.</summary>
    internal static byte[] Create(params string[] objects) => Write([Catalog, Pages, Page, .. objects]);

    /// <summary>A file with a cross-reference table, whose first object is the catalog.</summary>
    internal static byte[] Write(params string[] objects)
    {
        var text = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(text.Length);
            text.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        int start = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
            text.Append(CultureInfo.InvariantCulture, $"{offset:0000000000} 00000 n \n");
        text.Append(
            CultureInfo.InvariantCulture,
            $"trailer\n<</Root 1 0 R/Size {objects.Length + 1}>>\nstartxref\n{start}\n%%EOF\n"
        );
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    /// <summary>
    /// A file of one page with a cross-reference stream, and the object streams 4 and 5, which hold the numbers 11 and 12,
    /// each of them 1.
    /// </summary>
    internal static byte[] Pack(string first, string second, string widths = "1 2 1")
    {
        var text = new StringBuilder("%PDF-1.7\n");
        var entries = new Dictionary<int, string> { [11] = "\x02\0\x04\0", [12] = "\x02\0\x05\0" };
        string[] objects = [Catalog, Pages, Page, Pack(first, 11), Pack(second, 12)];
        for (int i = 0; i < objects.Length; i++)
        {
            entries[i + 1] = $"\x01{(char)(text.Length >> 8)}{(char)(text.Length & 0xFF)}\0";
            text.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        int start = text.Length;
        string data = string.Concat(Enumerable.Range(0, 13).Select(number => entries.GetValueOrDefault(number, "\0\0\0\0")));
        text.Append("6 0 obj\n").Append(Stream($"/Type/XRef/Root 1 0 R/Size 13/W[{widths}]", data));
        text.Append(CultureInfo.InvariantCulture, $"\nendobj\nstartxref\n{start}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(text.ToString());

        static string Pack(string own, int number) => Stream($"/Type/ObjStm{own}", $"{number} 0 1 ");
    }

    internal static string Stream(string entries, string data) =>
        $"<<{entries}/Length {data.Length}>>\nstream\n{data}\nendstream";
}
