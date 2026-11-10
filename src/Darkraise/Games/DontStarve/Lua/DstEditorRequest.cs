namespace Darkraise.Games.DontStarve.Lua;

/// <summary>The editor's state for one completion, hover or signature query: the current document lines, the caret
/// (0-based), the word prefix the editor computed, the latest background analysis (possibly older than the text), and
/// whether the file runs in the mod environment (modmain.lua and the files it modimports).</summary>
public sealed class DstEditorRequest
{
    public required int LineCount { get; init; }

    public required Func<int, string> GetLine { get; init; }

    public required int Line { get; init; }

    public required int Column { get; init; }

    public string Prefix { get; init; } = "";

    public LuaFileAnalysis? Analysis { get; init; }

    public bool ModEnvironment { get; init; }

    /// <summary>For a 0-based line, the level of the long comment or long string that the text above that line ends
    /// inside, or -1. A host that caches it per document version spares every query a lex of the lines above; when
    /// null the engine lexes them itself.</summary>
    public Func<int, int>? OpenLongBracketLevelAbove { get; init; }

    internal DstEditorRequest AtLine(int line, int column = 0) =>
        new()
        {
            LineCount = LineCount,
            GetLine = GetLine,
            Line = line,
            Column = column,
            Prefix = Prefix,
            Analysis = Analysis,
            ModEnvironment = ModEnvironment,
            OpenLongBracketLevelAbove = OpenLongBracketLevelAbove,
        };
}
