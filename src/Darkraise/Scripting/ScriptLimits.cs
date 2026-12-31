namespace Darkraise.Scripting;

/// <summary>
/// The caps a script is held to. A script past a cap is refused or ended with a <see cref="ScriptError"/> of kind
/// <see cref="ScriptErrorKind.Limit"/>, or <see cref="ScriptErrorKind.Timeout"/> past its time; past
/// <see cref="MaxCallDepth"/> the script itself gets a <c>RangeError</c> it can catch. No cap throws.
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
    /// bounded too. A script that passes it is refused whole. Defaults to 1,024.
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

    /// <summary>
    /// Gets how long one task (a script, a callback, a microtask checkpoint) may run before it is ended, with no
    /// <c>catch</c> or <c>finally</c> of the script running. The engine reads its clock every 4,096 instructions.
    /// Defaults to one second.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set to zero or less.</exception>
    public TimeSpan TaskTimeout
    {
        get => _taskTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _taskTimeout = value;
        }
    }

    /// <summary>
    /// Gets the most function calls inside each other, the script's own top level counted as one. A deeper call throws a
    /// <c>RangeError</c> in the script. Defaults to 5,000.
    /// </summary>
    /// <remarks>
    /// A built-in that calls back into script (a getter, a conversion, an iterator's <c>next</c>) also counts against a
    /// fixed cap of 64 such calls inside each other.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1 or above 10,000.</exception>
    public int MaxCallDepth
    {
        get => _maxCallDepth;
        init
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 10_000);
            _maxCallDepth = AtLeastOne(value);
        }
    }

    /// <summary>
    /// Gets the most bytes one task may allocate before it is ended, with no <c>catch</c> or <c>finally</c> of the
    /// script running. The objects, elements, closures and strings a script makes are counted at their estimated size,
    /// whether or not they are still in use, until <see cref="MaxLiveBytes"/> is measured while no built-in runs: then the
    /// count starts again, up to eight times this in all. Defaults to 256 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public long MaxTaskAllocation
    {
        get => _maxTaskAllocation;
        init => _maxTaskAllocation = AtLeastOne(value);
    }

    /// <summary>
    /// Gets the most bytes everything the scripts can still reach may take. It is measured each time an eighth of the
    /// cap has been allocated; past it the task ends and the engine runs nothing more
    /// (<see cref="ScriptEngine.StoppedBy"/>). Defaults to 512 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public long MaxLiveBytes
    {
        get => _maxLiveBytes;
        init => _maxLiveBytes = AtLeastOne(value);
    }

    // What the engine shares with others; null for one that has its memory alone.
    internal ScriptMemoryShare? Share { get; init; }

    private readonly TimeSpan _taskTimeout = TimeSpan.FromSeconds(1);
    private readonly int _maxSourceLength = 16 * 1024 * 1024;
    private readonly int _maxNesting = 1024;
    private readonly int _maxCallDepth = 5_000;
    private readonly long _maxTaskAllocation = 256L * 1024 * 1024;
    private readonly long _maxLiveBytes = 512L * 1024 * 1024;

    private static T AtLeastOne<T>(T value)
        where T : System.Numerics.INumber<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, T.One);
        return value;
    }
}
