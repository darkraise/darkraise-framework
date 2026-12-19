namespace Darkraise.Text.Shaping;

/// <summary>How one stretch of a <see cref="TextBlock"/>'s text is set.</summary>
/// <param name="Start">The UTF-16 index of the stretch in the block's text.</param>
/// <param name="Length">Its length in UTF-16 code units.</param>
/// <param name="Fonts">The fonts it falls back through.</param>
/// <param name="Size">The size of an em, in the units a line's width is given in.</param>
/// <param name="Features">Features turned on, off or set over it, in addition to the defaults.</param>
/// <param name="Language">Its language as a BCP 47 tag, at most 64 characters, or null.</param>
public sealed record TextStyleRun(
    int Start,
    int Length,
    FontFallback Fonts,
    float Size,
    IReadOnlyList<FontFeature> Features,
    string? Language
)
{
    /// <summary>The UTF-16 index just past the stretch.</summary>
    public int End => Start + Length;
}
