using Darkraise.Graphics.Svg.Scene;
using Darkraise.Text.FontCollections;

namespace Darkraise.Graphics.Svg.Text;

internal enum SvgTextAnchor
{
    Start,
    Middle,
    End,
}

/// <summary>What the element of a character says of its place alone.</summary>
internal struct SvgCharacter
{
    internal double? X;
    internal double? Y;
    internal double MoveX;
    internal double MoveY;

    /// <summary>In degrees.</summary>
    internal double Turn;
}

/// <summary>A stretch of text placed as one: its first character has a place of its own, or it follows a path.</summary>
internal sealed class SvgTextChunk
{
    internal required int FirstCharacter { get; init; }

    internal required SvgTextAnchor Anchor { get; init; }

    internal SvgPathLine? Line { get; init; }

    internal double LineOffset { get; init; }

    internal System.Text.StringBuilder Text { get; } = new();

    /// <summary>For each code unit, its character's number in the whole text, where hidden characters count too.</summary>
    internal List<int> Numbers { get; } = [];

    internal List<SvgTextSpan> Spans { get; } = [];
}

/// <summary>A part of a chunk that looks alike.</summary>
internal sealed record SvgTextSpan
{
    internal int Start { get; init; }

    internal int End { get; set; }

    internal SvgFill? Fill { get; init; }

    internal SvgStroke? Stroke { get; init; }

    internal bool IsStrokeFirst { get; init; }

    internal bool IsVisible { get; init; }

    internal required SvgTextFont Font { get; init; }

    internal required double Size { get; init; }

    internal double LetterSpacing { get; init; }

    internal double WordSpacing { get; init; }

    /// <summary>How long the span is made, or null.</summary>
    internal double? Length { get; init; }

    /// <summary>Whether the glyphs are stretched to that length, instead of the space between them.</summary>
    internal bool StretchesGlyphs { get; init; }

    /// <summary>The name of the line of the font that lies on the text's line, such as <c>middle</c>.</summary>
    internal string? Baseline { get; init; }

    /// <summary>How far each element around the span raises it: a length, or null with a name.</summary>
    internal IReadOnlyList<(double Length, string? Name)> Shifts { get; init; } = [];

    internal SvgDecoration? Underline { get; init; }

    internal SvgDecoration? Overline { get; init; }

    internal SvgDecoration? LineThrough { get; init; }

    /// <summary>Two parts that look alike are still two.</summary>
    public bool Equals(SvgTextSpan? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}

/// <summary>What decides which glyphs show a text. Two that are equal may join their letters.</summary>
/// <param name="Families">The names, separated by line ends.</param>
/// <param name="Request">The style.</param>
/// <param name="Language">The language as a BCP 47 tag, or null.</param>
/// <param name="HasSmallCapitals">Whether lower-case letters are shown as small capitals.</param>
/// <param name="HasKerning">Whether pairs of letters are moved closer.</param>
/// <param name="HasLigatures">Whether letters may join, which they do not when they are set apart.</param>
internal sealed record SvgTextFont(
    string Families,
    FontRequest Request,
    string? Language,
    bool HasSmallCapitals,
    bool HasKerning,
    bool HasLigatures
);

/// <summary>The colours of a line along the text.</summary>
internal sealed record SvgDecoration(SvgFill? Fill, SvgStroke? Stroke);
