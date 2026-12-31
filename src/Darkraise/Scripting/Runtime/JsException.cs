using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

internal enum ErrorType
{
    Error,
    TypeError,
    RangeError,
    ReferenceError,
    SyntaxError,
    EvalError,
    UriError,
    AggregateError,
}

/// <summary>
/// A JavaScript exception in flight. Code without a realm at hand throws a pending one (a type and a message); the
/// interpreter makes the error object, with the place it was thrown, when it catches it.
/// </summary>
internal sealed class JsException : Exception
{
    private JsValue _value;

    public JsException(JsValue value)
        : base("A script threw a value.") => _value = value;

    private JsException(ErrorType type, string message)
        : base(message)
    {
        PendingType = type;
        IsPending = true;
    }

    public bool IsPending { get; private set; }

    public ErrorType PendingType { get; }

    // Where the exception was thrown, set by the interpreter frame it first passes.
    public SourcePosition Position { get; set; }

    public JsValue Value => IsPending ? throw new InvalidOperationException("The error object is not made yet.") : _value;

    public static JsException Type(string message) => new(ErrorType.TypeError, message);

    public static JsException Range(string message) => new(ErrorType.RangeError, message);

    public static JsException Reference(string message) => new(ErrorType.ReferenceError, message);

    public static JsException Syntax(string message) => new(ErrorType.SyntaxError, message);

    public static JsException Eval(string message) => new(ErrorType.EvalError, message);

    public static JsException Uri(string message) => new(ErrorType.UriError, message);

    public void Materialize(JsValue value)
    {
        _value = value;
        IsPending = false;
    }
}

/// <summary>
/// Thrown when a task passes its deadline or a memory cap: no <c>catch</c> or <c>finally</c> of the script sees it, and
/// the engine ends the task and reports it.
/// </summary>
internal sealed class ScriptStoppedException(ScriptErrorKind kind, string message, SourcePosition position) : Exception(message)
{
    public ScriptErrorKind Kind { get; } = kind;

    // Where the script was.
    public SourcePosition Position { get; } = position;

    // The engine runs no further task.
    public bool StopsEngine { get; init; }
}

/// <summary>A script's source with its line starts, to turn an offset into a 1-based line and column.</summary>
internal sealed class ScriptSource(string text)
{
    private int[]? _lineStarts;

    public string Text { get; } = text;

    // Where the host found the script (a page's script element), carried to the errors placed in it.
    public object? Origin { get; init; }

    // The objects an event handler attribute's code looks its free names up in before the globals, the nearest first;
    // null for any other script.
    public JsObject[]? Scope { get; init; }

    // The address a module's specifiers are resolved against, and what it imports once it is linked.
    public string? ModuleAddress { get; init; }

    public ModuleImports? Imports { get; set; }

    public TemplateTexts? TemplateTexts { get; set; }

    // Of code that a script made from text; null for a script of the host.
    public MadeCode? Made { get; init; }

    public (int Line, int Column) Locate(int offset)
    {
        _lineStarts ??= LineStarts(Text);
        int line = Array.BinarySearch(_lineStarts, offset);
        if (line < 0)
            line = ~line - 1;
        return (line + 1, offset - _lineStarts[line] + 1);
    }

    // The offset of a 1-based line and column.
    public int OffsetOf(int line, int column)
    {
        _lineStarts ??= LineStarts(Text);
        return _lineStarts[Math.Clamp(line, 1, _lineStarts.Length) - 1] + column - 1;
    }

    private static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                continue;
            if (c is '\n' or '\r' or '\u2028' or '\u2029')
                starts.Add(i + 1);
        }
        return [.. starts];
    }
}

/// <summary>An offset in a script's source.</summary>
internal readonly record struct SourcePosition(ScriptSource? Source, int Offset)
{
    public bool IsKnown => Source is not null;
}
