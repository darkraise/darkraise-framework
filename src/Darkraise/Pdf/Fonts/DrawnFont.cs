// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/font/cpdf_type3font.cpp, cpdf_type3char.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Globalization;
using System.Numerics;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>A font whose glyphs are drawn as pages are, a Type 3 font.</summary>
internal sealed class DrawnFont : SimpleFont
{
    private readonly PdfDictionary? _programs;
    private readonly int[] _widths = new int[256];
    private readonly (int Width, GlyphBox Box)[] _metrics = new (int, GlyphBox)[256];

    internal DrawnFont(PdfDictionary dictionary, PdfFile file, PdfWork work, CancellationToken cancellationToken)
        : base(dictionary, file, work, cancellationToken)
    {
        Matrix = PdfMatrix.Read(dictionary.GetArray("FontMatrix")) ?? Matrix3x2.Identity;
        Resources = dictionary.GetDictionary("Resources");
        if (dictionary.GetArray("FontBBox") is { } box)
        {
            Box = new GlyphBox(
                (int)Math.Floor(Scale(box, 0, Matrix.M11)),
                (int)Math.Floor(Scale(box, 1, Matrix.M22)),
                (int)Math.Ceiling(Scale(box, 2, Matrix.M11)),
                (int)Math.Ceiling(Scale(box, 3, Matrix.M22))
            );
        }

        int first = dictionary.GetInt32("FirstChar");
        if (dictionary.GetArray("Widths") is { } widths && first >= 0)
        {
            for (int i = 0; i < widths.Count && first + i < 256; i++)
                _widths[first + i] = Round(Scale(widths, i, Matrix.M11));
        }

        _programs = dictionary.GetDictionary("CharProcs");
        if (dictionary["Encoding"] is not PdfNull)
            ReadEncoding(false, false);
        for (int code = 0; code < 256; code++)
        {
            // PDFium looks at the codes alone, but the names mostly say more; one of a character without a meaning does not.
            if (
                GetName(Encoding, code) is { } name
                && FontEncodings.GetText(name) is var text
                && !text.Any(character => char.GetUnicodeCategory(character) == UnicodeCategory.PrivateUse)
            )
                Texts[code] = text;
        }

        for (uint code = 0; code < 256; code++)
        {
            if (GetProgram(code) is { } program)
                _metrics[code] = Measure(Decode(program, work, cancellationToken), work);
        }
    }

    /// <summary>From the glyphs' units to the text's.</summary>
    internal Matrix3x2 Matrix { get; }

    internal PdfDictionary? Resources { get; }

    /// <summary>What draws a code's glyph, or null.</summary>
    internal PdfStream? GetProgram(uint code) =>
        code < 256 && GetName(Encoding, (int)code) is { } name ? _programs?[name] as PdfStream : null;

    internal override int GetWidth(uint code)
    {
        uint index = code < 256 ? code : 0;
        return _widths[index] != 0 ? _widths[index] : _metrics[index].Width;
    }

    internal override GlyphBox GetBox(uint code) => code < 256 ? _metrics[code].Box : default;

    internal override int GetGlyph(uint code) => -1;

    private static double Scale(PdfArray array, int index, double scale) =>
        ((array[index] as PdfNumber)?.Value ?? 0) * scale * 1000;

    private static int Round(double value) =>
        (int)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);

    // A glyph's program says first how wide it is, and with d1 also its box.
    private (int Width, GlyphBox Box) Measure(ReadOnlyMemory<byte> program, PdfWork work)
    {
        const int MaxWords = 256;
        using var reader = new PdfReader(IO.ByteSource.FromMemory(program), File, work);
        Span<double> values = stackalloc double[6];
        for (int i = 0, count = 0; i < MaxWords && reader.Next() is var token and not PdfToken.End; i++)
        {
            if (token == PdfToken.Number)
            {
                if (count == values.Length)
                {
                    values[1..].CopyTo(values);
                    count--;
                }

                values[count++] = reader.Number;
                continue;
            }

            bool hasBox = reader.IsKeyword("d1"u8) && count == 6;
            if (token == PdfToken.Keyword && (hasBox || (reader.IsKeyword("d0"u8) && count >= 2)))
            {
                int width = (int)((Round(values[hasBox ? 0 : count - 2] * 1000) * PdfMatrix.GetHorizontalScale(Matrix)) + 0.5);
                return (
                    width,
                    hasBox && values[4] > values[2] && values[5] > values[3] ? Transform(values[2..]) : GetWholeBox(width)
                );
            }

            count = 0;
        }

        return (0, GetWholeBox(0));
    }

    private GlyphBox Transform(ReadOnlySpan<double> box)
    {
        ContentBox turned = new ContentBox(
            Round(box[0] * 1000),
            Round(box[1] * 1000),
            Round(box[2] * 1000),
            Round(box[3] * 1000)
        ).Transform(Matrix);
        return new GlyphBox(Round(turned.Left), Round(turned.Bottom), Round(turned.Right), Round(turned.Top));
    }

    // A glyph that does not say its box may be anywhere in the font's.
    private GlyphBox GetWholeBox(int width) =>
        new(
            Math.Min(Box.Left, 0),
            Box.Bottom,
            width > 0 ? width : Math.Max(Box.Right, 1),
            Box.Top > Box.Bottom ? Box.Top : Box.Bottom + 1000
        );
}
