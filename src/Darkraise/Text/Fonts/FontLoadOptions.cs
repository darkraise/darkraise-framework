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
}
