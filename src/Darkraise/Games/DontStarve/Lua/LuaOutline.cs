namespace Darkraise.Games.DontStarve.Lua;

using System.Runtime.CompilerServices;

public enum LuaOutlineKind
{
    Function,
    Method,
    Class,
    Prefab,
    Callback,
}

/// <summary>One outline entry. Line and EndLine are 0-based; Detail is a function's parameter list.</summary>
public sealed record LuaOutlineSymbol(
    string Name,
    string? Detail,
    LuaOutlineKind Kind,
    int Line,
    int EndLine,
    IReadOnlyList<LuaOutlineSymbol> Children
);

/// <summary>
/// A Lua file's outline from its syntax tree: named functions, a function defined inside another being its child;
/// classes made with Class(...), holding the methods the file declares on them wherever they appear, so a class spans
/// from its Class( line to the end of its last member; prefabs made in top-level code; and top-level calls that hand
/// the game a function, named by the callee and its first string argument. A statement that did not parse adds
/// nothing. Works on any Lua file.
/// </summary>
public static class LuaOutline
{
    public static IReadOnlyList<LuaOutlineSymbol> Build(LuaParsedText parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        var top = new List<Entry>();
        new Builder(parsed.Chunk.Body).Block(parsed.Chunk.Body, top, topLevel: true);
        return Freeze(top);
    }

    private static List<LuaOutlineSymbol> Freeze(List<Entry> entries)
    {
        var symbols = new List<LuaOutlineSymbol>(entries.Count);
        foreach (var entry in entries.OrderBy(e => e.Line))
            symbols.Add(
                new LuaOutlineSymbol(entry.Name, entry.Detail, entry.Kind, entry.Line, entry.EndLine, Freeze(entry.Children))
            );
        return symbols;
    }

    private sealed class Entry(string name, string? detail, LuaOutlineKind kind, int line, int endLine)
    {
        public string Name { get; } = name;

        public string? Detail { get; } = detail;

        public LuaOutlineKind Kind { get; } = kind;

        public int Line { get; } = line;

        public int EndLine { get; set; } = endLine;

        public List<Entry> Children { get; } = [];
    }

    private sealed class Builder
    {
        private static readonly HashSet<string> PrefabCalls = new(StringComparer.Ordinal) { "Prefab", "MakePlayerCharacter" };

        private readonly Dictionary<string, Entry> _classes = new(StringComparer.Ordinal);
        // Keyed by the Class(...) call itself (reference equality), so only the declaration found here is placed.
        private readonly Dictionary<CallExpression, Entry> _declarations = new();

        // Classes are found first, so a member declared anywhere in the file can join its class.
        public Builder(LuaBlock chunk)
        {
            foreach (var statement in chunk.Statements)
            {
                if (DeclaredClass(statement) is not { } declaration || _classes.ContainsKey(declaration.Name))
                    continue;
                var entry = new Entry(declaration.Name, null, LuaOutlineKind.Class, declaration.Call.Line, statement.EndLine);
                _classes[declaration.Name] = entry;
                _declarations[declaration.Call] = entry;
            }
        }

        public void Block(LuaBlock block, List<Entry> into, bool topLevel)
        {
            foreach (var statement in block.Statements)
                Statement(statement, into, topLevel);
        }

        private void Statement(LuaStatement statement, List<Entry> into, bool topLevel)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                return;
            if (
                topLevel
                && DeclaredClass(statement) is { } declaration
                && _declarations.Remove(declaration.Call, out var declared)
            )
            {
                into.Add(declared);
                foreach (var argument in declaration.Call.Arguments)
                    Expression(argument, declared.Children, topLevel: false);
                return;
            }
            switch (statement)
            {
                case LocalFunctionStatement local:
                    into.Add(Function(local.Name, LuaOutlineKind.Function, local.Line, local.Function, skipSelf: false));
                    break;
                case FunctionStatement function:
                    FunctionStatement(function, into, topLevel);
                    break;
                case LocalStatement local:
                    for (int i = 0; i < local.Values.Count; i++)
                    {
                        if (i < local.Names.Count && local.Values[i] is FunctionExpression literal)
                            into.Add(Function(local.Names[i], LuaOutlineKind.Function, local.Line, literal, skipSelf: false));
                        else
                            Expression(local.Values[i], into, topLevel);
                    }
                    break;
                case AssignStatement assign:
                    for (int i = 0; i < assign.Values.Count; i++)
                    {
                        if (
                            i < assign.Targets.Count
                            && assign.Values[i] is FunctionExpression literal
                            && Dotted(assign.Targets[i]) is { } name
                        )
                            AssignedFunction(name, assign.Line, literal, into, topLevel);
                        else
                            Expression(assign.Values[i], into, topLevel);
                    }
                    break;
                case CallStatement call:
                    if (topLevel && Callback(call) is { } callback)
                        into.Add(callback);
                    else
                        Expression(call.Call, into, topLevel);
                    break;
                case DoStatement doStatement:
                    Block(doStatement.Body, into, topLevel);
                    break;
                case WhileStatement whileStatement:
                    Expression(whileStatement.Condition, into, topLevel);
                    Block(whileStatement.Body, into, topLevel);
                    break;
                case RepeatStatement repeat:
                    Block(repeat.Body, into, topLevel);
                    Expression(repeat.Condition, into, topLevel);
                    break;
                case IfStatement ifStatement:
                    foreach (var clause in ifStatement.Clauses)
                    {
                        Expression(clause.Condition, into, topLevel);
                        Block(clause.Body, into, topLevel);
                    }
                    if (ifStatement.Else is { } elseBlock)
                        Block(elseBlock, into, topLevel);
                    break;
                case NumericForStatement numericFor:
                    Expression(numericFor.Start, into, topLevel);
                    Expression(numericFor.Limit, into, topLevel);
                    if (numericFor.Step is { } step)
                        Expression(step, into, topLevel);
                    Block(numericFor.Body, into, topLevel);
                    break;
                case GenericForStatement genericFor:
                    foreach (var iterator in genericFor.Iterators)
                        Expression(iterator, into, topLevel);
                    Block(genericFor.Body, into, topLevel);
                    break;
                case ReturnStatement returnStatement:
                    foreach (var value in returnStatement.Values)
                        Expression(value, into, topLevel);
                    break;
                default:
                    break;
            }
        }

        private void FunctionStatement(FunctionStatement statement, List<Entry> into, bool topLevel)
        {
            var path = statement.NamePath;
            var kind = statement.IsMethod ? LuaOutlineKind.Method : LuaOutlineKind.Function;
            if (topLevel && path.Count == 2 && _classes.TryGetValue(path[0], out var owner))
            {
                AddMember(owner, Function(path[1], kind, statement.Line, statement.Function, statement.IsMethod));
                return;
            }
            string name =
                path.Count == 1
                    ? path[0]
                    : string.Join('.', path.GetRange(0, path.Count - 1)) + (statement.IsMethod ? ":" : ".") + path[^1];
            into.Add(Function(name, kind, statement.Line, statement.Function, statement.IsMethod));
        }

        private void AssignedFunction(string name, int line, FunctionExpression function, List<Entry> into, bool topLevel)
        {
            int dot = name.IndexOf('.', StringComparison.Ordinal);
            if (
                topLevel
                && dot > 0
                && name.IndexOf('.', dot + 1) < 0
                && _classes.TryGetValue(name[..dot], out var owner)
            )
            {
                AddMember(owner, Function(name[(dot + 1)..], LuaOutlineKind.Function, line, function, skipSelf: false));
                return;
            }
            into.Add(Function(name, LuaOutlineKind.Function, line, function, skipSelf: false));
        }

        private static void AddMember(Entry owner, Entry member)
        {
            owner.Children.Add(member);
            owner.EndLine = Math.Max(owner.EndLine, member.EndLine);
        }

        private Entry Function(string name, LuaOutlineKind kind, int line, FunctionExpression function, bool skipSelf)
        {
            IEnumerable<string> parameters = skipSelf ? function.Parameters.Skip(1) : function.Parameters;
            if (function.IsVararg)
                parameters = parameters.Append("...");
            var entry = new Entry(name, "(" + string.Join(", ", parameters) + ")", kind, line, function.EndLine);
            Block(function.Body, entry.Children, topLevel: false);
            return entry;
        }

        private Entry? Callback(CallStatement statement)
        {
            string? callee;
            List<LuaExpression> arguments;
            if (statement.Call is MethodCallExpression method)
            {
                callee = Dotted(method.Receiver) is { } receiver ? receiver + ":" + method.Method : null;
                arguments = method.Arguments;
            }
            else
            {
                var call = (CallExpression)statement.Call;
                callee = Dotted(call.Callee);
                arguments = call.Arguments;
            }
            if (callee is null || PrefabCalls.Contains(callee) || !arguments.Exists(a => a is FunctionExpression))
                return null;
            string? first = arguments.OfType<StringExpression>().FirstOrDefault()?.Value;
            var entry = new Entry(
                callee + "(" + (first is null ? "" : "\"" + first + "\"") + ")",
                null,
                LuaOutlineKind.Callback,
                statement.Line,
                statement.EndLine
            );
            foreach (var argument in arguments)
                Expression(argument, entry.Children, topLevel: false);
            return entry;
        }

        private void Expression(LuaExpression expression, List<Entry> into, bool topLevel)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                return;
            switch (expression)
            {
                case FunctionExpression function:
                    Block(function.Body, into, topLevel: false);
                    break;
                case CallExpression call:
                    if (
                        topLevel
                        && Dotted(call.Callee) is { } callee
                        && PrefabCalls.Contains(callee)
                        && call.Arguments is [StringExpression prefabName, ..]
                    )
                    {
                        var prefab = new Entry(
                            callee + "(\"" + prefabName.Value + "\")",
                            null,
                            LuaOutlineKind.Prefab,
                            call.Line,
                            call.EndLine
                        );
                        into.Add(prefab);
                        foreach (var argument in call.Arguments)
                            Expression(argument, prefab.Children, topLevel: false);
                        break;
                    }
                    Expression(call.Callee, into, topLevel);
                    foreach (var argument in call.Arguments)
                        Expression(argument, into, topLevel);
                    break;
                case MethodCallExpression method:
                    Expression(method.Receiver, into, topLevel);
                    foreach (var argument in method.Arguments)
                        Expression(argument, into, topLevel);
                    break;
                case TableExpression table:
                    foreach (var field in table.Fields)
                    {
                        if (field.Key is { } key)
                            Expression(key, into, topLevel);
                        Expression(field.Value, into, topLevel);
                    }
                    break;
                case BinaryExpression binary:
                    Expression(binary.Left, into, topLevel);
                    Expression(binary.Right, into, topLevel);
                    break;
                case UnaryExpression unary:
                    Expression(unary.Operand, into, topLevel);
                    break;
                case ParenExpression paren:
                    Expression(paren.Inner, into, topLevel);
                    break;
                case MemberExpression member:
                    Expression(member.Target, into, topLevel);
                    break;
                case IndexExpression index:
                    Expression(index.Target, into, topLevel);
                    Expression(index.Key, into, topLevel);
                    break;
                default:
                    break;
            }
        }

        private static (string Name, CallExpression Call)? DeclaredClass(LuaStatement statement)
        {
            switch (statement)
            {
                case LocalStatement local:
                    for (int i = 0; i < local.Names.Count && i < local.Values.Count; i++)
                    {
                        if (ClassCall(local.Values[i]) is { } call)
                            return (local.Names[i], call);
                    }
                    return null;
                case AssignStatement assign:
                    for (int i = 0; i < assign.Targets.Count && i < assign.Values.Count; i++)
                    {
                        if (assign.Targets[i] is NameExpression target && ClassCall(assign.Values[i]) is { } call)
                            return (target.Name, call);
                    }
                    return null;
                default:
                    return null;
            }
        }

        private static CallExpression? ClassCall(LuaExpression value) =>
            value is CallExpression { Callee: NameExpression { Name: "Class" } } call ? call : null;

        // "a.b.c" for a chain of names; a member chain is a left-deep tree as long as the file allows, so no recursion.
        private static string? Dotted(LuaExpression expression)
        {
            var parts = new List<string>();
            var current = expression;
            while (current is MemberExpression member)
            {
                parts.Add(member.Name);
                current = member.Target;
            }
            if (current is not NameExpression root)
                return null;
            parts.Add(root.Name);
            parts.Reverse();
            return string.Join('.', parts);
        }
    }
}
