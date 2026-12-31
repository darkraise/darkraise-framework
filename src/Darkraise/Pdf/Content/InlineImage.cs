// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_streamparser.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;
using Darkraise.Pdf.Color;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Content;

/// <summary>Reads an image that lies between the operators of a content stream.</summary>
internal static class InlineImage
{
    private const int BytesToJudge = 16;

    /// <summary>Reads the image and goes on to the place after its <c>EI</c>.</summary>
    /// <param name="reader">The content, after <c>BI</c>.</param>
    /// <param name="source">The bytes of the content.</param>
    /// <param name="findColorSpace">The colour space of a name.</param>
    /// <returns>The image; null when none follows, and then the place stays.</returns>
    internal static PdfStream? Read(PdfReader reader, IByteSource source, Func<string, PdfObject> findColorSpace)
    {
        long start = reader.Position;
        var entries = new Dictionary<string, PdfObject>();
        var shortened = new HashSet<string>();
        PdfToken token;
        while ((token = reader.Next()) == PdfToken.Name)
        {
            string written = System.Text.Encoding.Latin1.GetString(reader.Text),
                key = GetFullKey(written);
            // Where a key is given twice, its short form counts.
            if (key != written)
                shortened.Add(key);
            if (reader.ReadObject(null) is { } value && (key != written || !shortened.Contains(key)))
                entries[key] = value;
        }

        if (token != PdfToken.Keyword || !reader.IsKeyword("ID"u8))
        {
            reader.Position = start;
            return null;
        }

        if (
            entries.TryGetValue("ColorSpace", out PdfObject? space)
            && space is PdfName spaceName
            && DeviceColorSpace.Find(spaceName.Value) is null
            && findColorSpace(spaceName.Value) is not PdfNull and var found
        )
        {
            entries["ColorSpace"] = found;
        }

        long data = reader.Position + (PdfReader.IsBlank(reader.Peek()) ? 1 : 0);
        var image = new PdfDictionary(entries);
        bool isPacked = image["Filter"] is PdfName or PdfArray { Count: > 0 };
        // Data that is said to be longer than what is left ends with it.
        reader.Position = isPacked ? data : Math.Min(data + GetLength(image, findColorSpace), Math.Max(data, source.Length));
        long end = SkipToEnd(reader, isPacked);
        return new PdfStream(image, source, data, Math.Max(end - data, 0), null);
    }

    // Tells where the data ends. Packed data may hold the word too: it ends the image when what follows looks like operators.
    private static long SkipToEnd(PdfReader reader, bool isPacked)
    {
        int before = ' ';
        while (true)
        {
            int value = reader.Read();
            if (value < 0)
                return reader.Position;
            if (value == 'E' && reader.Peek() == 'I' && (PdfReader.IsBlank(before) || before == '>'))
            {
                long end = reader.Position + 1;
                reader.Position = end;
                if (!PdfReader.IsRegular(reader.Peek()) && (!isPacked || IsFollowedByText(reader)))
                {
                    reader.Position = end;
                    return end - 2;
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

        long row = ((Math.Max(image.GetInt32("Width"), 0) * bits * components) + 7) / 8,
            height = Math.Max(image.GetInt32("Height"), 0);
        return height > 0 && row > int.MaxValue / height ? int.MaxValue : row * height;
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
            "D" => "Decode",
            "DP" => "DecodeParms",
            "F" => "Filter",
            "H" => "Height",
            "I" => "Interpolate",
            "IM" => "ImageMask",
            "W" => "Width",
            _ => key,
        };
}
