// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_textobject.cpp, cpdf_textstate.cpp, cpdf_contentmarks.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Pdf.Fonts;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Content;

/// <summary>Something a page shows.</summary>
internal abstract class ContentObject;

/// <summary>A form, a page of its own that a page shows.</summary>
/// <param name="objects">What it shows, in its own space.</param>
/// <param name="matrix">From its space to the space of what shows it.</param>
internal sealed class FormObject(IReadOnlyList<ContentObject> objects, Matrix3x2 matrix) : ContentObject
{
    internal IReadOnlyList<ContentObject> Objects => objects;

    internal Matrix3x2 Matrix => matrix;
}

/// <summary>A place in a page's content that is marked, such as the span of a word.</summary>
internal sealed class ContentMark
{
    internal ContentMark(ContentMark? around, PdfDictionary? properties, PdfWork work)
    {
        Around = around;
        if (properties?["ActualText"] is PdfString text)
        {
            ActualText = TextString.Read(text.Bytes, work);
            Replacing = this;
        }
        else
        {
            Replacing = around?.Replacing;
        }
    }

    internal ContentMark? Around { get; }

    /// <summary>What is to be read in place of what the page shows here; null when it says nothing of that.</summary>
    internal string? ActualText { get; }

    /// <summary>The nearest mark with an <see cref="ActualText"/>, this one or one around it.</summary>
    internal ContentMark? Replacing { get; }
}

/// <summary>How texts are shown.</summary>
internal readonly record struct TextStyle(
    PdfFont? Font,
    float Size,
    float CharacterSpacing,
    float WordSpacing,
    int Mode,
    float LineWidth
)
{
    /// <summary>Whether the glyphs' outlines are drawn.</summary>
    internal bool IsStroked => Mode is 1 or 2 or 5 or 6;
}

/// <summary>What one operator shows of a text.</summary>
internal sealed class TextObject : ContentObject
{
    private const int CodesBetweenChecks = 64;

    private readonly uint[] _codes;
    private readonly float[] _kernings;
    private readonly float[] _positions;

    /// <param name="style">How it is shown.</param>
    /// <param name="matrix">From the text's space to the content's, with the place where the text begins.</param>
    /// <param name="mark">The mark it is in, or null.</param>
    /// <param name="codes">Its codes.</param>
    /// <param name="kernings">What comes off the distance after each code, in thousandths of the size.</param>
    /// <param name="cancellationToken">Stops the search for the glyphs' boxes.</param>
    internal TextObject(
        TextStyle style,
        Matrix3x2 matrix,
        ContentMark? mark,
        uint[] codes,
        float[] kernings,
        CancellationToken cancellationToken
    )
    {
        Style = style;
        Font = style.Font!;
        Matrix = matrix;
        Mark = mark;
        _codes = codes;
        _kernings = kernings;
        _positions = new float[codes.Length];
        Place(cancellationToken);
    }

    internal TextStyle Style { get; }

    internal PdfFont Font { get; }

    internal float Size => Style.Size;

    internal Matrix3x2 Matrix { get; }

    internal Vector2 Position => Matrix.Translation;

    internal ContentMark? Mark { get; }

    internal ReadOnlySpan<uint> Codes => _codes;

    internal ReadOnlySpan<float> Kernings => _kernings;

    /// <summary>How far the text moves the next one, in its own space.</summary>
    internal float Advance { get; private set; }

    /// <summary>The box around it in the content's space.</summary>
    internal TextBox Box { get; private set; }

    /// <summary>The size of a text whose line is the horizontal axis.</summary>
    internal float HorizontalSize => Math.Abs(PdfMatrix.GetHorizontalScale(Matrix) * Size);

    /// <summary>Where a code's glyph begins, in the text's space.</summary>
    internal Vector2 GetOrigin(int index)
    {
        float position = _positions[index];
        if (Font is not CompositeFont { IsVertical: true } font)
            return new Vector2(position, 0);
        (int x, int y) = font.GetVerticalOrigin(_codes[index]);
        return new Vector2(-Size * x / 1000, position - (Size * y / 1000));
    }

    /// <summary>How far a code moves the next one, in the text's space.</summary>
    internal float GetAdvance(uint code) =>
        (Font is CompositeFont { IsVertical: true } font ? font.GetVerticalAdvance(code) : Font.GetWidth(code)) * (Size / 1000);

    private void Place(CancellationToken cancellationToken)
    {
        float at = 0;
        var low = new Vector2(10_000);
        var high = new Vector2(-10_000);
        var vertical = Font is CompositeFont { IsVertical: true } composite ? composite : null;
        bool hasSpace = Style.WordSpacing != 0 && (Font is not CompositeFont || Font.GetLength(' ') == 1);
        for (int i = 0; i < _codes.Length; i++)
        {
            if (i % CodesBetweenChecks == 0)
                cancellationToken.ThrowIfCancellationRequested();
            uint code = _codes[i];
            _positions[i] = at;
            GlyphBox box = Font.GetBox(code);
            Vector2 first,
                last;
            if (vertical is not null)
            {
                (int x, int y) = vertical.GetVerticalOrigin(code);
                first = new Vector2(box.Left - x, at + ((box.Bottom - y) * Size / 1000));
                last = new Vector2(box.Right - x, at + ((box.Top - y) * Size / 1000));
                at += vertical.GetVerticalAdvance(code) * Size / 1000;
            }
            else
            {
                first = new Vector2(at + (box.Left * Size / 1000), box.Bottom);
                last = new Vector2(at + (box.Right * Size / 1000), box.Top);
                at += Font.GetWidth(code) * Size / 1000;
            }

            low = Vector2.Min(low, Vector2.Min(first, last));
            high = Vector2.Max(high, Vector2.Max(first, last));
            if (code == ' ' && hasSpace)
                at += Style.WordSpacing;
            at += Style.CharacterSpacing;
            at -= _kernings[i] * Size / 1000;
        }

        Advance = at;
        // PDFium leaves out a text whose glyphs show nothing. Its characters are known all the same when the font is
        // damaged, or has no glyphs because a picture shows them.
        if (Math.Abs(high.X - low.X) < 0.01f && Array.Exists(_codes, code => Font.GetText(code).Trim().Length > 0))
        {
            const int HalfColumn = 500;
            low = vertical is null
                ? new Vector2(Math.Min(0, at), Math.Min(Font.Descent, 0))
                : new Vector2(-HalfColumn, Math.Min(0, at));
            high = vertical is null
                ? new Vector2(Math.Max(0, at), Math.Max(Font.Ascent, 1))
                : new Vector2(HalfColumn, Math.Max(0, at));
        }

        Vector2 scale = vertical is not null ? new Vector2(Size / 1000, 1) : new Vector2(1, Size / 1000);
        low *= scale;
        high *= scale;
        TextBox around = new TextBox(
            Math.Min(low.X, high.X),
            Math.Min(low.Y, high.Y),
            Math.Max(low.X, high.X),
            Math.Max(low.Y, high.Y)
        ).Transform(Matrix);
        float width = Style.IsStroked ? Style.LineWidth / 2 : 0;
        Box = new TextBox(around.Left - width, around.Bottom - width, around.Right + width, around.Top + width);
    }
}

/// <summary>A box around text, with the precision texts are placed with.</summary>
internal readonly record struct TextBox(float Left, float Bottom, float Right, float Top)
{
    internal float Width => Right - Left;

    internal float Height => Top - Bottom;

    internal bool IsEmpty => Left >= Right || Bottom >= Top;

    internal bool Contains(Vector2 point) => point.X >= Left && point.X <= Right && point.Y >= Bottom && point.Y <= Top;

    internal TextBox Union(TextBox other) =>
        new(Math.Min(Left, other.Left), Math.Min(Bottom, other.Bottom), Math.Max(Right, other.Right), Math.Max(Top, other.Top));

    /// <summary>What two boxes share; empty at the origin when that is nothing.</summary>
    internal TextBox Intersect(TextBox other)
    {
        var shared = new TextBox(
            Math.Max(Left, other.Left),
            Math.Max(Bottom, other.Bottom),
            Math.Min(Right, other.Right),
            Math.Min(Top, other.Top)
        );
        return shared.Left > shared.Right || shared.Bottom > shared.Top ? default : shared;
    }

    internal TextBox Transform(in Matrix3x2 matrix)
    {
        Vector2 a = Vector2.Transform(new Vector2(Left, Bottom), matrix),
            b = Vector2.Transform(new Vector2(Right, Bottom), matrix),
            c = Vector2.Transform(new Vector2(Left, Top), matrix),
            d = Vector2.Transform(new Vector2(Right, Top), matrix),
            low = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d)),
            high = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return new TextBox(low.X, low.Y, high.X, high.Y);
    }

    internal PdfRectangle ToRectangle() => new(Left, Bottom, Right, Top);
}
