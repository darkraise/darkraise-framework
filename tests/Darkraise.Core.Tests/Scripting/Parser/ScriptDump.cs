using System.Globalization;
using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Tests.Scripting.Parser;

// A compact S-expression of a syntax tree, so tests state a parse in one line.
internal static class ScriptDump
{
    public static ScriptProgram Program(string source, ScriptLimits? limits = null)
    {
        ParseResult result = ScriptParser.Parse(source, limits);
        Assert.True(result.Error is null, $"{source}\n{result.Error}");
        return result.Program!;
    }

    public static string Parse(string source) => Dump(Program(source));

    public static ScriptError Error(string source, ScriptLimits? limits = null)
    {
        ParseResult result = ScriptParser.Parse(source, limits);
        Assert.True(result.Error is not null, $"no error for: {source}\n{(result.Program is null ? "" : Dump(result.Program))}");
        return result.Error!;
    }

    public static string Dump(ScriptProgram program) => string.Join("; ", program.Body.Select(s => Dump(s)));

    public static string Dump(Node? node)
    {
        var text = new StringBuilder();
        Write(text, node);
        return text.ToString();
    }

    private static void List(StringBuilder text, string head, IEnumerable<Node?> items)
    {
        text.Append('(').Append(head);
        foreach (Node? item in items)
        {
            text.Append(' ');
            Write(text, item);
        }
        text.Append(')');
    }

    private static void Write(StringBuilder text, Node? node)
    {
        switch (node)
        {
            case null:
                text.Append('_');
                break;
            case Identifier identifier:
                text.Append(identifier.Name);
                break;
            case NumberLiteral number:
                text.Append(number.Value.ToString("R", CultureInfo.InvariantCulture));
                break;
            case StringLiteral literal:
                text.Append('"')
                    .Append(literal.Value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r"))
                    .Append('"');
                break;
            case BooleanLiteral boolean:
                text.Append(boolean.Value ? "true" : "false");
                break;
            case NullLiteral:
                text.Append("null");
                break;
            case RegExpLiteral regExp:
                text.Append('/').Append(regExp.Pattern).Append('/').Append(regExp.Flags);
                break;
            case ThisExpression:
                text.Append("this");
                break;
            case SuperExpression:
                text.Append("super");
                break;
            case NewTargetExpression:
                text.Append("new.target");
                break;
            case TemplateObjectExpression texts:
                text.Append("(texts ").AppendJoin(' ', texts.Raw.Select(raw => $"\"{raw}\"")).Append(')');
                break;
            case TemplateLiteral template:
            {
                text.Append("(template");
                for (int i = 0; i < template.Quasis.Count; i++)
                {
                    text.Append(" \"").Append(template.Quasis[i].Replace("\n", "\\n")).Append('"');
                    if (i < template.Expressions.Count)
                    {
                        text.Append(' ');
                        Write(text, template.Expressions[i]);
                    }
                }
                text.Append(')');
                break;
            }
            case ArrayExpression array:
                List(text, "array", array.Elements);
                break;
            case ObjectExpression obj:
                List(text, "object", obj.Properties);
                break;
            case Property property:
            {
                string head = property.Kind switch
                {
                    PropertyKind.Get => "get",
                    PropertyKind.Set => "set",
                    _ => property.Shorthand ? "shorthand"
                    : property.Method ? "method"
                    : "init",
                };
                text.Append('(').Append(head).Append(' ');
                WriteKey(text, property.Key, property.Computed);
                text.Append(' ');
                Write(text, property.Value);
                text.Append(')');
                break;
            }
            case SpreadElement spread:
                List(text, "...", [spread.Argument]);
                break;
            case FunctionExpression function:
                Write(text, function.Function);
                break;
            case FunctionNode function:
            {
                text.Append('(');
                if (function.IsAsync)
                    text.Append("async ");
                text.Append(
                    function.IsArrow ? "arrow"
                    : function.IsGenerator ? "function*"
                    : "function"
                );
                if (function.Name is not null)
                    text.Append(' ').Append(function.Name.Name);
                text.Append(" (");
                IEnumerable<Node?> parameters = function.Parameters;
                if (function.Rest is not null)
                    parameters = parameters.Append(new SpreadElement(function.Rest));
                text.AppendJoin(' ', parameters.Select(Dump));
                text.Append(") ");
                Write(text, (Node?)function.Body ?? function.ExpressionBody);
                text.Append(')');
                break;
            }
            case ClassExpression classExpression:
                Write(text, classExpression.Class);
                break;
            case ClassNode classNode:
            {
                text.Append("(class");
                if (classNode.Name is not null)
                    text.Append(' ').Append(classNode.Name.Name);
                if (classNode.SuperClass is not null)
                {
                    text.Append(" (extends ");
                    Write(text, classNode.SuperClass);
                    text.Append(')');
                }
                foreach (ClassMember member in classNode.Members)
                {
                    text.Append(" (");
                    if (member.IsStatic)
                        text.Append("static ");
                    text.Append(
                        member switch
                        {
                            ClassMethod { Kind: MethodKind.Getter } => "get",
                            ClassMethod { Kind: MethodKind.Setter } => "set",
                            ClassMethod { Kind: MethodKind.Constructor } => "constructor",
                            ClassField => "field",
                            StaticBlock => "block",
                            _ => "method",
                        }
                    );
                    if (member.Key is not null)
                    {
                        text.Append(' ');
                        WriteKey(text, member.Key, member.Computed);
                    }
                    Node? value = member switch
                    {
                        ClassMethod method => method.Function,
                        ClassField field => field.Value,
                        _ => ((StaticBlock)member).Function,
                    };
                    if (value is not null)
                    {
                        text.Append(' ');
                        Write(text, value);
                    }
                    text.Append(')');
                }
                text.Append(')');
                break;
            }
            case UnaryExpression unary:
                List(
                    text,
                    unary.Operator switch
                    {
                        UnaryOperator.Minus => "-u",
                        UnaryOperator.Plus => "+u",
                        UnaryOperator.Not => "!",
                        UnaryOperator.BitwiseNot => "~",
                        UnaryOperator.Typeof => "typeof",
                        UnaryOperator.Void => "void",
                        _ => "delete",
                    },
                    [unary.Argument]
                );
                break;
            case UpdateExpression update:
                List(text, (update.Prefix ? "pre" : "post") + (update.Increment ? "++" : "--"), [update.Argument]);
                break;
            case BinaryExpression binary:
                List(text, BinaryText(binary.Operator), [binary.Left, binary.Right]);
                break;
            case LogicalExpression logical:
                List(text, LogicalText(logical.Operator), [logical.Left, logical.Right]);
                break;
            case AssignmentExpression assignment:
                List(
                    text,
                    assignment.Operator is { } op ? BinaryText(op) + "="
                        : assignment.Logical is { } assigned ? LogicalText(assigned) + "="
                        : "=",
                    [assignment.Target, assignment.Value]
                );
                break;
            case ConditionalExpression conditional:
                List(text, "?", [conditional.Test, conditional.Consequent, conditional.Alternate]);
                break;
            case CallExpression call:
                List(text, call.Optional ? "call?." : "call", [call.Callee, .. call.Arguments]);
                break;
            case NewExpression newExpression:
                List(text, "new", [newExpression.Callee, .. newExpression.Arguments]);
                break;
            case MemberExpression member:
                if (member.Computed)
                    List(text, member.Optional ? "?.[]" : "[]", [member.Object, member.Property]);
                else
                {
                    text.Append(member.Optional ? "(?. " : "(. ");
                    Write(text, member.Object);
                    text.Append(' ').Append(member.Name).Append(')');
                }
                break;
            case ChainExpression chain:
                List(text, "chain", [chain.Expression]);
                break;
            case SequenceExpression sequence:
                List(text, ",", sequence.Expressions);
                break;
            case YieldExpression yieldExpression:
                List(text, yieldExpression.Delegates ? "yield*" : "yield", [yieldExpression.Argument]);
                break;
            case AwaitExpression awaitExpression:
                List(text, "await", [awaitExpression.Argument]);
                break;
            case ArrayPattern arrayPattern:
                List(
                    text,
                    "array-pattern",
                    arrayPattern.Rest is null
                        ? arrayPattern.Elements
                        : [.. arrayPattern.Elements, new SpreadElement(arrayPattern.Rest)]
                );
                break;
            case ObjectPattern objectPattern:
                List(
                    text,
                    "object-pattern",
                    objectPattern.Rest is null
                        ? objectPattern.Properties
                        : [.. objectPattern.Properties, new SpreadElement(objectPattern.Rest)]
                );
                break;
            case PatternProperty patternProperty:
                text.Append("(prop ");
                WriteKey(text, patternProperty.Key, patternProperty.Computed);
                text.Append(' ');
                Write(text, patternProperty.Value);
                text.Append(')');
                break;
            case AssignmentPattern assignmentPattern:
                List(text, "default", [assignmentPattern.Target, assignmentPattern.Default]);
                break;

            case ExpressionStatement statement:
                Write(text, statement.Expression);
                break;
            case VariableDeclaration declaration:
                text.Append('(').Append(declaration.Kind.ToString().ToLowerInvariant());
                foreach (VariableDeclarator declarator in declaration.Declarations)
                {
                    text.Append(" (");
                    Write(text, declarator.Target);
                    if (declarator.Init is not null)
                    {
                        text.Append(' ');
                        Write(text, declarator.Init);
                    }
                    text.Append(')');
                }
                text.Append(')');
                break;
            case FunctionDeclaration declaration:
                Write(text, declaration.Function);
                break;
            case ClassDeclaration declaration:
                Write(text, declaration.Class);
                break;
            case BlockStatement block:
                List(text, "block", block.Body);
                break;
            case EmptyStatement:
                text.Append("(empty)");
                break;
            case DebuggerStatement:
                text.Append("(debugger)");
                break;
            case IfStatement ifStatement:
                List(text, "if", [ifStatement.Test, ifStatement.Consequent, ifStatement.Alternate]);
                break;
            case ForStatement forStatement:
                List(text, "for", [forStatement.Init, forStatement.Test, forStatement.Update, forStatement.Body]);
                break;
            case ForInOfStatement forInOf:
                List(
                    text,
                    forInOf.IsAwait ? "for-await-of"
                        : forInOf.IsOf ? "for-of"
                        : "for-in",
                    [forInOf.Left, forInOf.Right, forInOf.Body]
                );
                break;
            case WhileStatement whileStatement:
                List(text, "while", [whileStatement.Test, whileStatement.Body]);
                break;
            case DoWhileStatement doWhile:
                List(text, "do", [doWhile.Body, doWhile.Test]);
                break;
            case ReturnStatement returnStatement:
                List(text, "return", returnStatement.Argument is null ? [] : [returnStatement.Argument]);
                break;
            case BreakStatement breakStatement:
                text.Append(breakStatement.Label is null ? "(break)" : $"(break {breakStatement.Label})");
                break;
            case ContinueStatement continueStatement:
                text.Append(continueStatement.Label is null ? "(continue)" : $"(continue {continueStatement.Label})");
                break;
            case ThrowStatement throwStatement:
                List(text, "throw", [throwStatement.Argument]);
                break;
            case TryStatement tryStatement:
                text.Append("(try ");
                Write(text, tryStatement.Block);
                if (tryStatement.Handler is { } handler)
                {
                    text.Append(" (catch ");
                    Write(text, handler.Parameter);
                    text.Append(' ');
                    Write(text, handler.Body);
                    text.Append(')');
                }
                if (tryStatement.Finalizer is not null)
                {
                    text.Append(" (finally ");
                    Write(text, tryStatement.Finalizer);
                    text.Append(')');
                }
                text.Append(')');
                break;
            case SwitchStatement switchStatement:
                List(text, "switch", [switchStatement.Discriminant, .. switchStatement.Cases]);
                break;
            case SwitchCase switchCase:
                if (switchCase.Test is null)
                    List(text, "default", switchCase.Consequent);
                else
                    List(text, "case", [switchCase.Test, .. switchCase.Consequent]);
                break;
            case LabeledStatement labeled:
                List(text, "label " + labeled.Label, [labeled.Body]);
                break;
            default:
                text.Append('<').Append(node.GetType().Name).Append('>');
                break;
        }
    }

    private static void WriteKey(StringBuilder text, Expression key, bool computed)
    {
        if (computed)
            text.Append('[');
        Write(text, key);
        if (computed)
            text.Append(']');
    }

    private static string LogicalText(LogicalOperator op) =>
        op switch
        {
            LogicalOperator.And => "&&",
            LogicalOperator.Or => "||",
            _ => "??",
        };

    private static string BinaryText(BinaryOperator op) =>
        op switch
        {
            BinaryOperator.Add => "+",
            BinaryOperator.Subtract => "-",
            BinaryOperator.Multiply => "*",
            BinaryOperator.Divide => "/",
            BinaryOperator.Remainder => "%",
            BinaryOperator.Exponent => "**",
            BinaryOperator.ShiftLeft => "<<",
            BinaryOperator.ShiftRight => ">>",
            BinaryOperator.UnsignedShiftRight => ">>>",
            BinaryOperator.BitwiseAnd => "&",
            BinaryOperator.BitwiseOr => "|",
            BinaryOperator.BitwiseXor => "^",
            BinaryOperator.Equal => "==",
            BinaryOperator.NotEqual => "!=",
            BinaryOperator.StrictEqual => "===",
            BinaryOperator.StrictNotEqual => "!==",
            BinaryOperator.Less => "<",
            BinaryOperator.Greater => ">",
            BinaryOperator.LessEqual => "<=",
            BinaryOperator.GreaterEqual => ">=",
            BinaryOperator.In => "in",
            _ => "instanceof",
        };
}
