namespace Darkraise.Css;

/// <summary>Options of <see cref="StyleSheet.Parse"/>.</summary>
public sealed class CssParseOptions
{
    /// <summary>The default options.</summary>
    public static CssParseOptions Default { get; } = new();

    /// <summary>Gets the caps the parse holds the sheet to. Defaults to <see cref="CssLimits.Default"/>.</summary>
    public CssLimits Limits { get; init; } = CssLimits.Default;
}
