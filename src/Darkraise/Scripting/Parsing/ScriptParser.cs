using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Parsing;

/// <summary>The front end: a script's source to a syntax tree with resolved scopes, or the first error.</summary>
internal static class ScriptParser
{
    /// <summary>Parses a classic script.</summary>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled.</exception>
    public static ParseResult Parse(string source, ScriptLimits? limits = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        limits ??= ScriptLimits.Default;
        if (source.Length > limits.MaxSourceLength)
            return new ParseResult(null, TooLong(limits).ToError());
        try
        {
            return new ParseResult(DeepCode.ReadPart(() => Parser.Parse(source, limits, cancellationToken)), null);
        }
        catch (ScriptSyntaxException e)
        {
            return new ParseResult(null, e.ToError());
        }
    }

    // A module's text as a function whose parameter is import.meta, with what it imports and exports.
    public static ScriptProgram ParseModule(string source, ScriptLimits limits, CancellationToken cancellationToken) =>
        source.Length <= limits.MaxSourceLength
            ? DeepCode.ReadPart(() => Parser.ParseModule(source, limits, cancellationToken))
            : throw TooLong(limits);

    private static ScriptSyntaxException TooLong(ScriptLimits limits) =>
        new(ScriptErrorKind.Limit, $"The script is longer than {limits.MaxSourceLength} characters", 1, 1);

    // An event handler attribute's text as the body of a function.
    public static ScriptProgram ParseHandler(string source, string name, IReadOnlyList<string> parameters, ScriptLimits limits) =>
        source.Length <= limits.MaxSourceLength
            ? DeepCode.ReadPart(() => Parser.ParseHandler(source, name, parameters, limits, CancellationToken.None))
            : throw TooLong(limits);
}

/// <summary>A parsed program, or the error that stopped the parse.</summary>
internal readonly record struct ParseResult(ScriptProgram? Program, ScriptError? Error);
