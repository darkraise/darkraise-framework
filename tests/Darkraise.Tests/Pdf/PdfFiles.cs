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

    internal static string Stream(string entries, string data) =>
        $"<<{entries}/Length {data.Length}>>\nstream\n{data}\nendstream";
}
