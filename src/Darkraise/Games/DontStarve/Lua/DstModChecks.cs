namespace Darkraise.Games.DontStarve.Lua;

using System.Runtime.CompilerServices;

/// <summary>
/// Reference checks for a mod's Lua files: a literal string in <c>PrefabFiles = { ... }</c> must name a prefab module
/// (<c>prefabModuleExists</c> gets "prefabs/&lt;name&gt;"), and the literal path of every
/// <c>Asset("TYPE", "path")</c> must exist (<c>assetExists</c> gets the asset type and the path with '/' separators,
/// and is never called for names the game does not resolve as files; null skips the asset check). Paths that are not
/// literals are never checked. Problems come out in source order.
/// </summary>
public static class DstModChecks
{
    public static IReadOnlyList<LuaProblem> CheckReferences(
        LuaParsedText parsed,
        bool checkPrefabFiles,
        Func<string, bool> prefabModuleExists,
        Func<string, string, bool>? assetExists
    )
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(prefabModuleExists);
        var problems = new List<LuaProblem>();
        if (checkPrefabFiles)
        {
            var walker = new Walker(parsed.Lines, prefabModuleExists);
            walker.Block(parsed.Chunk.Body);
            problems.AddRange(walker.Problems);
        }
        if (assetExists is not null)
        {
            foreach (var asset in DstAssetDeclarations.Collect(parsed).Assets)
            {
                if (
                    asset.Path is not { Length: > 0 } path
                    || DstAssetDeclarations.IsNameOnly(asset.Type, path)
                    || assetExists(asset.Type, path)
                )
                    continue;
                problems.Add(
                    new LuaProblem(
                        asset.Line,
                        asset.StartColumn,
                        asset.EndLine == asset.Line ? asset.EndColumn : parsed.Lines[asset.Line].Length,
                        LuaProblemSeverity.Warning,
                        "No asset file " + path + " in this mod or the game."
                    )
                );
            }
        }
        return problems.OrderBy(p => p.Line).ThenBy(p => p.StartColumn).ToList();
    }

    public static IReadOnlyList<LuaProblem> CheckReferences(
        LuaParsedText parsed,
        bool checkPrefabFiles,
        Func<string, bool> prefabModuleExists,
        Func<string, bool>? assetExists
    )
    {
        Func<string, string, bool>? typed = assetExists is null ? null : (_, path) => assetExists(path);
        return CheckReferences(parsed, checkPrefabFiles, prefabModuleExists, typed);
    }

    private sealed class Walker(string[] lines, Func<string, bool> prefabModuleExists)
    {
        public List<LuaProblem> Problems { get; } = [];

        public void Block(LuaBlock block)
        {
            foreach (var statement in block.Statements)
                Statement(statement);
        }

        private void Statement(LuaStatement statement)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                return;
            switch (statement)
            {
                case LocalStatement local:
                    Expressions(local.Values);
                    break;
                case LocalFunctionStatement localFunction:
                    Block(localFunction.Function.Body);
                    break;
                case FunctionStatement function:
                    Block(function.Function.Body);
                    break;
                case AssignStatement assign:
                    for (int i = 0; i < assign.Targets.Count && i < assign.Values.Count; i++)
                    {
                        if (
                            assign.Targets[i] is NameExpression { Name: "PrefabFiles" }
                            && assign.Values[i] is TableExpression list
                        )
                            CheckPrefabFiles(list);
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

        // The parser bounds nesting, but a member chain or a long concatenation is a left-deep tree as long as the file.
        private void Expression(LuaExpression expression)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                return;
            switch (expression)
            {
                case CallExpression call:
                    Expression(call.Callee);
                    Expressions(call.Arguments);
                    break;
                case MethodCallExpression method:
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

        private void CheckPrefabFiles(TableExpression list)
        {
            foreach (var field in list.Fields)
            {
                if (
                    field.Name is null
                    && field.Key is null
                    && field.Value is StringExpression { Value.Length: > 0 } name
                    && !prefabModuleExists("prefabs/" + name.Value)
                )
                    Problems.Add(
                        LuaProblems.On(
                            name,
                            lines,
                            LuaProblemSeverity.Warning,
                            "No prefab file prefabs/" + name.Value + ".lua in this mod or the game."
                        )
                    );
            }
        }
    }
}
