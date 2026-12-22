namespace Darkraise.Text.Fonts;

/// <summary>What one face says about itself, read without loading the font.</summary>
public sealed class FontInfo
{
    internal FontInfo(
        FontFormat format,
        FontNames names,
        FontStyle style,
        IReadOnlyList<FontAxis> axes,
        IReadOnlyList<FontWarning> warnings
    )
    {
        Format = format;
        Names = names;
        Style = style;
        Axes = axes;
        Warnings = warnings;
    }

    /// <summary>The face's outline format.</summary>
    public FontFormat Format { get; }

    /// <summary>The face's names.</summary>
    public FontNames Names { get; }

    /// <summary>The face's style.</summary>
    public FontStyle Style { get; }

    /// <summary>The axes the face varies along; empty for a font that does not vary.</summary>
    public IReadOnlyList<FontAxis> Axes { get; }

    /// <summary>The damaged tables this description leaves out.</summary>
    public IReadOnlyList<FontWarning> Warnings { get; }
}
