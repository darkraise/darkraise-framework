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

internal static class LuaCaretAnalyzer
{
    public static CaretScope Analyze(DstEditorRequest request, out double milliseconds)
    {
        var clock = Stopwatch.StartNew();
        var analysis = request.Analysis is { Lines.Length: > 0 } stale ? stale : Reanalyze(request);
        var map = new LuaLineMap(analysis.Lines, request.LineCount, request.GetLine);
        var enclosing = Enclosing(analysis, map.ToStale(request.Line));
        int? start = enclosing is null ? 0 : map.ToCurrent(enclosing.BodyLine);
        if (start is null)
        {
            // The function's own header was edited: nothing stale can be trusted for it.
            analysis = Reanalyze(request);
            enclosing = Enclosing(analysis, request.Line);
            start = enclosing?.BodyLine ?? 0;
        }
        int bodyColumn = enclosing?.BodyColumn ?? 0;
        var chunk = LuaParser.Parse(Snippet(request, start.Value, bodyColumn), start.Value, bodyColumn);
        var walker = new LuaFileWalker(analysis.ModulePath, chunk.Comments, keepScopes: true);
        var mark = walker.RunProbe(chunk, InitialScope(enclosing));
        milliseconds = clock.Elapsed.TotalMilliseconds;
        return new CaretScope(mark, analysis, enclosing);
    }

    private static LuaFileAnalysis Reanalyze(DstEditorRequest request)
    {
        var text = new StringBuilder();
        for (int line = 0; line < request.LineCount; line++)
        {
            if (line > 0)
                text.Append('\n');
            text.Append(request.GetLine(line));
        }
        return LuaAnalyzer.Analyze(text.ToString(), request.Analysis?.ModulePath ?? "");
    }

    private static FunctionValue? Enclosing(LuaFileAnalysis analysis, int line)
    {
        FunctionValue? best = null;
        foreach (var candidate in analysis.Functions)
        {
            if (candidate.BodyLine > line || candidate.EndLine < line)
                continue;
            if (
                best is null
                || candidate.BodyLine > best.BodyLine
                || (candidate.BodyLine == best.BodyLine && candidate.BodyColumn > best.BodyColumn)
            )
                best = candidate;
        }
        return best;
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
