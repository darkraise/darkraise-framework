using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>Makes the values of a file.</summary>
internal static class Values
{
    // The bytes that PDFDocEncoding gives other characters than ASCII does, or none.
    private static readonly SearchValues<char> s_otherInPdfDoc = SearchValues.Create(
        "\u0018\u0019\u001A\u001B\u001C\u001D\u001E\u001F\u007F"
    );

    internal static PdfNumber Integer(long value) => PdfNumber.Create(value, true);

    internal static PdfNumber Number(double value) => PdfNumber.Create(value, value == Math.Floor(value));

    internal static PdfName Name(string name) => new(name);

    internal static PdfArray Array(params IEnumerable<PdfObject> items) => new([.. items]);

    internal static PdfArray Numbers(params IEnumerable<double> numbers) => new([.. numbers.Select(Number)]);

    internal static PdfArray Matrix(in Matrix3x2D m) =>
        Numbers(((double[])[m.M11, m.M21, m.M12, m.M22, m.Tx, m.Ty]).Select(value => Math.Round(value, 8)));

    /// <summary>The reference that a value is, when there is an object it leads to.</summary>
    internal static PdfReference? AsReference(PdfObject? value) => value is PdfReference { IsMissing: false } held ? held : null;

    /// <summary>A dictionary without the entries whose value is null.</summary>
    internal static PdfDictionary Dictionary(params ReadOnlySpan<(string Key, PdfObject? Value)> entries)
    {
        var all = new Dictionary<string, PdfObject>(entries.Length);
        foreach ((string key, PdfObject? value) in entries)
        {
            if (value is not null)
                all[key] = value;
        }

        return new PdfDictionary(all);
    }

    /// <summary>A dictionary with other values for some entries; null leaves one out.</summary>
    internal static PdfDictionary With(this PdfDictionary dictionary, params ReadOnlySpan<(string Key, PdfObject? Value)> entries)
    {
        var all = new Dictionary<string, PdfObject>(dictionary.Entries);
        foreach ((string key, PdfObject? value) in entries)
        {
            if (value is null)
                all.Remove(key);
            else
                all[key] = value;
        }

        return new PdfDictionary(all);
    }

    /// <summary>
    /// A text outside of pages: its characters when they are ASCII, or else UTF-16. U+001B is left out, which begins the name
    /// of a language in such a text.
    /// </summary>
    internal static PdfString Text(string text)
    {
        text = text.Replace("\u001B", "", StringComparison.Ordinal);
        return Ascii.IsValid(text) && !text.AsSpan().ContainsAny(s_otherInPdfDoc)
            ? new PdfString(Encoding.ASCII.GetBytes(text), false)
            : new PdfString(Unicode(text), true);
    }

    /// <summary>An address, which is ASCII (ISO 32000-2, 12.6.4.8): other characters are written as RFC 3987 says.</summary>
    internal static PdfString Address(string address)
    {
        var bytes = new List<byte>(address.Length);
        foreach (byte value in Encoding.UTF8.GetBytes(address))
        {
            if (value < 0x80)
                bytes.Add(value);
            else
                bytes.AddRange(Encoding.ASCII.GetBytes($"%{value:X2}"));
        }

        return new PdfString([.. bytes], false);
    }

    internal static byte[] Unicode(string text)
    {
        byte[] bytes = new byte[2 + (2 * text.Length)];
        bytes[0] = 0xFE;
        bytes[1] = 0xFF;
        for (int i = 0; i < text.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2 + (2 * i)), text[i]);
        return bytes;
    }

    internal static PdfString Date(DateTimeOffset time)
    {
        string text = time.ToString("'D:'yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        string zone =
            time.Offset == TimeSpan.Zero ? "Z" : time.ToString("zzz", CultureInfo.InvariantCulture).Replace(':', '\'') + "'";
        return Text(text + zone);
    }
}
