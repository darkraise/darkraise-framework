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

/// <summary>A script's source, which turns an offset into a 1-based line and column.</summary>
internal sealed class ScriptSource(string text)
{
    private const int LineBlock = 4096;

    // For every so many characters of the text the line that is there, from 0, and where it starts: scripts can make a text of
    // line ends alone, so a number for each line can take more than the text.
    private (int Line, int Start)[]? _lines;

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

    // What stays of it in memory as long as one of its functions does.
    public KeptCode Kept { get; } = new(text);

    // A script made it from text.
    public bool IsMade { get; init; }

    // Where a script called what made it, or null when none did. Not that script's source, which can be made code itself: functions
    // that make each other would hold all those before them.
    public (int Line, int Column)? MadeAt { get; init; }

    public (int Line, int Column) Locate(int offset)
    {
        _lines ??= ReadLines();
        int block = Math.Min(offset / LineBlock, _lines.Length - 1);
        (int line, int start) = _lines[block];
        for (int i = block * LineBlock; i < offset && i < Text.Length; i++)
            if (EndsLine(i))
                (line, start) = (line + 1, i + 1);
        return (line + 1, offset - start + 1);
    }

    // The offset of a 1-based line and column.
    public int OffsetOf(int line, int column)
    {
        _lines ??= ReadLines();
        int sought = Math.Max(line - 1, 0);
        int block = 0;
        for (int after = _lines.Length; after - block > 1; )
        {
            int middle = (block + after) / 2;
            if (_lines[middle].Line <= sought)
                block = middle;
            else
                after = middle;
        }
        (int at, int start) = _lines[block];
        for (int i = block * LineBlock; at < sought && i < Text.Length; i++)
            if (EndsLine(i))
                (at, start) = (at + 1, i + 1);
        return start + column - 1;
    }

    private (int Line, int Start)[] ReadLines()
    {
        var lines = new (int, int)[Text.Length / LineBlock + 1];
        Kept.Bytes += Heap.HeaderBytes + 8L * lines.Length;
        int line = 0;
        int start = 0;
        for (int i = 0; i < Text.Length; i++)
        {
            if (i % LineBlock == 0)
                lines[i / LineBlock] = (line, start);
            if (EndsLine(i))
                (line, start) = (line + 1, i + 1);
        }
        if (Text.Length % LineBlock == 0)
            lines[^1] = (line, start);
        return lines;
    }

    private bool EndsLine(int i) =>
        Text[i] switch
        {
            '\n' or '\u2028' or '\u2029' => true,
            '\r' => i + 1 >= Text.Length || Text[i + 1] != '\n',
            _ => false,
        };
}

/// <summary>An offset in a script's source.</summary>
internal readonly record struct SourcePosition(ScriptSource? Source, int Offset)
{
    public bool IsKnown => Source is not null;
}
