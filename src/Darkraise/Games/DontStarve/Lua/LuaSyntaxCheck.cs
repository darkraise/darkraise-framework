namespace Darkraise.Games.DontStarve.Lua;

public enum LuaProblemSeverity
{
    Error,
    Warning,
    Info,
}

/// <summary>A problem on one line. Line and the columns are 0-based; EndColumn is exclusive.</summary>
public sealed record LuaProblem(int Line, int StartColumn, int EndColumn, LuaProblemSeverity Severity, string Message);

internal static class LuaProblems
{
    // A problem covers the node's own columns when the node ends on its first line, else the rest of that line.
    public static LuaProblem On(LuaNode node, string[] lines, LuaProblemSeverity severity, string message) =>
        new(node.Line, node.Column, node.EndLine == node.Line ? node.EndColumn : lines[node.Line].Length, severity, message);

    public static LuaProblem OnLine(int line, string[] lines, LuaProblemSeverity severity, string message) =>
        new(line, 0, lines[line].Length, severity, message);
}

/// <summary>What the game's loader rejects: every statement the parser rejected, with the parser's message, and a long
/// comment or long string still open at the end of the text, reported once at its opener.</summary>
public static class LuaSyntaxCheck
{
    private const string UnfinishedComment = "Unfinished long comment: everything after this line is commented out";
    private const string UnfinishedString = "Unfinished long string: everything after this line is part of the string";

    public static IReadOnlyList<LuaProblem> Check(LuaParsedText parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        var chunk = parsed.Chunk;
        var open = chunk.UnfinishedLongBracket;
        var problems = new List<LuaProblem>();
        foreach (var error in chunk.Errors)
        {
            // A statement that runs into the open bracket is broken by it, and the bracket's own problem says so.
            if (open is { } at && (error.EndLine > at.Line || (error.EndLine == at.Line && error.EndColumn > at.Column)))
                continue;
            problems.Add(LuaProblems.On(error, parsed.Lines, LuaProblemSeverity.Error, error.Message));
        }
        if (open is { } bracket)
            problems.Add(
                new LuaProblem(
                    bracket.Line,
                    bracket.Column,
                    parsed.Lines[bracket.Line].Length,
                    LuaProblemSeverity.Error,
                    bracket.IsComment ? UnfinishedComment : UnfinishedString
                )
            );
        return problems;
    }
}
