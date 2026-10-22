namespace Darkraise.Games.DontStarve.Lua;

using System.Diagnostics;
using System.Text;

/// <summary>Maps lines between the text an analysis was made from (stale) and the current text: lines before the
/// first difference and after the last one map one to one; a line inside the edited region maps to its start.</summary>
internal sealed class LuaLineMap
{
    private readonly int _staleCount;
    private readonly int _currentCount;
    private readonly int _prefix;
    private readonly int _suffix;

    public LuaLineMap(string[] stale, int currentCount, Func<int, string> current)
    {
        _staleCount = stale.Length;
        _currentCount = currentCount;
        int max = Math.Min(_staleCount, _currentCount);
        while (_prefix < max && stale[_prefix] == current(_prefix))
            _prefix++;
        while (_suffix < max - _prefix && stale[_staleCount - 1 - _suffix] == current(_currentCount - 1 - _suffix))
            _suffix++;
    }

    public int ToStale(int currentLine) =>
        currentLine < _prefix ? currentLine
        : currentLine >= _currentCount - _suffix ? currentLine - _currentCount + _staleCount
        : Math.Min(_prefix, Math.Max(0, _staleCount - 1));

    public int? ToCurrent(int staleLine) =>
        staleLine < _prefix ? staleLine
        : staleLine >= _staleCount - _suffix ? staleLine - _staleCount + _currentCount
        : null;
}

/// <summary>What is visible at the caret after the bounded pass, innermost name winning.</summary>
internal sealed class CaretScope
{
    public CaretScope(ScopeMark mark, LuaFileAnalysis analysis, FunctionValue? enclosing)
    {
        Analysis = analysis;
        Enclosing = enclosing;
        foreach (var (name, value) in mark.Visible())
            Visible[name] = value;
    }

    public LuaFileAnalysis Analysis { get; }

    public FunctionValue? Enclosing { get; }

    public Dictionary<string, LuaValue> Visible { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// The bounded pass behind every completion, the only analysis on the UI thread: it re-reads only the text between a
/// point the background analysis vouches for and the caret. That point is the body of the innermost enclosing function
/// whose header the edits left in place, else the end of the last top-level statement they left in place. Before the
/// first background analysis lands it is the nearest earlier line that starts a statement in column 0, and what came
/// before that line stays unseen until the analysis lands. No path re-reads more than <see cref="MaxProbeLines"/>: a
/// point farther up (edits far apart widen the region the map cannot vouch for, a long function, a file with no
/// column-0 statement) keeps that point's scope and starts at the earliest statement in the window instead, and names
/// declared in between stay unseen until the next background analysis.
/// </summary>
internal static class LuaCaretAnalyzer
{
    internal const int MaxProbeLines = 300;

    private static readonly LuaFileAnalysis NoAnalysis = LuaAnalyzer.Analyze("", "");

    public static CaretScope Analyze(DstEditorRequest request, out double milliseconds)
    {
        var clock = Stopwatch.StartNew();
        var scope = request.Analysis is { Lines.Length: > 0 } stale ? FromStale(request, stale) : WithoutAnalysis(request);
        milliseconds = clock.Elapsed.TotalMilliseconds;
        return scope;
    }

    private static CaretScope FromStale(DstEditorRequest request, LuaFileAnalysis stale)
    {
        var map = new LuaLineMap(stale.Lines, request.LineCount, request.GetLine);
        if (Enclosing(stale, map, map.ToStale(request.Line), request.Line) is (FunctionValue enclosing, int start))
            return Probe(request, stale, start, enclosing.BodyColumn, InitialScope(enclosing), enclosing);
        for (int i = stale.TopLevel.Count - 1; i >= 0; i--)
        {
            var mark = stale.TopLevel[i];
            if (map.ToCurrent(mark.Line) is int line && line < request.Line)
                return Probe(request, stale, line, mark.Column, mark.Restore(), null);
        }
        return Probe(request, stale, 0, 0, new Scope(null), null);
    }

    private static CaretScope WithoutAnalysis(DstEditorRequest request)
    {
        int floor = Math.Max(0, request.Line - MaxProbeLines);
        int start = request.Line - 1;
        while (start > floor && !StartsStatementInColumnZero(request.GetLine(start)))
            start--;
        if (floor > 0 && !StartsStatementInColumnZero(request.GetLine(start)))
            start = WindowStart(request);
        var analysis = request.Analysis ?? NoAnalysis;
        return Probe(request, analysis, Math.Max(0, start), 0, new Scope(null), null);
    }

    // The earliest line of the window above the caret that starts a statement after its indentation, else the window's
    // first line.
    private static int WindowStart(DstEditorRequest request)
    {
        int floor = Math.Max(0, request.Line - MaxProbeLines);
        for (int line = floor; line < request.Line; line++)
        {
            if (StartsStatementInColumnZero(request.GetLine(line).TrimStart()))
                return line;
        }
        return floor;
    }

    // The parser's own sign of a top-level statement when blocks are unclosed: a statement keyword in column 0. A name
    // in column 0 would stop sooner but miss the locals above it, and most modmain lines start with one.
    private static bool StartsStatementInColumnZero(string line)
    {
        int end = 0;
        while (end < line.Length && char.IsAsciiLetter(line[end]))
            end++;
        if (end < line.Length && (char.IsAsciiDigit(line[end]) || line[end] == '_'))
            return false;
        return line.AsSpan(0, end)
            is "local"
                or "function"
                or "if"
                or "for"
                or "while"
                or "repeat"
                or "return"
                or "do"
                or "break";
    }

    private static CaretScope Probe(
        DstEditorRequest request,
        LuaFileAnalysis analysis,
        int start,
        int column,
        Scope initial,
        FunctionValue? enclosing
    )
    {
        if (request.Line - start > MaxProbeLines)
        {
            start = WindowStart(request);
            column = 0;
        }
        var chunk = LuaParser.Parse(Snippet(request, start, column), start, column);
        var walker = new LuaFileWalker(analysis.ModulePath, chunk.Comments, keepScopes: true);
        return new CaretScope(walker.RunProbe(chunk, initial), analysis, enclosing);
    }

    // The innermost function around the line whose body start is outside the edits; an edited header is skipped for
    // the function around it, or for top-level code when there is none. A caret inside the edited region maps to the
    // region's start, where another function may be, so there the function's end must lie outside the edits too.
    private static (FunctionValue Function, int Start)? Enclosing(
        LuaFileAnalysis analysis,
        LuaLineMap map,
        int line,
        int currentLine
    )
    {
        bool edited = map.ToCurrent(line) != currentLine;
        FunctionValue? best = null;
        int bestStart = 0;
        foreach (var candidate in analysis.Functions)
        {
            if (
                candidate.BodyLine > line
                || candidate.EndLine < line
                || map.ToCurrent(candidate.BodyLine) is not int start
                || (edited && map.ToCurrent(candidate.EndLine) is null)
            )
                continue;
            if (
                best is null
                || candidate.BodyLine > best.BodyLine
                || (candidate.BodyLine == best.BodyLine && candidate.BodyColumn > best.BodyColumn)
            )
            {
                best = candidate;
                bestStart = start;
            }
        }
        return best is null ? null : (best, bestStart);
    }

    // The enclosing body from just past its parameter list up to the end of the line before the caret.
    private static string Snippet(DstEditorRequest request, int start, int bodyColumn)
    {
        if (start >= request.Line)
            return "";
        var text = new StringBuilder();
        string first = request.GetLine(start);
        if (bodyColumn < first.Length)
            text.Append(first, bodyColumn, first.Length - bodyColumn);
        for (int line = start + 1; line < request.Line; line++)
            text.Append('\n').Append(request.GetLine(line));
        return text.ToString();
    }

    private static Scope InitialScope(FunctionValue? enclosing)
    {
        var scope = new Scope(null);
        if (enclosing is null)
            return scope;
        if (enclosing.Definition is { } definition)
        {
            var visible = definition.Visible();
            for (int i = visible.Count - 1; i >= 0; i--)
                scope.Declare(visible[i].Name, Fresh(visible[i].Value));
        }
        for (int i = 0; i < enclosing.Parameters.Count; i++)
        {
            var value = enclosing.Bindings.TryGetValue(i, out var bound) ? Fresh(bound.Value) : LuaValue.Unknown;
            scope.Declare(enclosing.Parameters[i], value);
        }
        return scope;
    }

    // The pass re-adds the body's own events, so an entity starts from what it was bound to, never from the stale
    // analysis's copy (which already holds them).
    private static LuaValue Fresh(LuaValue value) =>
        value.Kind switch
        {
            ValueKind.Entity => LuaValue.Including(EntityEvent.Including(value.Entity!)),
            ValueKind.Param => LuaValue.Unknown,
            _ => value,
        };
}
