// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_streamparser.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Content;

/// <summary>Finds the end of an image that lies between the operators of a content stream.</summary>
internal static class InlineImage
{
    private const int BytesToJudge = 16;

    /// <summary>Goes on to the place after the image's <c>EI</c>, or nowhere when no image follows.</summary>
    /// <param name="reader">The content, after <c>BI</c>.</param>
    /// <param name="findColorSpace">The colour space of a name.</param>
    internal static void Skip(PdfReader reader, Func<string, PdfObject> findColorSpace)
    {
        long start = reader.Position;
        var entries = new Dictionary<string, PdfObject>();
        PdfToken token;
        while ((token = reader.Next()) == PdfToken.Name)
        {
            string key = GetFullKey(System.Text.Encoding.Latin1.GetString(reader.Text));
            if (reader.ReadObject(null) is { } value)
                entries[key] = value;
        }

        if (token != PdfToken.Keyword || !reader.IsKeyword("ID"u8))
        {
            reader.Position = start;
            return;
        }

        long data = reader.Position + (PdfReader.IsBlank(reader.Peek()) ? 1 : 0);
        var image = new PdfDictionary(entries);
        bool isPacked = image["Filter"] is PdfName or PdfArray { Count: > 0 };
        reader.Position = isPacked ? data : data + GetLength(image, findColorSpace);
        SkipToEnd(reader, isPacked);
    }

    // Packed data may hold the word too: it ends the image when what follows looks like operators.
    private static void SkipToEnd(PdfReader reader, bool isPacked)
    {
        int before = ' ';
        while (true)
        {
            int value = reader.Read();
            if (value < 0)
                return;
            if (value == 'E' && reader.Peek() == 'I' && (PdfReader.IsBlank(before) || before == '>'))
            {
                long end = reader.Position + 1;
                reader.Position = end;
                if (!PdfReader.IsRegular(reader.Peek()) && (!isPacked || IsFollowedByText(reader)))
                {
                    reader.Position = end;
                    return;
                }

                reader.Position = end - 1;
            }

            before = value;
        }
    }

    private static bool IsFollowedByText(PdfReader reader)
    {
        for (int i = 0; i < BytesToJudge; i++)
        {
            int value = reader.Read();
            if (value < 0)
                return true;
            if (value is < 32 or > 126 && !PdfReader.IsBlank(value) || value == 0)
                return false;
        }

        return true;
    }

    private static long GetLength(PdfDictionary image, Func<string, PdfObject> findColorSpace)
    {
        long bits = 1,
            components = 1;
        PdfObject space = image["ColorSpace"];
        if (space is not PdfNull)
        {
            bits = Math.Clamp(image.GetInt32("BitsPerComponent"), 0, 16);
            components = GetComponents(space, findColorSpace);
        }

        long row = ((Math.Max(image.GetInt32("Width"), 0) * bits * components) + 7) / 8;
        return Math.Min(row * Math.Max(image.GetInt32("Height"), 0), int.MaxValue);
    }

    private static int GetComponents(PdfObject space, Func<string, PdfObject> findColorSpace)
    {
        const int Unknown = 3;
        if (space is PdfName name)
        {
            switch (name.Value)
            {
                case "G" or "DeviceGray" or "CalGray":
                    return 1;
                case "RGB" or "DeviceRGB" or "CalRGB":
                    return 3;
                case "CMYK" or "DeviceCMYK":
                    return 4;
            }

            space = findColorSpace(name.Value);
            if (space is PdfName other)
                return other.Value is "DeviceGray" ? 1
                    : other.Value is "DeviceCMYK" ? 4
                    : Unknown;
        }

        if (space is not PdfArray { Count: > 0 } array)
            return Unknown;
        return (array[0] as PdfName)?.Value switch
        {
            "I" or "Indexed" or "Separation" or "CalGray" or "DeviceGray" or "G" => 1,
            "DeviceCMYK" or "CMYK" => 4,
            "DeviceN" => Math.Clamp((array[1] as PdfArray)?.Count ?? 1, 1, 32),
            "ICCBased" => Math.Clamp((array[1] as PdfStream)?.Dictionary.GetInt32("N", Unknown) ?? Unknown, 1, 4),
            _ => Unknown,
        };
    }

    private static string GetFullKey(string key) =>
        key switch
        {
            "BPC" => "BitsPerComponent",
            "CS" => "ColorSpace",
            "F" => "Filter",
            "H" => "Height",
            "W" => "Width",
            _ => key,
        };
}
