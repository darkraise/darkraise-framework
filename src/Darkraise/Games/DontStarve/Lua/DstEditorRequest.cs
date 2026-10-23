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

    internal DstEditorRequest AtLine(int line) =>
        new()
        {
            LineCount = LineCount,
            GetLine = GetLine,
            Line = line,
            Column = 0,
            Prefix = Prefix,
            Analysis = Analysis,
            ModEnvironment = ModEnvironment,
        };
}
