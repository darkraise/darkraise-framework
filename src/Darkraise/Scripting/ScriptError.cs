namespace Darkraise.Scripting;

/// <summary>What stopped a script.</summary>
public enum ScriptErrorKind
{
    /// <summary>The script is not valid JavaScript, or uses syntax the engine does not support.</summary>
    Syntax,

    /// <summary>The script passed one of its <see cref="ScriptLimits"/>: its length, its nesting or its memory.</summary>
    Limit,

    /// <summary>The script threw an exception that no <c>catch</c> handled.</summary>
    Exception,

    /// <summary>The task ran past its <see cref="ScriptLimits.TaskTimeout"/> and was ended.</summary>
    Timeout,

    /// <summary>
    /// The engine, or the program the script called into, failed with an exception that is no script's: a fault to
    /// report to its authors. The engine runs nothing more (<see cref="ScriptEngine.StoppedBy"/>).
    /// </summary>
    Internal,
}

/// <summary>An error that stopped a script, with the place in its source where it was found.</summary>
public sealed class ScriptError
{
    /// <summary>Creates an error.</summary>
    /// <param name="kind">What stopped the script.</param>
    /// <param name="name">The JavaScript error name, such as <c>SyntaxError</c>.</param>
    /// <param name="message">The message, as a browser's console words it.</param>
    /// <param name="line">The 1-based line.</param>
    /// <param name="column">The 1-based column, in UTF-16 code units.</param>
    public ScriptError(ScriptErrorKind kind, string name, string message, int line, int column)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentOutOfRangeException.ThrowIfLessThan(line, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(column, 1);
        Kind = kind;
        Name = name;
        Message = message;
        Line = line;
        Column = column;
    }

    /// <summary>Gets what stopped the script.</summary>
    public ScriptErrorKind Kind { get; }

    /// <summary>
    /// Gets the JavaScript error name: <c>SyntaxError</c> for a syntax error, <c>RangeError</c> for a limit, the thrown
    /// error's <c>name</c> for an exception (empty when the script threw something else), <c>TimeoutError</c> for a
    /// timeout, <c>InternalError</c> for a fault that is no script's.
    /// </summary>
    public string Name { get; }

    /// <summary>Gets the message, without the name.</summary>
    public string Message { get; }

    /// <summary>Gets the 1-based line where the error was found.</summary>
    public int Line { get; }

    /// <summary>Gets the 1-based column where the error was found, in UTF-16 code units.</summary>
    public int Column { get; }

    // Where the host found the script the error is placed in (ScriptSource.Origin), or null.
    internal object? Origin { get; init; }

    // The line and the column are those of a text that a script made code of, wherever that script stands.
    internal bool IsInMadeCode { get; init; }

    // The value the script threw, for the window's error event; undefined for any other error.
    internal JsValue Thrown { get; init; }

    // The script is a module that imports another and there is no host for modules, so nothing of it ran.
    internal bool IsImport { get; init; }

    internal ScriptError WithOrigin(object? origin) =>
        new(Kind, Name, Message, Line, Column)
        {
            Origin = origin,
            Thrown = Thrown,
            IsImport = IsImport,
            IsInMadeCode = IsInMadeCode,
        };

    /// <summary>Returns <c>Name: Message (line:column)</c>.</summary>
    public override string ToString() => $"{Name}: {Message} ({Line}:{Column})";
}
