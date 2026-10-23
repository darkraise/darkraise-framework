namespace Darkraise.Games.DontStarve.Lua;

using System.Runtime.CompilerServices;

/// <summary>
/// Reference checks for a mod's Lua files: a literal string in <c>PrefabFiles = { ... }</c> must name a prefab module
/// (<c>prefabModuleExists</c> gets "prefabs/&lt;name&gt;"), and the literal path of every
/// <c>Asset("TYPE", "path")</c> must exist (<c>assetExists</c> gets the path with '/' separators; null
/// skips the asset check). Paths that are not literals are never checked.
/// </summary>
public static class DstModChecks
{
    public static IReadOnlyList<LuaProblem> CheckReferences(
        LuaParsedText parsed,
        bool checkPrefabFiles,
        Func<string, bool> prefabModuleExists,
        Func<string, bool>? assetExists
    )
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(prefabModuleExists);
        var walker = new Walker(parsed.Lines, checkPrefabFiles, prefabModuleExists, assetExists);
        walker.Block(parsed.Chunk.Body);
        return walker.Problems;
    }

    private sealed class Walker(
        string[] lines,
        bool checkPrefabFiles,
        Func<string, bool> prefabModuleExists,
        Func<string, bool>? assetExists
    )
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
                            checkPrefabFiles
                            && assign.Targets[i] is NameExpression { Name: "PrefabFiles" }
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
                    if (
                        call.Callee is NameExpression { Name: "Asset" }
                        && call.Arguments.Count >= 2
                        && call.Arguments[1] is StringExpression { Value.Length: > 0 } path
                    )
                        CheckAsset(path);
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

        private void CheckAsset(StringExpression path)
        {
            if (assetExists is null)
                return;
            string relative = path.Value.Replace('\\', '/');
            if (!assetExists(relative))
                Problems.Add(
                    LuaProblems.On(
                        path,
                        lines,
                        LuaProblemSeverity.Warning,
                        "No asset file " + relative + " in this mod or the game."
                    )
                );
        }
    }
}
