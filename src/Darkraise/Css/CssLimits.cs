namespace Darkraise.Css;

/// <summary>
/// The caps a style sheet parse holds untrusted input to. A cap never makes the parse throw: what passes it is left out
/// and named in <see cref="StyleSheet.LimitHits"/>.
/// </summary>
public sealed class CssLimits
{
    /// <summary>The default caps.</summary>
    public static CssLimits Default { get; } = new();

    /// <summary>
    /// Gets the most characters (UTF-16 code units) of a sheet parsed: what follows is ignored, as if the sheet ended
    /// there. Defaults to 8,388,608.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxSheetLength
    {
        get => _maxSheetLength;
        init => _maxSheetLength = AtLeastOne(value);
    }

    /// <summary>
    /// Gets the most rules a sheet holds, nested rules and <see cref="CssNestedDeclarations"/> included. The parse
    /// stops at the rule that would pass it and keeps the rules before it. Defaults to 100,000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxRules
    {
        get => _maxRules;
        init => _maxRules = AtLeastOne(value);
    }

    /// <summary>
    /// Gets the most blocks open inside each other: rule blocks, simple blocks and functions together. A rule whose
    /// block would pass it is left out; a simple block or function that would pass it is kept with no contents.
    /// Defaults to 64.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxNesting
    {
        get => _maxNesting;
        init => _maxNesting = AtLeastOne(value);
    }

    private readonly int _maxSheetLength = 8 * 1024 * 1024;
    private readonly int _maxRules = 100_000;
    private readonly int _maxNesting = 64;

    private static int AtLeastOne(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        return value;
    }
}
