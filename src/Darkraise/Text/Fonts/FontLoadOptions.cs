namespace Darkraise.Text.Fonts;

/// <summary>How a font is loaded.</summary>
public sealed record FontLoadOptions
{
    /// <summary>The sizes a font is refused for.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public FontLimits Limits
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    } = FontLimits.Default;

    /// <summary>
    /// The format of data that nothing in the data itself names. <see cref="FontFormat.Cff"/> loads a CFF font that
    /// stands alone, as PDF embeds it; null, the default, recognizes every other font, Type1 ones included, by its
    /// first bytes.
    /// </summary>
    /// <exception cref="ArgumentException">The value is a format that is recognized by its first bytes.</exception>
    public FontFormat? Format
    {
        get;
        init =>
            field = value is null or FontFormat.Cff
                ? value
                : throw new ArgumentException($"A {value} font is recognized by its first bytes.", nameof(value));
    }
}
