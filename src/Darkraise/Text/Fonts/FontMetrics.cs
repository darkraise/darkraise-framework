namespace Darkraise.Text.Fonts;

/// <summary>The line metrics of a face at one location, in font units.</summary>
public sealed record FontMetrics
{
    internal FontMetrics() { }

    /// <summary>The distance from the baseline to the top of the line.</summary>
    public float Ascender { get; internal init; }

    /// <summary>The distance from the baseline to the bottom of the line, negative below the baseline.</summary>
    public float Descender { get; internal init; }

    /// <summary>The extra space between two lines.</summary>
    public float LineGap { get; internal init; }

    /// <summary>The height of the capital letters, or null when the font does not say.</summary>
    public float? CapHeight { get; internal init; }

    /// <summary>The height of the lowercase x, or null when the font does not say.</summary>
    public float? XHeight { get; internal init; }

    /// <summary>The <c>post</c> table's underline position, or null without one.</summary>
    public float? UnderlinePosition { get; internal init; }

    /// <summary>The underline's thickness, or null without a <c>post</c> table.</summary>
    public float? UnderlineThickness { get; internal init; }

    /// <summary>The top of the strikeout line, or null without an <c>OS/2</c> table.</summary>
    public float? StrikeoutPosition { get; internal init; }

    /// <summary>The strikeout line's thickness, or null without an <c>OS/2</c> table.</summary>
    public float? StrikeoutThickness { get; internal init; }
}
