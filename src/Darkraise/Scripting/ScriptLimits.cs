namespace Darkraise.Scripting;

/// <summary>
/// The caps a script is held to. A script past a cap is refused with a <see cref="ScriptError"/> of kind
/// <see cref="ScriptErrorKind.Limit"/>; no cap throws.
/// </summary>
public sealed class ScriptLimits
{
    /// <summary>The default caps.</summary>
    public static ScriptLimits Default { get; } = new();

    /// <summary>
    /// Gets the most characters (UTF-16 code units) of a script: a longer script is refused whole. Defaults to
    /// 16,777,216.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxSourceLength
    {
        get => _maxSourceLength;
        init => _maxSourceLength = AtLeastOne(value);
    }

    /// <summary>
    /// Gets the most levels of syntax inside each other: brackets, blocks, functions, operators and their operands.
    /// It bounds both the parser's recursion and the height of the syntax tree, so every later walk over the tree is
    /// bounded too. A script that passes it is refused whole. Defaults to 128.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1 or above 1,024.</exception>
    public int MaxNesting
    {
        get => _maxNesting;
        init
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1024);
            _maxNesting = AtLeastOne(value);
        }
    }

    private readonly int _maxSourceLength = 16 * 1024 * 1024;
    private readonly int _maxNesting = 128;

    private static int AtLeastOne(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        return value;
    }
}
