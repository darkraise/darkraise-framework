using Darkraise.Css.Syntax;

namespace Darkraise.Css;

/// <summary>A parsed style sheet: its rules as CSS Syntax Level 3 and CSS Nesting give them.</summary>
public sealed class StyleSheet
{
    internal StyleSheet(IReadOnlyList<CssRule> rules, CssLimitHits limitHits)
    {
        Rules = rules;
        LimitHits = limitHits;
    }

    internal static StyleSheet LeftOut { get; } = new([], CssLimitHits.Memory);

    // What a page's budget counted for it.
    internal long Bytes { get; init; }

    /// <summary>Gets the top-level rules in order.</summary>
    public IReadOnlyList<CssRule> Rules { get; }

    /// <summary>Gets the caps of <see cref="CssParseOptions.Limits"/> the parse reached.</summary>
    public CssLimitHits LimitHits { get; }

    /// <summary>
    /// Parses a style sheet. Malformed CSS never throws: the parse recovers as browsers do, dropping what it cannot
    /// read. Selectors and values are kept as component values.
    /// </summary>
    /// <param name="css">The sheet's text.</param>
    /// <param name="options">The caps; null takes <see cref="CssParseOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the parse with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The sheet.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="css"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static StyleSheet Parse(string css, CssParseOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(css);
        return CssParser.ParseStyleSheet(css, (options ?? CssParseOptions.Default).Limits, cancellationToken);
    }
}
