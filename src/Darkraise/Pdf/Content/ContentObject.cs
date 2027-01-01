// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_textobject.cpp, cpdf_textstate.cpp, cpdf_contentmarks.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Pdf.Fonts;
using Darkraise.Pdf.Objects;
using Darkraise.Text.Unicode;

namespace Darkraise.Pdf.Content;

/// <summary>Something a page shows.</summary>
internal abstract class ContentObject(ContentMark? mark, DrawingState? state)
{
    /// <summary>The mark it is in, or null.</summary>
    internal ContentMark? Mark => mark;

    /// <summary>How it is drawn; null when the content was read for its texts alone.</summary>
    internal DrawingState? State => state;

    /// <summary>The box around it in the content's space.</summary>
    internal ContentBox Box { get; private protected set; }
}

/// <summary>A form, a page of its own that a page shows.</summary>
internal sealed class FormObject : ContentObject
{
    /// <param name="objects">What it shows, in its own space.</param>
    /// <param name="matrix">From its space to the space of what shows it.</param>
    /// <param name="dictionary">What the file says of it.</param>
    /// <param name="mark">The mark it is in, or null.</param>
    /// <param name="state">How it is drawn as a whole, or null.</param>
    internal FormObject(
        IReadOnlyList<ContentObject> objects,
        Matrix3x2 matrix,
        PdfDictionary dictionary,
        ContentMark? mark,
        DrawingState? state
    )
        : base(mark, state)
    {
        Objects = objects;
        Matrix = matrix;
        Dictionary = dictionary;
        if (objects.Count == 0)
            return;
        ContentBox box = objects[0].Box;
        for (int i = 1; i < objects.Count; i++)
            box = box.Union(objects[i].Box);
        Box = box.Transform(matrix);
    }

    internal IReadOnlyList<ContentObject> Objects { get; }

    internal Matrix3x2 Matrix { get; }

    internal PdfDictionary Dictionary { get; }

    /// <summary>What makes it a group, which is drawn as one object; null when it is none.</summary>
    internal PdfDictionary? Group =>
        Dictionary.GetDictionary("Group") is { } group && group.GetName("S") == "Transparency" ? group : null;
}

/// <summary>Lines and curves that are filled, stroked or both.</summary>
internal sealed class PathObject : ContentObject
{
    /// <param name="path">The lines and curves, in the content's space before its matrix.</param>
    /// <param name="matrix">From there to the space of what shows the content.</param>
    /// <param name="fill">Which points are filled; null for none.</param>
    /// <param name="lineWidth">How wide its lines are; null when none are drawn.</param>
    /// <param name="mark">The mark it is in, or null.</param>
    /// <param name="state">How it is drawn.</param>
    internal PathObject(
        ContentPath path,
        Matrix3x2 matrix,
        FillRule? fill,
        float? lineWidth,
        ContentMark? mark,
        DrawingState state
    )
        : base(mark, state)
    {
        Path = path;
        Matrix = matrix;
        Fill = fill;
        LineWidth = lineWidth;
        ContentBox box = path.Box;
        if (lineWidth is { } width)
            box = box.Grow(Math.Abs(width) / 2 * Math.Max(1, state.Join == LineJoin.Miter ? state.MiterLimit : 1.5f));
        // The thinnest line is a pixel wide, whatever its matrix.
        Box = box.Transform(matrix).Grow(lineWidth is null ? 0 : 0.5f);
    }

    internal ContentPath Path { get; }

    internal Matrix3x2 Matrix { get; }

    internal FillRule? Fill { get; }

    internal float? LineWidth { get; }
}

/// <summary>A picture, whose corners are those of the unit square.</summary>
internal sealed class ImageObject : ContentObject
{
    /// <param name="stream">The picture.</param>
    /// <param name="matrix">From the unit square to the space of what shows the content.</param>
    /// <param name="resources">Where the names of colour spaces are looked up.</param>
    /// <param name="mark">The mark it is in, or null.</param>
    /// <param name="state">How it is drawn.</param>
    internal ImageObject(PdfStream stream, Matrix3x2 matrix, PdfDictionary resources, ContentMark? mark, DrawingState state)
        : base(mark, state)
    {
        Stream = stream;
        Matrix = matrix;
        Resources = resources;
        Box = new ContentBox(0, 0, 1, 1).Transform(matrix);
    }

    internal PdfStream Stream { get; }

    internal Matrix3x2 Matrix { get; }

    internal PdfDictionary Resources { get; }
}

/// <summary>Colours that run into each other, all over what can be seen.</summary>
internal sealed class ShadingObject : ContentObject
{
    private const float Far = 1 << 24;

    /// <param name="shading">A dictionary or a stream.</param>
    /// <param name="matrix">From its space to the space of what shows the content.</param>
    /// <param name="mark">The mark it is in, or null.</param>
    /// <param name="state">How it is drawn.</param>
    internal ShadingObject(PdfObject shading, Matrix3x2 matrix, ContentMark? mark, DrawingState state)
        : base(mark, state)
    {
        Shading = shading;
        Matrix = matrix;
        Box = state.Clip?.Box ?? new ContentBox(-Far, -Far, Far, Far);
    }

    internal PdfObject Shading { get; }

    internal Matrix3x2 Matrix { get; }
}

/// <summary>A place in a page's content that is marked, such as the span of a word.</summary>
internal sealed class ContentMark
{
    /// <param name="around">The mark it is in, or null.</param>
    /// <param name="name">What it is.</param>
    /// <param name="properties">What the file says of it, or null.</param>
    /// <param name="work">What reading it counts for.</param>
    internal ContentMark(ContentMark? around, string name, PdfDictionary? properties, PdfWork work)
    {
        Around = around;
        OptionalContent = name == "OC" ? properties : null;
        Layer = OptionalContent is null ? around?.Layer : this;
        Reversed = name == "ReversedChars" ? this : around?.Reversed;
        if (properties?["ActualText"] is PdfString text)
        {
            ActualText = TextString.Read(text.Bytes, work);
            ReplacesWithText = ActualText.Any(value => value is (> '\u0080' and < '\uFFFD') or (>= ' ' and <= '~'));
            ReplacesToLeft =
                ReplacesWithText
                && ActualText
                    .EnumerateRunes()
                    .Any(letter => UnicodeProperties.GetBidiClass(letter.Value) is BidiClass.R or BidiClass.AL);
            Replacing = this;
        }
        else
        {
            Replacing = around?.Replacing;
        }
    }

    internal ContentMark? Around { get; }

    /// <summary>What says whether it is shown, or null.</summary>
    internal PdfDictionary? OptionalContent { get; }

    /// <summary>The nearest mark with <see cref="OptionalContent"/>, this one or one around it.</summary>
    internal ContentMark? Layer { get; }

    /// <summary>What is to be read in place of what the page shows here; null when it says nothing of that.</summary>
    internal string? ActualText { get; }

    /// <summary>Whether <see cref="ActualText"/> has a character that is seen.</summary>
    internal bool ReplacesWithText { get; }

    /// <summary>Whether <see cref="ActualText"/> has a letter that runs from right to left.</summary>
    internal bool ReplacesToLeft { get; }

    /// <summary>
    /// The nearest mark, this one or one around it, that says that a run read from right to left is shown from left to right
    /// (ISO 32000-1, 14.8.2.3.3).
    /// </summary>
    internal ContentMark? Reversed { get; }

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

    /// <summary>Whether what is drawn later is seen through the glyphs alone.</summary>
    internal bool IsClip => Mode >= 4 && Font is not DrawnFont;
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
    /// <param name="state">How it is drawn; null when the content was read for its texts alone.</param>
    /// <param name="transform">From the content's space, in which its lines are drawn, to that of what shows it.</param>
    /// <param name="cancellationToken">Stops the search for the glyphs' boxes.</param>
    internal TextObject(
        TextStyle style,
        Matrix3x2 matrix,
        ContentMark? mark,
        uint[] codes,
        float[] kernings,
        DrawingState? state,
        Matrix3x2 transform,
        CancellationToken cancellationToken
    )
        : base(mark, state)
    {
        Style = style;
        Font = style.Font!;
        Matrix = matrix;
        Transform = transform;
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

    internal Matrix3x2 Transform { get; }

    internal ReadOnlySpan<uint> Codes => _codes;

    internal ReadOnlySpan<float> Kernings => _kernings;

    /// <summary>How far the text moves the next one, in its own space.</summary>
    internal float Advance { get; private set; }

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
        ContentBox around = new ContentBox(
            Math.Min(low.X, high.X),
            Math.Min(low.Y, high.Y),
            Math.Max(low.X, high.X),
            Math.Max(low.Y, high.Y)
        ).Transform(Matrix);
        float width = Style.IsStroked ? Style.LineWidth / 2 : 0;
        Box = new ContentBox(around.Left - width, around.Bottom - width, around.Right + width, around.Top + width);
    }
}

/// <summary>A box of a page's content, with the precision its matrices have.</summary>
internal readonly record struct ContentBox(float Left, float Bottom, float Right, float Top)
{
    internal float Width => Right - Left;

    internal float Height => Top - Bottom;

    internal bool IsEmpty => Left >= Right || Bottom >= Top;

    internal bool Contains(Vector2 point) => point.X >= Left && point.X <= Right && point.Y >= Bottom && point.Y <= Top;

    internal ContentBox Union(ContentBox other) =>
        new(Math.Min(Left, other.Left), Math.Min(Bottom, other.Bottom), Math.Max(Right, other.Right), Math.Max(Top, other.Top));

    /// <summary>What two boxes share; empty at the origin when that is nothing.</summary>
    internal ContentBox Intersect(ContentBox other)
    {
        var shared = new ContentBox(
            Math.Max(Left, other.Left),
            Math.Max(Bottom, other.Bottom),
            Math.Min(Right, other.Right),
            Math.Min(Top, other.Top)
        );
        return shared.Left > shared.Right || shared.Bottom > shared.Top ? default : shared;
    }

    internal ContentBox Transform(in Matrix3x2 matrix)
    {
        Vector2 a = Vector2.Transform(new Vector2(Left, Bottom), matrix),
            b = Vector2.Transform(new Vector2(Right, Bottom), matrix),
            c = Vector2.Transform(new Vector2(Left, Top), matrix),
            d = Vector2.Transform(new Vector2(Right, Top), matrix),
            low = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d)),
            high = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return new ContentBox(low.X, low.Y, high.X, high.Y);
    }

    internal ContentBox Grow(float by) => new(Left - by, Bottom - by, Right + by, Top + by);

    internal PdfRectangle ToRectangle() => new(Left, Bottom, Right, Top);
}
