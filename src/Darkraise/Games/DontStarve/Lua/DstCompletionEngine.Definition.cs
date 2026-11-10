namespace Darkraise.Games.DontStarve.Lua;

public enum DstDefinitionTarget
{
    ThisFile,
    Module,
    ModFile,
}

/// <summary>Where a symbol is defined. Module: Path is a module path ("components/health"); ModFile: Path is relative
/// to the mod folder ("util.lua"); ThisFile: Path is null. A non-null Reason means there is no source to open (Target
/// ThisFile, Line and Column 0). Line and Column are 0-based.</summary>
public sealed record DstDefinition(DstDefinitionTarget Target, string? Path, int Line, int Column, string? Reason);

public sealed partial class DstCompletionEngine
{
    /// <summary>Where the symbol at the request's caret is defined, or null when nothing is known about it. Inside a
    /// long comment or long string an earlier line opened there is nothing to go to.</summary>
    public DstDefinition? Definition(DstEditorRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((uint)request.Line >= (uint)request.LineCount)
            return null;
        string raw = request.GetLine(request.Line);
        int column = Math.Clamp(request.Column, 0, raw.Length);
        if (CodeLine(request, raw) is not { } line)
            return null;
        if (LuaCaretContext.At(line, column) is { Kind: CaretContextKind.String } text)
            return StringDefinition(text, line, request);
        int end = column;
        while (end < line.Length && LuaLexer.IsNameChar(line[end]))
            end++;
        int start = column;
        while (start > 0 && LuaLexer.IsNameChar(line[start - 1]))
            start--;
        if (end <= start)
            return null;
        var context = LuaCaretContext.At(line[..end], end);
        if (context is null || context.Kind == CaretContextKind.String)
            return null;
        var scope = Scope(request);
        return context.Kind == CaretContextKind.Member
            ? MemberDefinition(ResolveChain(context, scope), context.Separator, context.Prefix, request)
            : IdentifierDefinition(context.Prefix, scope, request);
    }

    private DstDefinition? StringDefinition(CaretContext context, string line, DstEditorRequest request)
    {
        int open = context.QuoteColumn + 1;
        int close = line.IndexOf(line[context.QuoteColumn], open);
        string value = close < 0 ? line[open..] : line[open..close];
        if (value.Length == 0)
            return null;
        if (ComponentNameCalls.Contains(context.Function) || context.Function == "AddComponentPostInit")
            return _index.FindComponent(value) is { } component ? Located(component.File, component.Line, value, request) : null;
        if (
            PrefabNameCalls.Contains(context.Function)
            || (context.AfterListSeparator && InPrefabFiles(request, context.QuoteColumn))
        )
            return _index.FindPrefabLocation(value) is { } prefab ? Located(prefab.File, prefab.Line, value, request) : null;
        return context.Function switch
        {
            "require" => new DstDefinition(DstDefinitionTarget.Module, LuaFileWalker.NormalizeModulePath(value), 0, 0, null),
            "modimport" => new DstDefinition(DstDefinitionTarget.ModFile, ModImportPath(value), 0, 0, null),
            _ => null,
        };
    }

    // The game's modimport appends ".lua" to a name that does not already end with it.
    private static string ModImportPath(string value)
    {
        string path = value.Replace('\\', '/');
        return path.EndsWith(".lua", StringComparison.Ordinal) ? path : path + ".lua";
    }

    private DstDefinition? MemberDefinition(TypeView view, char separator, string name, DstEditorRequest request)
    {
        switch (view.Kind)
        {
            case ViewKind.Component or ViewKind.Class when view.Class is { } cls:
                if (MethodsOf(cls).Find(m => m.Name == name) is { } method)
                    return Located(method.File, method.Line, name, request);
                return FieldsOf(cls).Contains(name) ? Located(cls.File, cls.Line, name, request) : null;
            case ViewKind.Entity when separator == ':':
                return
                    _index.FindClass("EntityScript") is { } entityScript
                    && MethodsOf(entityScript).Find(m => m.Name == name) is { } entityMethod
                    ? Located(entityMethod.File, entityMethod.Line, name, request)
                    : null;
            case ViewKind.Components:
                return _index.FindComponent(name) is { } component
                    ? Located(component.File, component.Line, name, request)
                    : null;
            case ViewKind.Engine when separator == ':' && _index.EngineMethodsOf(view.Name).ContainsKey(name):
                return new DstDefinition(
                    DstDefinitionTarget.ThisFile,
                    null,
                    0,
                    0,
                    view.Name + ":" + name + " is defined by the game engine; it has no Lua source."
                );
            case ViewKind.IndexTable
                when view.IndexTable!.TryGetValue(name, out var reference) && FromRef(reference).IndexFunction is { } function:
                return Located(function.File, function.Line, name, request);
            default:
                return null;
        }
    }

    private DstDefinition? IdentifierDefinition(string name, CaretScope scope, DstEditorRequest request)
    {
        if (
            (scope.Visible.TryGetValue(name, out var local) || scope.Analysis.Globals.TryGetValue(name, out local))
            && local.Kind == ValueKind.Function
        )
        {
            var function = local.Function!;
            // A function of the background analysis carries that text's line; one the caret pass re-read carries the
            // current text's already.
            int? mapped =
                request.Analysis is { Lines.Length: > 0 } stale && stale.Functions.Contains(function)
                    ? new LuaLineMap(stale.Lines, request.LineCount, request.GetLine).ToCurrent(function.Line)
                    : function.Line;
            // A line the edit removed has no place in the current text; "No definition found" beats landing on another line.
            if (mapped is not { } line)
                return null;
            return new DstDefinition(DstDefinitionTarget.ThisFile, null, line, NameColumn(request, line, name), null);
        }
        return _index.FindFunction("G:" + name) is { } global ? Located(global.File, global.Line, name, request) : null;
    }

    // An index location ("components/health.lua", line): this file when it is the request's own module.
    private static DstDefinition Located(string file, int line, string name, DstEditorRequest request)
    {
        string module = file.EndsWith(".lua", StringComparison.Ordinal) ? file[..^4] : file;
        return request.Analysis is { ModulePath: { Length: > 0 } own } && own == module
            ? new DstDefinition(DstDefinitionTarget.ThisFile, null, line, NameColumn(request, line, name), null)
            : new DstDefinition(DstDefinitionTarget.Module, module, line, 0, null);
    }

    // The column of the first whole-word occurrence of the name on that line of the current text, else 0.
    private static int NameColumn(DstEditorRequest request, int line, string name)
    {
        if ((uint)line >= (uint)request.LineCount)
            return 0;
        string text = request.GetLine(line);
        for (
            int at = text.IndexOf(name, StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(name, at + 1, StringComparison.Ordinal)
        )
        {
            bool startsWord = at == 0 || !LuaLexer.IsNameChar(text[at - 1]);
            bool endsWord = at + name.Length >= text.Length || !LuaLexer.IsNameChar(text[at + name.Length]);
            if (startsWord && endsWord)
                return at;
        }
        return 0;
    }
}
