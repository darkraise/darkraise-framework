namespace Darkraise.Games.DontStarve.Lua;

using System.Globalization;

/// <summary>A hover: the signature as the title, then "file:line" in the game scripts and the doc block.</summary>
public sealed record DstHoverResult(string Title, string Content);

/// <summary>A parameter hint: "Name(a, b)" and the parameter names in order.</summary>
public sealed record DstSignatureResult(string Label, IReadOnlyList<string> Parameters);

public sealed partial class DstCompletionEngine
{
    /// <summary>The hover for the word at the request's caret, or null when nothing is known about it.</summary>
    public DstHoverResult? Hover(DstEditorRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((uint)request.Line >= (uint)request.LineCount)
            return null;
        string raw = request.GetLine(request.Line);
        int column = Math.Clamp(request.Column, 0, raw.Length);
        int end = column;
        while (end < raw.Length && LuaLexer.IsNameChar(raw[end]))
            end++;
        int start = column;
        while (start > 0 && LuaLexer.IsNameChar(raw[start - 1]))
            start--;
        if (end <= start || CodeLine(request, raw) is not { } line)
            return null;
        var context = LuaCaretContext.At(line[..end], end);
        if (context is null || context.Kind == CaretContextKind.String)
            return null;
        var scope = Scope(request);
        return context.Kind == CaretContextKind.Member
            ? MemberHover(ResolveChain(context, scope), context.Separator, context.Prefix)
            : IdentifierHover(context.Prefix, scope, request.ModEnvironment);
    }

    /// <summary>The hint for the call whose '(' is at (callLine, callColumn), or null when its callee is unknown.</summary>
    public DstSignatureResult? Signature(DstEditorRequest request, int callLine, int callColumn)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((uint)callLine >= (uint)request.LineCount)
            return null;
        string raw = request.GetLine(callLine);
        if (CodeLine(request.AtLine(callLine, callColumn), raw) is not { } line)
            return null;
        int end = Math.Clamp(callColumn, 0, line.Length);
        while (end > 0 && line[end - 1] is ' ' or '\t')
            end--;
        var context = LuaCaretContext.At(line[..end], end);
        if (context is null || context.Kind == CaretContextKind.String || context.Prefix.Length == 0)
            return null;
        var scope = Scope(request.AtLine(callLine));
        var parameters =
            context.Kind == CaretContextKind.Member
                ? MemberParameters(ResolveChain(context, scope), context.Separator, context.Prefix)
                : IdentifierParameters(context.Prefix, scope, request.ModEnvironment);
        return parameters is null ? null : new DstSignatureResult(context.Prefix + ParameterList(parameters), parameters);
    }

    private static string Location(string file, int line) => string.Create(CultureInfo.InvariantCulture, $"{file}:{line + 1}");

    private static string DocSuffix(string? doc) => doc is null ? "" : "\n" + doc;

    private static DstHoverResult MethodHover(string owner, char separator, DstMethodInfo method) =>
        new(
            owner + separator + method.Name + ParameterList(method.Parameters),
            Location(method.File, method.Line) + DocSuffix(method.Doc)
        );

    private DstHoverResult? MemberHover(TypeView view, char separator, string name)
    {
        switch (view.Kind)
        {
            case ViewKind.Component or ViewKind.Class when view.Class is { } cls:
                if (MethodsOf(cls).Find(m => m.Name == name) is { } method)
                    return MethodHover(cls.Name, separator, method);
                return FieldsOf(cls).Contains(name) ? new DstHoverResult(cls.Name + "." + name, cls.File) : null;
            case ViewKind.Entity when separator == ':':
                return
                    _index.FindClass("EntityScript") is { } entityScript
                    && MethodsOf(entityScript).Find(m => m.Name == name) is { } entityMethod
                    ? MethodHover("EntityScript", ':', entityMethod)
                    : null;
            case ViewKind.Components:
                return _index.FindComponent(name) is { } component
                    ? new DstHoverResult("component " + name, Location(component.File, component.Line) + DocSuffix(component.Doc))
                    : null;
            case ViewKind.Engine when _index.EngineMethodsOf(view.Name).TryGetValue(name, out var use):
                return new DstHoverResult(
                    view.Name + ":" + name,
                    string.Create(CultureInfo.InvariantCulture, $"Engine method, seen {use.Uses}× in the game scripts")
                );
            case ViewKind.IndexTable
                when view.IndexTable!.TryGetValue(name, out var reference) && FromRef(reference).IndexFunction is { } function:
                return new DstHoverResult(
                    name + ParameterList(function.Parameters),
                    Location(function.File, function.Line) + DocSuffix(function.Doc)
                );
            case ViewKind.Library when LuaStdLib.Libraries[view.Name].TryGetValue(name, out var parameters):
                return new DstHoverResult(
                    view.Name + "." + name + (parameters is null ? "" : ParameterList(parameters)),
                    "Lua standard library"
                );
            default:
                return null;
        }
    }

    private DstHoverResult? IdentifierHover(string name, CaretScope scope, bool modEnvironment)
    {
        if (
            (scope.Visible.TryGetValue(name, out var local) || scope.Analysis.Globals.TryGetValue(name, out local))
            && local.Kind == ValueKind.Function
        )
        {
            var function = local.Function!;
            return new DstHoverResult(
                name + ParameterList(DstIndexBuilder.CallParameters(function)),
                Location(function.ModulePath + ".lua", function.Line) + DocSuffix(function.Doc)
            );
        }
        if (modEnvironment && _index.AllModEnvironment().TryGetValue(name, out var parameters))
            return new DstHoverResult(parameters is null ? name : name + ParameterList(parameters), "mod environment");
        if (_index.FindFunction("G:" + name) is { } global)
            return new DstHoverResult(
                name + ParameterList(global.Parameters),
                Location(global.File, global.Line) + DocSuffix(global.Doc)
            );
        if (LuaStdLib.BaseFunctions.TryGetValue(name, out var builtin))
            return new DstHoverResult(name + ParameterList(builtin), "Lua standard library");
        return null;
    }

    private IReadOnlyList<string>? MemberParameters(TypeView view, char separator, string name)
    {
        switch (view.Kind)
        {
            case ViewKind.Component or ViewKind.Class when view.Class is { } cls:
                return MethodsOf(cls).Find(m => m.Name == name)?.Parameters;
            case ViewKind.Entity when separator == ':':
                return _index.FindClass("EntityScript") is { } entityScript
                    ? MethodsOf(entityScript).Find(m => m.Name == name)?.Parameters
                    : null;
            case ViewKind.IndexTable when view.IndexTable!.TryGetValue(name, out var reference):
                return FromRef(reference).IndexFunction?.Parameters;
            case ViewKind.LocalTable
                when view.LocalTable!.Fields.TryGetValue(name, out var field) && field.Kind == ValueKind.Function:
                return DstIndexBuilder.CallParameters(field.Function!);
            case ViewKind.Library when LuaStdLib.Libraries[view.Name].TryGetValue(name, out var parameters):
                return parameters;
            default:
                return null;
        }
    }

    private IReadOnlyList<string>? IdentifierParameters(string name, CaretScope scope, bool modEnvironment)
    {
        if (
            (scope.Visible.TryGetValue(name, out var local) || scope.Analysis.Globals.TryGetValue(name, out local))
            && local.Kind == ValueKind.Function
        )
            return DstIndexBuilder.CallParameters(local.Function!);
        if (modEnvironment && _index.AllModEnvironment().TryGetValue(name, out var parameters) && parameters is not null)
            return parameters;
        if (_index.FindFunction("G:" + name) is { } global)
            return global.Parameters;
        return LuaStdLib.BaseFunctions.TryGetValue(name, out var builtin) ? builtin : null;
    }
}
