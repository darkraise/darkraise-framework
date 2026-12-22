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
        {
            return new ParseResult(
                null,
                new ScriptError(
                    ScriptErrorKind.Limit,
                    "RangeError",
                    $"The script is longer than {limits.MaxSourceLength} characters",
                    1,
                    1
                )
            );
        }
        try
        {
            return new ParseResult(Parser.Parse(source, limits, cancellationToken), null);
        }
        catch (ScriptSyntaxException e)
        {
            return new ParseResult(null, e.ToError());
        }
    }

    // An event handler attribute's text as the body of a function.
    public static ScriptProgram ParseHandler(string source, string name, IReadOnlyList<string> parameters, ScriptLimits limits) =>
        source.Length <= limits.MaxSourceLength
            ? Parser.ParseHandler(source, name, parameters, limits, CancellationToken.None)
            : throw new ScriptSyntaxException(
                ScriptErrorKind.Limit,
                $"The script is longer than {limits.MaxSourceLength} characters",
                1,
                1
            );
}

/// <summary>A parsed program, or the error that stopped the parse.</summary>
internal readonly record struct ParseResult(ScriptProgram? Program, ScriptError? Error);
