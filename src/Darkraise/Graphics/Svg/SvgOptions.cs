using Darkraise.Imaging.Codecs;
using Darkraise.Text.FontCollections;

namespace Darkraise.Graphics.Svg;

/// <summary>What an <see cref="SvgRasterizer"/> draws with.</summary>
public sealed record SvgOptions
{
    /// <summary>The fonts a text is set in; null for the system's.</summary>
    public FontCollection? Fonts { get; init; }

    /// <summary>The family of a text that names none: Times New Roman unless set.</summary>
    /// <exception cref="ArgumentException">The value is null or empty.</exception>
    public string FontFamily
    {
        get;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            field = value;
        }
    } = "Times New Roman";

    /// <summary>The formats of the pictures inside a document.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public CodecRegistry Codecs
    {
        get => field ??= CodecRegistry.CreateDefault();
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    /// <summary>
    /// The languages of the reader, such as <c>en</c> or <c>en-GB</c>, which decide between the elements of a <c>switch</c>:
    /// English unless set.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public IReadOnlyList<string> Languages
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    } = ["en"];

    /// <summary>What a drawing may cost.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public SvgLimits Limits
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    } = SvgLimits.Default;

    /// <summary>Whether the document is a picture inside another one.</summary>
    internal bool IsPicture { get; init; }

    /// <summary>Whether the document holds the glyphs of a font; such a one has no text.</summary>
    internal bool IsGlyph { get; init; }
}
