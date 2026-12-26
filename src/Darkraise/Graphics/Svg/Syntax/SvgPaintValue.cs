// Origin: https://github.com/linebender/svgtypes/blob/v0.15.3/src/paint.rs
// Version: svgtypes 0.15.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Syntax;

internal enum SvgPaintKind
{
    None,
    CurrentColor,
    Color,
    Url,
    ContextFill,
    ContextStroke,
}

/// <summary>The value of <c>fill</c> or <c>stroke</c>.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Color">The colour of <see cref="SvgPaintKind.Color"/>.</param>
/// <param name="Id">The element a <see cref="SvgPaintKind.Url"/> names.</param>
/// <param name="Fallback">What a <see cref="SvgPaintKind.Url"/> without an element stands for.</param>
internal sealed record SvgPaintValue(
    SvgPaintKind Kind,
    ColorRgba Color = default,
    string? Id = null,
    SvgPaintValue? Fallback = null
)
{
    private static readonly SvgPaintValue None = new(SvgPaintKind.None);
    private static readonly SvgPaintValue Current = new(SvgPaintKind.CurrentColor);

    internal static SvgPaintValue? Parse(string value)
    {
        ReadOnlySpan<char> text = value.AsSpan().Trim();
        switch (text)
        {
            case "none" or "inherit":
                return None;
            case "currentColor":
                return Current;
            case "context-fill":
                return new SvgPaintValue(SvgPaintKind.ContextFill);
            case "context-stroke":
                return new SvgPaintValue(SvgPaintKind.ContextStroke);
        }

        if (!text.StartsWith("url("))
            return SvgColors.Parse(text) is { } color ? new SvgPaintValue(SvgPaintKind.Color, color) : null;
        var reader = new SvgReader(text);
        if (!reader.TryReadUrl(out ReadOnlySpan<char> id))
        {
            // A link to another file finds nothing.
            int end = text.IndexOf(')');
            if (end < 0 || !text[..end].Contains('#') || text["url(".Length..end].Trim(" '\"").StartsWith("#"))
                return null;
            id = default;
            reader = new SvgReader(text[(end + 1)..]);
        }

        if (reader.IsDone())
            return new SvgPaintValue(SvgPaintKind.Url, Id: id.ToString());
        SvgPaintValue? fallback = reader.Rest.Trim() switch
        {
            "none" => None,
            "currentColor" => Current,
            _ => SvgColors.Parse(reader.Rest.Trim()) is { } other ? new SvgPaintValue(SvgPaintKind.Color, other) : null,
        };
        return fallback is null ? null : new SvgPaintValue(SvgPaintKind.Url, Id: id.ToString(), Fallback: fallback);
    }
}
