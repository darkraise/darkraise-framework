using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

/// <summary>What one face says about itself, read without loading the font.</summary>
public sealed class FontInfo
{
    internal FontInfo(SfntDescription description, IReadOnlyList<FontWarning> warnings)
    {
        Format = description.Format;
        Names = description.Names;
        Style = description.Style;
        Warnings = warnings;
    }

    /// <summary>The face's outline format.</summary>
    public FontFormat Format { get; }

    /// <summary>The face's names.</summary>
    public FontNames Names { get; }

    /// <summary>The face's style.</summary>
    public FontStyle Style { get; }

    /// <summary>The damaged tables this description leaves out.</summary>
    public IReadOnlyList<FontWarning> Warnings { get; }
}
