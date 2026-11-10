namespace Darkraise.Games.DontStarve.Lua;

using System.Runtime.CompilerServices;
using System.Text;

/// <summary>One <c>Asset("TYPE", "path"[, param])</c> call. The range is the path argument's, or the whole call's when the
/// path has no literal part; lines and columns are 0-based and the end column is exclusive.</summary>
public sealed record DstAssetDeclaration(
    string Type,
    string? Path,
    string? Pattern,
    string? Param,
    int Line,
    int StartColumn,
    int EndLine,
    int EndColumn
);

public enum DstAssetTableKind
{
    PrefabAssets,
    ModmainAssets,
}

/// <summary>A literal table that a new <c>Asset(...)</c> line could be inserted into.</summary>
public sealed record DstAssetTable(
    DstAssetTableKind Kind,
    string? PrefabName,
    int OpenLine,
    int OpenColumn,
    int CloseLine,
    int CloseColumn,
    int EntryCount,
    int LastEntryEndLine,
    int LastEntryEndColumn,
    bool LastEntryHasComma,
    string? EntryIndent
);

public sealed record DstAssetReference(string Call, string Path, int Line, int StartColumn, int EndColumn);

public sealed record DstAssetFileFacts(
    IReadOnlyList<DstAssetDeclaration> Assets,
    IReadOnlyList<DstAssetTable> AssetTables,
    IReadOnlyList<DstAssetReference> References,
    IReadOnlyList<string> Banks,
    IReadOnlyList<string> Builds,
    bool AssignsAssetsNonLiterally,
    IReadOnlyList<string> PathLiterals
);

/// <summary>Collects what a mod's Lua file declares about assets: its <c>Asset(...)</c> calls, the literal tables they
/// sit in, atlas registration calls, the banks and builds it sets and other strings that name an asset file.</summary>
public static class DstAssetDeclarations
{
    public static readonly IReadOnlySet<string> KnownTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "ANIM",
        "ATLAS",
        "ATLAS_BUILD",
        "DYNAMIC_ANIM",
        "FILE",
        "IMAGE",
        "INV_IMAGE",
        "MINIMAP_IMAGE",
        "PKGREF",
        "SCRIPT",
        "SHADER",
        "SOUND",
        "SOUNDPACKAGE",
    };

    public static DstAssetFileFacts Collect(LuaParsedText parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        var collector = new Collector(parsed.Lines);
        collector.Block(parsed.Chunk.Body);
        return collector.Facts();
    }

    public static IReadOnlyList<string> ModInfoIconPaths(LuaParsedText modinfo)
    {
        ArgumentNullException.ThrowIfNull(modinfo);
        string? atlas = null;
        string? icon = null;
        foreach (var statement in modinfo.Chunk.Body.Statements)
        {
            if (statement is not AssignStatement assign)
                continue;
            for (int i = 0; i < assign.Targets.Count && i < assign.Values.Count; i++)
            {
                if (assign.Values[i] is not StringExpression { Value.Length: > 0 } value)
                    continue;
                string text = value.Value.Replace('\\', '/');
                switch (assign.Targets[i])
                {
                    case NameExpression { Name: "icon_atlas" }:
                        atlas = text;
                        break;
                    case NameExpression { Name: "icon" }:
                        icon = text;
                        break;
                    default:
                        break;
                }
            }
        }
        if (atlas is null)
            return icon is null ? [] : [icon];
        if (icon is null)
            return [atlas];
        return [atlas, atlas[..(atlas.LastIndexOf('/') + 1)] + icon];
    }

    public static bool PatternMatches(string pattern, string path)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(path);
        int p = 0,
            s = 0,
            star = -1,
            mark = 0;
        while (s < path.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = s;
            }
            else if (p < pattern.Length && char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(path[s]))
            {
                p++;
                s++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                s = ++mark;
            }
            else
            {
                return false;
            }
        }
        while (p < pattern.Length && pattern[p] == '*')
            p++;
        return p == pattern.Length;
    }

    public static bool IsNameOnly(string type, string path)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(path);
        return type is "INV_IMAGE" or "MINIMAP_IMAGE"
            || (type == "PKGREF" && path.EndsWith(".dyn", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsSoundAsset(string type, string path)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(path);
        return type is "SOUND" or "SOUNDPACKAGE"
            || (type == "PKGREF" && path.EndsWith(".fev", StringComparison.OrdinalIgnoreCase))
            || path.EndsWith(".fsb", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".ogv", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Collector(string[] lines)
    {
        private static readonly string[] PathExtensions = [".zip", ".dyn", ".xml", ".tex", ".fev", ".fsb", ".ksh"];

        private readonly List<DstAssetDeclaration> _assets = [];
        private readonly List<DstAssetReference> _references = [];
        private readonly List<string> _banks = [];
        private readonly List<string> _builds = [];
        private readonly List<string> _pathLiterals = [];
        private readonly HashSet<string> _seenBanks = new(StringComparer.Ordinal);
        private readonly HashSet<string> _seenBuilds = new(StringComparer.Ordinal);
        private readonly HashSet<string> _seenPathLiterals = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string? Name, LuaExpression Assets, int Line, int Column)> _prefabCalls = [];
        private readonly List<(string Name, int Line, int Column, TableExpression Table)> _localTables = [];
        private TableExpression? _modmainTable;
        private bool _assignsAssetsNonLiterally;
        private int _depth;

        public void Block(LuaBlock block)
        {
            _depth++;
            foreach (var statement in block.Statements)
                Statement(statement);
            _depth--;
        }

        public DstAssetFileFacts Facts()
        {
            var tables = new List<(TableExpression Node, DstAssetTableKind Kind, string? PrefabName)>();
            foreach (var (name, assets, line, column) in _prefabCalls)
            {
                var table = assets switch
                {
                    TableExpression literal => literal,
                    NameExpression bound => LatestLocalTable(bound.Name, line, column),
                    _ => null,
                };
                if (table is not null && !tables.Exists(t => ReferenceEquals(t.Node, table)))
                    tables.Add((table, DstAssetTableKind.PrefabAssets, name));
            }
            if (_modmainTable is not null)
                tables.Add((_modmainTable, DstAssetTableKind.ModmainAssets, null));

            // Read-only copies: facts are cached and shared between readers, so none may change another's view.
            return new DstAssetFileFacts(
                _assets.OrderBy(a => a.Line).ThenBy(a => a.StartColumn).ToList().AsReadOnly(),
                tables
                    .OrderBy(t => t.Node.Line)
                    .ThenBy(t => t.Node.Column)
                    .Select(t => Describe(t.Node, t.Kind, t.PrefabName))
                    .ToList()
                    .AsReadOnly(),
                _references.ToList().AsReadOnly(),
                _banks.ToList().AsReadOnly(),
                _builds.ToList().AsReadOnly(),
                _assignsAssetsNonLiterally,
                _pathLiterals.ToList().AsReadOnly()
            );
        }

        private TableExpression? LatestLocalTable(string name, int line, int column)
        {
            TableExpression? found = null;
            int foundLine = -1,
                foundColumn = -1;
            foreach (var local in _localTables)
            {
                bool before = local.Line < line || (local.Line == line && local.Column < column);
                bool later = local.Line > foundLine || (local.Line == foundLine && local.Column > foundColumn);
                if (local.Name == name && before && later)
                {
                    found = local.Table;
                    foundLine = local.Line;
                    foundColumn = local.Column;
                }
            }
            return found;
        }

        private DstAssetTable Describe(TableExpression table, DstAssetTableKind kind, string? prefabName)
        {
            int closeLine = table.EndLine;
            int closeColumn = table.EndColumn - 1;
            if (table.Fields.Count == 0)
                return new DstAssetTable(
                    kind,
                    prefabName,
                    table.Line,
                    table.Column,
                    closeLine,
                    closeColumn,
                    0,
                    -1,
                    -1,
                    false,
                    null
                );

            var last = table.Fields[^1].Value;
            var tokens = LuaLexer.Lex(Slice(last.EndLine, last.EndColumn, closeLine, closeColumn)).Tokens;
            bool hasSeparator = tokens.Count > 0 && tokens[0].Kind is LuaTokenKind.Comma or LuaTokenKind.Semicolon;
            string line = lines[last.Line];
            int indent = 0;
            while (indent < line.Length && line[indent] is ' ' or '\t')
                indent++;
            return new DstAssetTable(
                kind,
                prefabName,
                table.Line,
                table.Column,
                closeLine,
                closeColumn,
                table.Fields.Count,
                last.EndLine,
                last.EndColumn,
                hasSeparator,
                line[..indent]
            );
        }

        private string Slice(int startLine, int startColumn, int endLine, int endColumn)
        {
            string first = lines[startLine];
            startColumn = Math.Min(startColumn, first.Length);
            if (startLine == endLine)
                return first[startColumn..Math.Clamp(endColumn, startColumn, first.Length)];
            var text = new StringBuilder(first[startColumn..]);
            for (int i = startLine + 1; i < endLine; i++)
                text.Append('\n').Append(lines[i]);
            string end = lines[endLine];
            return text.Append('\n').Append(end[..Math.Min(endColumn, end.Length)]).ToString();
        }

        private void Statement(LuaStatement statement)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                return;
            switch (statement)
            {
                case LocalStatement local:
                    for (int i = 0; i < local.Names.Count && i < local.Values.Count; i++)
                    {
                        if (local.Values[i] is TableExpression table)
                            _localTables.Add((local.Names[i], local.Line, local.Column, table));
                    }
                    Expressions(local.Values);
                    break;
                case LocalFunctionStatement localFunction:
                    Block(localFunction.Function.Body);
                    break;
                case FunctionStatement function:
                    Block(function.Function.Body);
                    break;
                case AssignStatement assign:
                    for (int i = 0; i < assign.Targets.Count; i++)
                    {
                        if (assign.Targets[i] is not NameExpression { Name: "Assets" })
                            continue;
                        if (
                            _depth == 1
                            && _modmainTable is null
                            && i < assign.Values.Count
                            && assign.Values[i] is TableExpression literal
                        )
                            _modmainTable = literal;
                        else
                            _assignsAssetsNonLiterally = true;
                    }
                    Expressions(assign.Targets);
                    Expressions(assign.Values);
                    break;
                case CallStatement call:
                    Expression(call.Call);
                    break;
                case DoStatement doStatement:
                    Block(doStatement.Body);
                    break;
                case WhileStatement whileStatement:
                    Expression(whileStatement.Condition);
                    Block(whileStatement.Body);
                    break;
                case RepeatStatement repeat:
                    Block(repeat.Body);
                    Expression(repeat.Condition);
                    break;
                case IfStatement ifStatement:
                    foreach (var clause in ifStatement.Clauses)
                    {
                        Expression(clause.Condition);
                        Block(clause.Body);
                    }
                    if (ifStatement.Else is { } elseBlock)
                        Block(elseBlock);
                    break;
                case NumericForStatement numericFor:
                    Expression(numericFor.Start);
                    Expression(numericFor.Limit);
                    if (numericFor.Step is { } step)
                        Expression(step);
                    Block(numericFor.Body);
                    break;
                case GenericForStatement genericFor:
                    Expressions(genericFor.Iterators);
                    Block(genericFor.Body);
                    break;
                case ReturnStatement returnStatement:
                    Expressions(returnStatement.Values);
                    break;
                default:
                    break;
            }
        }

        private void Expressions(List<LuaExpression> expressions)
        {
            foreach (var expression in expressions)
                Expression(expression);
        }

        private void Expression(LuaExpression expression)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                return;
            switch (expression)
            {
                case StringExpression text:
                    PathLiteral(text.Value);
                    break;
                case CallExpression call:
                    Call(call);
                    break;
                case MethodCallExpression method:
                    if (
                        method.Method is "SetBank" or "SetBuild"
                        && method.Receiver is MemberExpression { Name: "AnimState" } or NameExpression { Name: "AnimState" }
                        && method.Arguments.Count > 0
                        && method.Arguments[0] is StringExpression { Value.Length: > 0 } name
                    )
                    {
                        if (method.Method == "SetBank" ? _seenBanks.Add(name.Value) : _seenBuilds.Add(name.Value))
                            (method.Method == "SetBank" ? _banks : _builds).Add(name.Value);
                    }
                    Expression(method.Receiver);
                    Expressions(method.Arguments);
                    break;
                case FunctionExpression function:
                    Block(function.Body);
                    break;
                case TableExpression table:
                    foreach (var field in table.Fields)
                    {
                        if (field.Key is { } key)
                            Expression(key);
                        Expression(field.Value);
                    }
                    break;
                case BinaryExpression binary:
                    Expression(binary.Left);
                    Expression(binary.Right);
                    break;
                case UnaryExpression unary:
                    Expression(unary.Operand);
                    break;
                case ParenExpression paren:
                    Expression(paren.Inner);
                    break;
                case MemberExpression member:
                    Expression(member.Target);
                    break;
                case IndexExpression index:
                    Expression(index.Target);
                    Expression(index.Key);
                    break;
                default:
                    break;
            }
        }

        private void Call(CallExpression call)
        {
            bool isAsset = call.Callee is NameExpression { Name: "Asset" };
            string? referenceName = call.Callee switch
            {
                NameExpression { Name: var n } when IsReferenceCall(n) => n,
                MemberExpression { Name: var n } when IsReferenceCall(n) => n,
                _ => null,
            };
            List<LuaExpression>? pathParts = null;

            if (isAsset && call.Arguments.Count >= 2)
            {
                pathParts = PathParts(call.Arguments[1]);
                if (call.Arguments[0] is StringExpression type)
                    Declare(call, type, pathParts);
            }
            else if (call.Callee is NameExpression { Name: "Prefab" } && call.Arguments.Count >= 3)
            {
                string? name = call.Arguments[0] is StringExpression { Value.Length: > 0 } literal ? literal.Value : null;
                _prefabCalls.Add((name, call.Arguments[2], call.Line, call.Column));
            }
            else if (
                referenceName is not null
                && call.Arguments.Count > 0
                && call.Arguments[0] is StringExpression { Value.Length: > 0 } path
            )
            {
                _references.Add(
                    new DstAssetReference(referenceName, path.Value.Replace('\\', '/'), path.Line, path.Column, path.EndColumn)
                );
            }

            Expression(call.Callee);
            for (int i = 0; i < call.Arguments.Count; i++)
            {
                var argument = call.Arguments[i];
                if (isAsset && i == 0 && argument is StringExpression)
                    continue;
                if (isAsset && i == 1 && pathParts is not null)
                {
                    foreach (var part in pathParts)
                    {
                        if (part is not StringExpression)
                            Expression(part);
                    }
                    continue;
                }
                if (referenceName is not null && i == 0 && argument is StringExpression)
                    continue;
                Expression(argument);
            }
        }

        private static bool IsReferenceCall(string name) =>
            name is "AddMinimapAtlas" or "RegisterInventoryItemAtlas" or "RegisterScrapbookIconAtlas";

        // A concatenation chain is as deep as the chain is long, so the flattening is iterative, not recursive.
        private static List<LuaExpression> PathParts(LuaExpression path)
        {
            var parts = new List<LuaExpression>();
            var pending = new Stack<LuaExpression>();
            pending.Push(path);
            while (pending.Count > 0)
            {
                switch (pending.Pop())
                {
                    case ParenExpression paren:
                        pending.Push(paren.Inner);
                        break;
                    case BinaryExpression { Operator: LuaTokenKind.Concat } concat:
                        pending.Push(concat.Right);
                        pending.Push(concat.Left);
                        break;
                    case var part:
                        parts.Add(part);
                        break;
                }
            }
            return parts;
        }

        private void Declare(CallExpression call, StringExpression type, List<LuaExpression> parts)
        {
            bool hasNonLiteral = parts.Exists(p => p is not StringExpression);
            bool hasContent = parts.Exists(p => p is StringExpression { Value.Length: > 0 });
            string? path = null;
            string? pattern = null;
            LuaNode range = call;
            if (!hasNonLiteral)
            {
                if (!hasContent)
                    return;
                path = string.Concat(parts.Select(p => ((StringExpression)p).Value)).Replace('\\', '/');
                range = call.Arguments[1];
            }
            else if (hasContent)
            {
                pattern = PatternOf(parts);
                range = call.Arguments[1];
            }

            string? param = null;
            if (call.Arguments.Count >= 3)
            {
                var third = call.Arguments[2];
                param = Slice(third.Line, third.Column, third.EndLine, third.EndColumn);
            }
            _assets.Add(
                new DstAssetDeclaration(
                    type.Value,
                    path,
                    pattern,
                    param,
                    range.Line,
                    range.Column,
                    range.EndLine,
                    range.EndColumn
                )
            );
        }

        private static string PatternOf(List<LuaExpression> parts)
        {
            var pattern = new StringBuilder();
            bool afterWildcard = false;
            foreach (var part in parts)
            {
                if (part is StringExpression { Value.Length: > 0 } literal)
                {
                    pattern.Append(literal.Value.Replace('\\', '/'));
                    afterWildcard = false;
                }
                else if (!afterWildcard)
                {
                    pattern.Append('*');
                    afterWildcard = true;
                }
            }
            return pattern.ToString();
        }

        private void PathLiteral(string value)
        {
            string path = value.Replace('\\', '/');
            if (path.StartsWith('/'))
                path = path[1..];
            if (
                path.Contains('/', StringComparison.Ordinal)
                && Array.Exists(PathExtensions, e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase))
                && _seenPathLiterals.Add(path)
            )
                _pathLiterals.Add(path);
        }
    }
}
