namespace Darkraise.Games.DontStarve.Lua;

using System.Globalization;
using System.Text;

public enum DstCompletionKind
{
    Method,
    Function,
    Field,
    Property,
    Variable,
    Module,
    Keyword,
    Constant,
    Class,
    Text,
}

/// <summary>One suggestion. Snippet uses $1/${1:name} tab stops; ReplaceStartColumn, when set, is where the accepted
/// text starts replacing (the column after a string's opening quote).</summary>
public sealed record DstCompletionItem(
    string Label,
    DstCompletionKind Kind,
    string? Detail,
    string? Snippet,
    int SortGroup,
    int? ReplaceStartColumn = null
);

internal enum ViewKind
{
    Unknown,
    Entity,
    Components,
    Component,
    Class,
    Engine,
    LocalTable,
    IndexTable,
    KeyTree,
    Globals,
    Library,
    LocalFunction,
    IndexFunction,
}

/// <summary>A resolved receiver: an analysis value or an index reference, turned into what completion lists.</summary>
internal sealed class TypeView
{
    public static TypeView Unknown { get; } = new() { Kind = ViewKind.Unknown };

    public ViewKind Kind { get; init; }

    public string Name { get; init; } = "";

    public EntityShape? Shape { get; init; }

    public DstClassInfo? Class { get; init; }

    public TableValue? LocalTable { get; init; }

    public Dictionary<string, string>? IndexTable { get; init; }

    public DstKeyTree? Tree { get; init; }

    public FunctionValue? LocalFunction { get; init; }

    public DstFunctionInfo? IndexFunction { get; init; }
}

/// <summary>
/// Completion, hover and parameter hints for Don't Starve Together Lua over a <see cref="DstApiIndex"/> (a mod's, with
/// the game's as its base, or <see cref="DstApiIndex.Empty"/> when there are no game scripts). UI-free: it returns
/// neutral records that an editor adapter maps to its own types. Member and string contexts list index items only.
/// </summary>
public sealed partial class DstCompletionEngine
{
    private static readonly string[] StandardEntityFields = ["components", "entity", "prefab", "GUID"];
    private static readonly HashSet<string> ComponentNameCalls = new(StringComparer.Ordinal)
    {
        "AddComponent",
        "RemoveComponent",
        "components[",
    };
    private static readonly HashSet<string> PrefabNameCalls = new(StringComparer.Ordinal)
    {
        "SpawnPrefab",
        "Prefab",
        "AddPrefabPostInit",
    };
    private static readonly HashSet<string> TagCalls = new(StringComparer.Ordinal) { "AddTag", "HasTag", "RemoveTag" };
    private static readonly HashSet<string> EventCalls = new(StringComparer.Ordinal)
    {
        "ListenForEvent",
        "PushEvent",
        "RemoveEventCallback",
    };

    private readonly DstApiIndex _index;
    private readonly EntityExpander _expander;

    public DstCompletionEngine(DstApiIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        _index = index;
        _expander = new EntityExpander(index);
    }

    private enum Vocabulary
    {
        Components,
        Prefabs,
        Tags,
        Events,
        Modules,
    }

    /// <summary>How long the last query's bounded caret pass took.</summary>
    public double LastCaretPassMilliseconds { get; private set; }

    public IReadOnlyList<DstCompletionItem> Complete(DstEditorRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        LastCaretPassMilliseconds = 0;
        if ((uint)request.Line >= (uint)request.LineCount)
            return [];
        if (CodeLine(request) is not { } line || LuaCaretContext.At(line, request.Column) is not { } context)
            return [];
        var items = new List<DstCompletionItem>();
        if (context.Kind == CaretContextKind.String)
        {
            AddStringItems(items, context, request);
            return Filter(items, context.Prefix);
        }
        var scope = Scope(request);
        if (context.Kind == CaretContextKind.Member)
            AddMemberItems(items, ResolveChain(context, scope), context.Separator, scope);
        else
            AddIdentifierItems(items, scope, request.ModEnvironment);
        return Filter(items, context.Prefix);
    }

    /// <summary>Whether a quote just typed opens a string argument this engine has a vocabulary for. A quote inside a
    /// long comment or long string opened on an earlier line never does.</summary>
    public static bool ShouldOpenOnQuote(DstEditorRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((uint)request.Line >= (uint)request.LineCount)
            return false;
        string line = request.GetLine(request.Line);
        int column = Math.Clamp(request.Column, 0, line.Length);
        bool opens = OpensOnQuote(line, column, request);
        // The lines above are lexed only when they could change the answer: the line scan says yes, or a long-bracket
        // closer before the caret could end a comment or string opened above and leave code after it.
        if (!opens && !HasLongCloser(line, column))
            return false;
        string? code = CodeLine(request, line);
        return code is not null && (ReferenceEquals(code, line) ? opens : OpensOnQuote(code, column, request));
    }

    private static string? CodeLine(DstEditorRequest request) => CodeLine(request, request.GetLine(request.Line));

    // The caret's line as code sees it: null when the caret sits inside a long comment or long string an earlier line
    // opened, else the line itself, or with the part before that bracket's closer blanked when the closer is on it.
    private static string? CodeLine(DstEditorRequest request, string line)
    {
        int level = OpenLongBracketAbove(request);
        if (level < 0)
            return line;
        string closer = "]" + new string('=', level) + "]";
        int at = line.IndexOf(closer, StringComparison.Ordinal);
        if (at < 0 || at + closer.Length > Math.Clamp(request.Column, 0, line.Length))
            return null;
        int code = at + closer.Length;
        return new string(' ', code) + line[code..];
    }

    private static bool OpensOnQuote(string line, int column, DstEditorRequest request) =>
        LuaCaretContext.At(line, column) is { Kind: CaretContextKind.String, Prefix.Length: 0 } context
        && StringVocabulary(context, request) is not null;

    private static bool HasLongCloser(string line, int column)
    {
        for (int i = line.IndexOf(']'); i >= 0 && i < column; i = line.IndexOf(']', i + 1))
        {
            int j = i + 1;
            while (j < column && line[j] == '=')
                j++;
            if (j < column && line[j] == ']')
                return true;
        }
        return false;
    }

    // The level of the long comment or long string the lines above the caret's line end inside, or -1.
    private static int OpenLongBracketAbove(DstEditorRequest request)
    {
        if (request.Line == 0)
            return -1;
        if (request.OpenLongBracketLevelAbove is { } cached)
            return cached(request.Line);
        var text = new StringBuilder();
        for (int line = 0; line < request.Line; line++)
            text.Append(request.GetLine(line)).Append('\n');
        return LuaLexer.OpenLongBracketLevel(text.ToString());
    }

    /// <summary>True after '.' or ':' on a name, or inside a string: where keywords and document words do not belong.</summary>
    public static bool IsMemberOrStringContext(string lineText, int column) =>
        LuaCaretContext.At(lineText ?? "", column) is { Kind: CaretContextKind.Member or CaretContextKind.String };

    /// <summary>True wherever keywords and document words do not belong: after '.' or ':', inside a string or a
    /// comment, after a number, and inside a long comment or long string that an earlier line opened.</summary>
    public static bool IsWordlessContext(DstEditorRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((uint)request.Line >= (uint)request.LineCount)
            return false;
        return CodeLine(request) is not { } line
            || LuaCaretContext.At(line, request.Column) is null or { Kind: CaretContextKind.Member or CaretContextKind.String };
    }

    private CaretScope Scope(DstEditorRequest request)
    {
        var scope = LuaCaretAnalyzer.Analyze(request, out double milliseconds);
        LastCaretPassMilliseconds = milliseconds;
        return scope;
    }

    private static List<DstCompletionItem> Filter(List<DstCompletionItem> items, string prefix)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var kept = new List<DstCompletionItem>(items.Count);
        foreach (var item in items)
        {
            if (item.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && seen.Add(item.Label))
                kept.Add(item);
        }
        return kept;
    }

    private static Vocabulary? StringVocabulary(CaretContext context, DstEditorRequest request)
    {
        if (ComponentNameCalls.Contains(context.Function))
            return Vocabulary.Components;
        if (PrefabNameCalls.Contains(context.Function))
            return Vocabulary.Prefabs;
        if (TagCalls.Contains(context.Function))
            return Vocabulary.Tags;
        if (EventCalls.Contains(context.Function))
            return Vocabulary.Events;
        if (context.Function == "require")
            return Vocabulary.Modules;
        if (context.AfterListSeparator && InPrefabFiles(request, context.QuoteColumn))
            return Vocabulary.Prefabs;
        return null;
    }

    // An entry of `PrefabFiles = { ... }`: the last PrefabFiles within 30 lines opened a brace that has not closed.
    private static bool InPrefabFiles(DstEditorRequest request, int quoteColumn)
    {
        var text = new StringBuilder();
        for (int line = Math.Max(0, request.Line - 30); line < request.Line; line++)
            text.Append(request.GetLine(line)).Append('\n');
        string current = request.GetLine(request.Line);
        text.Append(current, 0, Math.Clamp(quoteColumn, 0, current.Length));
        string before = text.ToString();
        int at = before.LastIndexOf("PrefabFiles", StringComparison.Ordinal);
        if (at < 0)
            return false;
        int brace = before.IndexOf('{', at);
        return brace >= 0 && before.IndexOf('}', brace) < 0;
    }

    private void AddStringItems(List<DstCompletionItem> items, CaretContext context, DstEditorRequest request)
    {
        int replace = context.QuoteColumn + 1;
        var (names, kind, detail) = StringVocabulary(context, request) switch
        {
            Vocabulary.Components => (_index.AllComponentNames(), DstCompletionKind.Class, "component"),
            Vocabulary.Prefabs => (_index.AllPrefabNames(), DstCompletionKind.Constant, "prefab"),
            Vocabulary.Tags => (_index.AllTags(), DstCompletionKind.Constant, "tag"),
            Vocabulary.Events => (_index.AllEvents(), DstCompletionKind.Constant, "event"),
            Vocabulary.Modules => (_index.AllModulePaths(), DstCompletionKind.Module, "module"),
            _ => (new SortedSet<string>(StringComparer.Ordinal), DstCompletionKind.Text, ""),
        };
        foreach (string name in names)
            items.Add(new DstCompletionItem(name, kind, detail, null, 0, replace));
    }

    internal TypeView ResolveChain(CaretContext context, CaretScope scope)
    {
        if (context.RootIsCall)
            return TypeView.Unknown;
        var view = Root(context.Root, scope);
        foreach (var member in context.Members)
        {
            if (view.Kind == ViewKind.Unknown)
                break;
            view = member.IsCall ? TypeView.Unknown : MemberOf(view, member.Name);
        }
        return view;
    }

    private TypeView Root(string name, CaretScope scope)
    {
        if (scope.Visible.TryGetValue(name, out var local))
            return FromValue(local);
        if (scope.Analysis.Globals.TryGetValue(name, out var fileGlobal))
            return FromValue(fileGlobal);
        return GlobalRoot(name);
    }

    private TypeView GlobalRoot(string name)
    {
        switch (name)
        {
            case "TUNING":
                return _index.FindTuning() is { } tuning
                    ? new TypeView
                    {
                        Kind = ViewKind.KeyTree,
                        Tree = tuning,
                        Name = name,
                    }
                    : TypeView.Unknown;
            case "STRINGS":
                return _index.FindStrings() is { } strings
                    ? new TypeView
                    {
                        Kind = ViewKind.KeyTree,
                        Tree = strings,
                        Name = name,
                    }
                    : TypeView.Unknown;
            case "GLOBAL":
                return new TypeView { Kind = ViewKind.Globals, Name = name };
            default:
                break;
        }
        if (LuaStdLib.Libraries.ContainsKey(name))
            return new TypeView { Kind = ViewKind.Library, Name = name };
        return _index.FindGlobal(name) is { } reference ? FromRef(reference) : TypeView.Unknown;
    }

    private static TypeView Entity(EntityShape shape) => new() { Kind = ViewKind.Entity, Shape = shape };

    private TypeView Component(string name) =>
        new()
        {
            Kind = ViewKind.Component,
            Name = name,
            Class = _index.FindComponent(name),
        };

    private TypeView FromValue(LuaValue value) =>
        value.Kind switch
        {
            ValueKind.Entity => Entity(_expander.Expand(value.Entity!.Events)),
            ValueKind.ComponentsTable => new TypeView
            {
                Kind = ViewKind.Components,
                Shape = _expander.Expand(value.Entity!.Events),
            },
            ValueKind.Component => Component(value.Name),
            ValueKind.Class => new TypeView
            {
                Kind = ViewKind.Class,
                Class = DstIndexBuilder.ToClassInfo(value.Class!, value.Class!.Name ?? ""),
            },
            ValueKind.EngineObject => new TypeView { Kind = ViewKind.Engine, Name = value.Name },
            ValueKind.Table => new TypeView { Kind = ViewKind.LocalTable, LocalTable = value.Table },
            ValueKind.Function => new TypeView { Kind = ViewKind.LocalFunction, LocalFunction = value.Function },
            ValueKind.Module => _index.FindModuleExport(value.Name) is { } reference ? FromRef(reference) : TypeView.Unknown,
            ValueKind.ModuleMember => ModuleMember(value.Name),
            ValueKind.Global => GlobalPath(value.Name),
            _ => TypeView.Unknown,
        };

    private TypeView ModuleMember(string pathAndMember)
    {
        int hash = pathAndMember.IndexOf('#');
        string path = pathAndMember[..hash];
        string member = pathAndMember[(hash + 1)..];
        return _index.FindTable("M:" + path) is { } fields && fields.TryGetValue(member, out var reference)
            ? FromRef(reference)
            : TypeView.Unknown;
    }

    private TypeView GlobalPath(string dotted)
    {
        string[] parts = dotted.Split('.');
        var view = GlobalRoot(parts[0]);
        for (int i = 1; i < parts.Length && view.Kind != ViewKind.Unknown; i++)
            view = MemberOf(view, parts[i]);
        return view;
    }

    private TypeView FromRef(string reference)
    {
        var (kind, key) = DstTypeRef.Split(reference);
        return kind switch
        {
            "class" => _index.FindClass(key) is { } cls ? new TypeView { Kind = ViewKind.Class, Class = cls } : TypeView.Unknown,
            "component" => Component(key),
            "function" => _index.FindFunction(key) is { } function
                ? new TypeView { Kind = ViewKind.IndexFunction, IndexFunction = function }
                : TypeView.Unknown,
            "table" => _index.FindTable(key) is { } table
                ? new TypeView { Kind = ViewKind.IndexTable, IndexTable = table }
                : TypeView.Unknown,
            _ => TypeView.Unknown,
        };
    }

    private TypeView MemberOf(TypeView view, string name)
    {
        switch (view.Kind)
        {
            case ViewKind.Entity:
                if (name == "components")
                    return new TypeView { Kind = ViewKind.Components, Shape = view.Shape };
                if (name == "entity")
                    return new TypeView { Kind = ViewKind.Engine, Name = "entity" };
                return view.Shape!.Parts.Contains(name) || _index.AllEngineParts().Contains(name)
                    ? new TypeView { Kind = ViewKind.Engine, Name = name }
                    : TypeView.Unknown;
            case ViewKind.Components:
                return Component(name);
            case ViewKind.Component or ViewKind.Class:
                return name == "inst" && view.Class is { } owner && owner.Fields.Contains("inst")
                    ? Entity(new EntityShape())
                    : TypeView.Unknown;
            case ViewKind.LocalTable:
                return view.LocalTable!.Fields.TryGetValue(name, out var field) ? FromValue(field) : TypeView.Unknown;
            case ViewKind.IndexTable:
                return view.IndexTable!.TryGetValue(name, out var reference) ? FromRef(reference) : TypeView.Unknown;
            case ViewKind.KeyTree:
                return view.Tree!.Children.TryGetValue(name, out var child)
                    ? new TypeView
                    {
                        Kind = ViewKind.KeyTree,
                        Tree = child,
                        Name = name,
                    }
                    : TypeView.Unknown;
            case ViewKind.Globals:
                return GlobalRoot(name);
            default:
                return TypeView.Unknown;
        }
    }

    internal List<DstMethodInfo> MethodsOf(DstClassInfo cls)
    {
        var methods = new List<DstMethodInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int depth = 0;
        for (
            var current = cls;
            current is not null && depth < 8;
            current = current.BaseKey is { } key ? _index.FindClass(key) : null, depth++
        )
        {
            foreach (var method in current.Methods.Values)
            {
                if (seen.Add(method.Name))
                    methods.Add(method);
            }
        }
        return methods;
    }

    internal List<string> FieldsOf(DstClassInfo cls)
    {
        var fields = new List<string>();
        int depth = 0;
        for (
            var current = cls;
            current is not null && depth < 8;
            current = current.BaseKey is { } key ? _index.FindClass(key) : null, depth++
        )
        {
            foreach (string field in current.Fields)
            {
                if (!fields.Contains(field))
                    fields.Add(field);
            }
        }
        return fields;
    }

    private void AddMemberItems(List<DstCompletionItem> items, TypeView view, char separator, CaretScope scope)
    {
        switch (view.Kind)
        {
            case ViewKind.Components when separator == '.':
                foreach (var (name, origin) in view.Shape!.Components)
                    items.Add(
                        new DstCompletionItem(
                            name,
                            DstCompletionKind.Field,
                            OriginText(origin, scope.Analysis.ModulePath),
                            null,
                            0
                        )
                    );
                foreach (string name in _index.AllComponentNames())
                {
                    if (!view.Shape.Components.ContainsKey(name))
                        items.Add(new DstCompletionItem(name, DstCompletionKind.Field, "not added here", null, 1));
                }
                break;
            case ViewKind.Component or ViewKind.Class when view.Class is { } cls:
                if (separator == ':')
                {
                    foreach (var method in MethodsOf(cls))
                        items.Add(MethodItem(method, 0));
                }
                else
                {
                    foreach (string field in FieldsOf(cls))
                        items.Add(new DstCompletionItem(field, DstCompletionKind.Field, cls.Name, null, 0));
                }
                break;
            case ViewKind.Entity when separator == ':':
                if (_index.FindClass("EntityScript") is { } entityScript)
                {
                    foreach (var method in MethodsOf(entityScript))
                        items.Add(MethodItem(method, 0));
                }
                break;
            case ViewKind.Entity:
                foreach (string field in view.Shape!.Fields)
                    items.Add(new DstCompletionItem(field, DstCompletionKind.Field, "set here", null, 0));
                foreach (
                    string part in view.Shape.Parts.Count > 0 ? (IEnumerable<string>)view.Shape.Parts : _index.AllEngineParts()
                )
                    items.Add(new DstCompletionItem(part, DstCompletionKind.Property, "engine", null, 1));
                foreach (string field in StandardEntityFields)
                    items.Add(new DstCompletionItem(field, DstCompletionKind.Field, "entity", null, 2));
                break;
            case ViewKind.Engine when separator == ':':
            {
                int rank = 0;
                foreach (
                    var (name, use) in _index
                        .EngineMethodsOf(view.Name)
                        .OrderByDescending(p => p.Value.Uses)
                        .ThenBy(p => p.Key, StringComparer.Ordinal)
                )
                    items.Add(
                        new DstCompletionItem(
                            name,
                            DstCompletionKind.Method,
                            string.Create(CultureInfo.InvariantCulture, $"seen {use.Uses}×"),
                            null,
                            rank++
                        )
                    );
                break;
            }
            case ViewKind.LocalTable:
                foreach (var (name, value) in view.LocalTable!.Fields)
                {
                    items.Add(
                        value.Kind == ValueKind.Function
                            ? FunctionItem(name, DstIndexBuilder.CallParameters(value.Function!), null, 0)
                            : new DstCompletionItem(name, DstCompletionKind.Field, null, null, 0)
                    );
                }
                break;
            case ViewKind.IndexTable:
                foreach (var (name, reference) in view.IndexTable!)
                {
                    var (kind, key) = DstTypeRef.Split(reference);
                    items.Add(
                        kind == "function" && _index.FindFunction(key) is { } function
                            ? FunctionItem(name, function.Parameters, null, 0)
                            : new DstCompletionItem(name, DstCompletionKind.Field, null, null, 0)
                    );
                }
                break;
            case ViewKind.KeyTree when separator == '.':
                foreach (string key in view.Tree!.Children.Keys)
                    items.Add(new DstCompletionItem(key, DstCompletionKind.Constant, view.Name, null, 0));
                break;
            case ViewKind.Globals when separator == '.':
                foreach (string name in _index.AllGlobalNames())
                    items.Add(new DstCompletionItem(name, DstCompletionKind.Variable, "game global", null, 0));
                break;
            case ViewKind.Library when separator == '.':
                foreach (var (name, parameters) in LuaStdLib.Libraries[view.Name])
                {
                    items.Add(
                        parameters is null
                            ? new DstCompletionItem(name, DstCompletionKind.Constant, view.Name, null, 0)
                            : FunctionItem(name, parameters, view.Name, 0)
                    );
                }
                break;
            default:
                break;
        }
    }

    private void AddIdentifierItems(List<DstCompletionItem> items, CaretScope scope, bool modEnvironment)
    {
        foreach (var (name, value) in scope.Visible)
            items.Add(LocalItem(name, value, "local", 0));
        foreach (var (name, value) in scope.Analysis.Globals)
            items.Add(LocalItem(name, value, "this file", 1));
        if (modEnvironment)
        {
            foreach (var (name, parameters) in _index.AllModEnvironment())
            {
                items.Add(
                    parameters is null
                        ? new DstCompletionItem(name, DstCompletionKind.Variable, "mod environment", null, 1)
                        : FunctionItem(name, parameters, "mod environment", 1)
                );
            }
        }
        else
        {
            foreach (string name in _index.AllGlobalNames())
            {
                bool function = DstTypeRef.Split(_index.FindGlobal(name) ?? DstTypeRef.Unknown).Kind == "function";
                items.Add(
                    new DstCompletionItem(
                        name,
                        function ? DstCompletionKind.Function : DstCompletionKind.Variable,
                        "game global",
                        null,
                        1
                    )
                );
            }
        }
        foreach (string keyword in LuaStdLib.Keywords)
            items.Add(new DstCompletionItem(keyword, DstCompletionKind.Keyword, null, null, 2));
        foreach (var (name, parameters) in LuaStdLib.BaseFunctions)
            items.Add(FunctionItem(name, parameters, "Lua", 2));
        foreach (string library in LuaStdLib.Libraries.Keys)
            items.Add(new DstCompletionItem(library, DstCompletionKind.Module, "Lua", null, 2));
    }

    private static string OriginText(ComponentOrigin origin, string thisFile) =>
        (origin.Origin == thisFile ? "added here" : origin.Origin + ".lua") + (origin.ServerOnly ? " · server only" : "");

    private static DstCompletionItem LocalItem(string name, LuaValue value, string detail, int group) =>
        value.Kind == ValueKind.Function
            ? FunctionItem(name, DstIndexBuilder.CallParameters(value.Function!), detail, group)
            : new DstCompletionItem(name, DstCompletionKind.Variable, detail, null, group);

    private static DstCompletionItem MethodItem(DstMethodInfo method, int group) =>
        new(
            method.Name,
            DstCompletionKind.Method,
            ParameterList(method.Parameters),
            SnippetFor(method.Name, method.Parameters),
            group
        );

    private static DstCompletionItem FunctionItem(string name, IReadOnlyList<string> parameters, string? detail, int group) =>
        new(name, DstCompletionKind.Function, detail ?? ParameterList(parameters), SnippetFor(name, parameters), group);

    internal static string ParameterList(IReadOnlyList<string> parameters) => "(" + string.Join(", ", parameters) + ")";

    /// <summary>"Name(${1:a}, ${2:b})": one tab stop per declared parameter.</summary>
    internal static string SnippetFor(string name, IReadOnlyList<string> parameters)
    {
        var snippet = new StringBuilder(name).Append('(');
        for (int i = 0; i < parameters.Count; i++)
        {
            if (i > 0)
                snippet.Append(", ");
            snippet
                .Append("${")
                .Append((i + 1).ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(parameters[i])
                .Append('}');
        }
        return snippet.Append(')').ToString();
    }
}
