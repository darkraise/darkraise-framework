using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Pdf;
using Darkraise.Pdf.Filters;
using Darkraise.Pdf.Objects;

namespace Darkraise.Tests.Pdf;

/// <summary>Writes all that was read of a PDF file, in the form tools/conformance/pdf_generate.py compares with qpdf.</summary>
internal static class PdfDump
{
    internal static string Write(PdfDocument document)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"version {document.Version}\n");
        text.Append(CultureInfo.InvariantCulture, $"encrypted {document.IsEncrypted}\n");
        text.Append(CultureInfo.InvariantCulture, $"root {Write(document.File.Trailer.GetWritten("Root"))}\n");
        foreach (int number in document.File.Numbers)
        {
            PdfObject value = document.File.Load(number);
            if (value is PdfNull)
                continue;
            string written = value is PdfStream stream ? $"{Write(stream.Dictionary)} stream {WriteData(stream)}" : Write(value);
            text.Append(CultureInfo.InvariantCulture, $"obj {number} {written}\n");
        }

        return text.ToString();
    }

    internal static string WritePages(PdfDocument document) =>
        string.Join(
            ", ",
            document.Pages.Select(page =>
            {
                PdfRectangle box = page.CropBox;
                (double width, double height) = page.Rotation % 180 == 0 ? (box.Width, box.Height) : (box.Height, box.Width);
                return string.Create(CultureInfo.InvariantCulture, $"{width:0.##}x{height:0.##}@{page.Rotation}");
            })
        );

    internal static string Write(PdfObject? value) =>
        value switch
        {
            null or PdfNull => "null",
            PdfBoolean flag => flag.Value ? "true" : "false",
            PdfNumber number => (number.Value + 0.0).ToString("0.########", CultureInfo.InvariantCulture) is var digits
            && digits == "-0"
                ? "0"
                : digits,
            PdfName name => WriteName(name.Value),
            PdfString text => $"<{Convert.ToHexStringLower(text.Bytes)}>",
            PdfArray array => $"[{string.Join(' ', array.Items.Select(Write))}]",
            PdfDictionary dictionary =>
                $"<<{string.Join(' ', dictionary.Entries.Where(entry => entry.Value is not PdfNull).OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => $"{WriteName(entry.Key)} {Write(entry.Value)}"))}>>",
            PdfReference reference => $"{reference.Number} {reference.Generation} R",
            _ => throw new ArgumentException($"There is no text for {value.GetType()}."),
        };

    private static string WriteName(string name) => "/" + Convert.ToHexStringLower(Encoding.Latin1.GetBytes(name));

    private static string WriteData(PdfStream stream)
    {
        const long Most = 1 << 28;
        try
        {
            PdfStreamData data = stream.Decode(new PdfWork(Most, "streams"), Most);
            string hash = Convert.ToHexStringLower(SHA256.HashData(data.Bytes.Span))[..16];
            return $"{data.Picture?.ToString() ?? "data"} {data.Bytes.Length} {hash}{(data.IsComplete ? "" : " partial")}";
        }
        catch (FileFormatException)
        {
            return "undecoded";
        }
    }
}
