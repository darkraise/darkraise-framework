using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Darkraise.Data.Query;

/// <summary>
/// Prints a query's subexpression for a message. Unlike <see cref="Expression.ToString()"/> it never prints a value
/// unless asked to: a constant is its type name, a captured variable its member name (R12, gate 9).
/// </summary>
[Experimental("DRDATA001")]
internal static class QueryPrinter
{
    /// <summary>The text of <paramref name="node"/>.</summary>
    /// <param name="node">A live query tree's node, or a shape's.</param>
    /// <param name="sensitive">Whether a constant's value may be printed (sensitive data logging).</param>
    /// <returns>The text, C#-like.</returns>
    public static string Print(Expression node, bool sensitive)
    {
        ArgumentNullException.ThrowIfNull(node);
        var text = new StringBuilder();
        Write(text, node, sensitive);
        return text.ToString();
    }

    /// <summary>A type's name as C# writes it, without its namespace: <c>IComparer&lt;String&gt;</c>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The name.</returns>
    public static string TypeName(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsGenericType)
            return type.Name;
        string name = type.Name;
        int tick = name.IndexOf('`', StringComparison.Ordinal);
        return (tick < 0 ? name : name[..tick]) + "<" + string.Join(", ", type.GetGenericArguments().Select(TypeName)) + ">";
    }

    private static void Write(StringBuilder text, Expression node, bool sensitive)
    {
        switch (node)
        {
            case ConstantExpression constant:
                text.Append(sensitive ? Value(constant.Value) : "<" + TypeName(constant.Type) + ">");
                break;
            case ValuePosition or SlotExpression or QueryRootExpression:
                WriteExtension(text, node, sensitive);
                break;
            case ParameterExpression parameter:
                text.Append(parameter.Name ?? "_");
                break;
            case LambdaExpression lambda:
                WriteLambda(text, lambda, sensitive);
                break;
            case MemberExpression member:
                WriteMember(text, member, sensitive);
                break;
            case UnaryExpression unary:
                WriteUnary(text, unary, sensitive);
                break;
            case BinaryExpression binary:
                WriteBinary(text, binary, sensitive);
                break;
            case MethodCallExpression call:
                WriteCall(text, call, sensitive);
                break;
            case ConditionalExpression conditional:
                WriteOperand(text, conditional.Test, sensitive);
                text.Append(" ? ");
                WriteOperand(text, conditional.IfTrue, sensitive);
                text.Append(" : ");
                WriteOperand(text, conditional.IfFalse, sensitive);
                break;
            case NewExpression creation:
                WriteNew(text, creation, sensitive);
                break;
            case MemberInitExpression init:
                WriteNew(text, init.NewExpression, sensitive);
                text.Append(" { ");
                for (int i = 0; i < init.Bindings.Count; i++)
                {
                    text.Append(i == 0 ? "" : ", ").Append(init.Bindings[i].Member.Name).Append(" = ");
                    if (init.Bindings[i] is MemberAssignment assignment)
                        Write(text, assignment.Expression, sensitive);
                    else
                        text.Append('…');
                }
                text.Append(" }");
                break;
            case NewArrayExpression array when array.NodeType == ExpressionType.NewArrayInit:
                text.Append("new[] { ");
                WriteList(text, array.Expressions, sensitive);
                text.Append(" }");
                break;
            case NewArrayExpression array:
                text.Append("new ").Append(TypeName(array.Type.GetElementType()!)).Append('[');
                WriteList(text, array.Expressions, sensitive);
                text.Append(']');
                break;
            case TypeBinaryExpression test:
                WriteOperand(text, test.Expression, sensitive);
                text.Append(" is ").Append(TypeName(test.TypeOperand));
                break;
            case InvocationExpression invocation:
                WriteOperand(text, invocation.Expression, sensitive);
                text.Append('(');
                WriteList(text, invocation.Arguments, sensitive);
                text.Append(')');
                break;
            default:
                // Never the node's own ToString, which prints values.
                text.Append(node.NodeType.ToString());
                break;
        }
    }

    private static void WriteExtension(StringBuilder text, Expression node, bool sensitive)
    {
        switch (node)
        {
            case ValuePosition position:
                text.Append('<').Append(TypeName(position.Type)).Append('>');
                break;
            case SlotExpression slot:
                Write(text, slot.Template, sensitive);
                break;
            default:
                text.Append(((QueryRootExpression)node).EntityType.Name);
                break;
        }
    }

    private static void WriteLambda(StringBuilder text, LambdaExpression lambda, bool sensitive)
    {
        if (lambda.Parameters.Count == 1)
        {
            text.Append(lambda.Parameters[0].Name ?? "_");
        }
        else
        {
            text.Append('(');
            WriteList(text, lambda.Parameters, sensitive);
            text.Append(')');
        }
        text.Append(" => ");
        Write(text, lambda.Body, sensitive);
    }

    // A captured variable is a field of a closure constant: its name stands for it.
    private static void WriteMember(StringBuilder text, MemberExpression member, bool sensitive)
    {
        switch (member.Expression)
        {
            case null:
                text.Append(TypeName(member.Member.DeclaringType!));
                break;
            case ConstantExpression or ValuePosition:
                text.Append(member.Member.Name);
                return;
            default:
                WriteOperand(text, member.Expression, sensitive);
                break;
        }
        text.Append('.').Append(member.Member.Name);
    }

    private static void WriteUnary(StringBuilder text, UnaryExpression unary, bool sensitive)
    {
        switch (unary.NodeType)
        {
            case ExpressionType.Quote:
                Write(text, unary.Operand, sensitive);
                return;
            case ExpressionType.Convert or ExpressionType.ConvertChecked:
                text.Append('(').Append(TypeName(unary.Type)).Append(')');
                break;
            case ExpressionType.Not:
                text.Append(unary.Type == typeof(bool) || unary.Type == typeof(bool?) ? "!" : "~");
                break;
            case ExpressionType.Negate or ExpressionType.NegateChecked:
                text.Append('-');
                break;
            case ExpressionType.UnaryPlus:
                text.Append('+');
                break;
            case ExpressionType.TypeAs:
                WriteOperand(text, unary.Operand, sensitive);
                text.Append(" as ").Append(TypeName(unary.Type));
                return;
            case ExpressionType.ArrayLength:
                WriteOperand(text, unary.Operand, sensitive);
                text.Append(".Length");
                return;
            default:
                text.Append(unary.NodeType.ToString()).Append('(');
                Write(text, unary.Operand, sensitive);
                text.Append(')');
                return;
        }
        WriteOperand(text, unary.Operand, sensitive);
    }

    private static void WriteBinary(StringBuilder text, BinaryExpression binary, bool sensitive)
    {
        if (binary.NodeType == ExpressionType.ArrayIndex)
        {
            WriteOperand(text, binary.Left, sensitive);
            text.Append('[');
            Write(text, binary.Right, sensitive);
            text.Append(']');
            return;
        }
        WriteOperand(text, binary.Left, sensitive);
        text.Append(' ').Append(Symbol(binary.NodeType)).Append(' ');
        WriteOperand(text, binary.Right, sensitive);
    }

    // An extension method is written as called: on its first argument.
    private static void WriteCall(StringBuilder text, MethodCallExpression call, bool sensitive)
    {
        // C# 14 binds array.Contains(x) through an implicit span conversion the source never shows.
        if (ParameterEvaluator.SpanOperand(call) is { } array)
        {
            Write(text, array, sensitive);
            return;
        }
        int first = 0;
        if (call.Object is not null)
        {
            WriteOperand(text, call.Object, sensitive);
        }
        else if (call.Arguments.Count > 0 && call.Method.IsDefined(typeof(ExtensionAttribute), inherit: false))
        {
            WriteOperand(text, call.Arguments[0], sensitive);
            first = 1;
        }
        else
        {
            text.Append(TypeName(call.Method.DeclaringType!));
        }
        text.Append('.').Append(call.Method.Name).Append('(');
        for (int i = first; i < call.Arguments.Count; i++)
        {
            text.Append(i == first ? "" : ", ");
            Write(text, call.Arguments[i], sensitive);
        }
        text.Append(')');
    }

    private static void WriteNew(StringBuilder text, NewExpression creation, bool sensitive)
    {
        if (creation.Members is { } members && creation.Type.Name.Contains("AnonymousType", StringComparison.Ordinal))
        {
            text.Append("new { ");
            for (int i = 0; i < members.Count; i++)
            {
                text.Append(i == 0 ? "" : ", ").Append(members[i].Name).Append(" = ");
                Write(text, creation.Arguments[i], sensitive);
            }
            text.Append(" }");
            return;
        }
        text.Append("new ").Append(TypeName(creation.Type)).Append('(');
        WriteList(text, creation.Arguments, sensitive);
        text.Append(')');
    }

    // An operator, conditional or cast operand is parenthesised, so the text reads as the tree is built.
    private static void WriteOperand(StringBuilder text, Expression node, bool sensitive)
    {
        bool wrap =
            node is ConditionalExpression
            || node is BinaryExpression { NodeType: not ExpressionType.ArrayIndex }
            || node
                is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs };
        if (wrap)
            text.Append('(');
        Write(text, node, sensitive);
        if (wrap)
            text.Append(')');
    }

    private static void WriteList<T>(StringBuilder text, IReadOnlyList<T> nodes, bool sensitive)
        where T : Expression
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            text.Append(i == 0 ? "" : ", ");
            Write(text, nodes[i], sensitive);
        }
    }

    private static string Value(object? value) =>
        value switch
        {
            null => "null",
            string text => "\"" + text + "\"",
            char c => "'" + c + "'",
            bool flag => flag ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

    private static string Symbol(ExpressionType type) =>
        type switch
        {
            ExpressionType.Equal => "==",
            ExpressionType.NotEqual => "!=",
            ExpressionType.LessThan => "<",
            ExpressionType.LessThanOrEqual => "<=",
            ExpressionType.GreaterThan => ">",
            ExpressionType.GreaterThanOrEqual => ">=",
            ExpressionType.AndAlso => "&&",
            ExpressionType.OrElse => "||",
            ExpressionType.And => "&",
            ExpressionType.Or => "|",
            ExpressionType.ExclusiveOr => "^",
            ExpressionType.Add or ExpressionType.AddChecked => "+",
            ExpressionType.Subtract or ExpressionType.SubtractChecked => "-",
            ExpressionType.Multiply or ExpressionType.MultiplyChecked => "*",
            ExpressionType.Divide => "/",
            ExpressionType.Modulo => "%",
            ExpressionType.Coalesce => "??",
            ExpressionType.LeftShift => "<<",
            ExpressionType.RightShift => ">>",
            _ => type.ToString(),
        };
}
