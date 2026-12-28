namespace Darkraise.Scripting.Parsing;

/// <summary>Thrown inside the front end at the first error; <see cref="ScriptParser"/> turns it into a <see cref="ScriptError"/>.</summary>
internal sealed class ScriptSyntaxException(ScriptErrorKind kind, string message, int line, int column) : Exception(message)
{
    public ScriptErrorKind Kind { get; } = kind;

    public int Line { get; } = line;

    public int Column { get; } = column;

    // A module's import, which no host loads: the module is not wrong, it cannot run.
    public bool IsImport { get; init; }

    public ScriptError ToError() =>
        new(Kind, Kind == ScriptErrorKind.Limit ? "RangeError" : "SyntaxError", Message, Line, Column) { IsImport = IsImport };
}
