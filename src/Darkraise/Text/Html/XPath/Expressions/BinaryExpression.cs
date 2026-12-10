using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Identifies the binary operator used in a <see cref="BinaryExpression"/>.
/// </summary>
internal enum BinaryOperator
{
    // ---- Arithmetic ----

    /// <summary>Addition: <c>a + b</c>.</summary>
    Add,

    /// <summary>Subtraction: <c>a - b</c>.</summary>
    Subtract,

    /// <summary>Multiplication: <c>a * b</c>.</summary>
    Multiply,

    /// <summary>Division: <c>a div b</c>.</summary>
    Divide,

    /// <summary>Modulo (remainder): <c>a mod b</c>.</summary>
    Modulo,

    // ---- Equality / Relational ----

    /// <summary>Equality: <c>a = b</c>.</summary>
    Equal,

    /// <summary>Inequality: <c>a != b</c>.</summary>
    NotEqual,

    /// <summary>Less than: <c>a &lt; b</c>.</summary>
    LessThan,

    /// <summary>Less than or equal: <c>a &lt;= b</c>.</summary>
    LessThanOrEqual,

    /// <summary>Greater than: <c>a &gt; b</c>.</summary>
    GreaterThan,

    /// <summary>Greater than or equal: <c>a &gt;= b</c>.</summary>
    GreaterThanOrEqual,

    // ---- Logical ----

    /// <summary>Logical conjunction: <c>a and b</c>.</summary>
    And,

    /// <summary>Logical disjunction: <c>a or b</c>.</summary>
    Or,
}

/// <summary>
/// Represents an XPath binary expression combining two operands with an operator.
/// </summary>
/// <remarks>
/// Covers arithmetic operators (<c>+</c>, <c>-</c>, <c>*</c>, <c>div</c>, <c>mod</c>),
/// comparison operators (<c>=</c>, <c>!=</c>, <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c>),
/// and boolean operators (<c>and</c>, <c>or</c>).
/// </remarks>
/// <param name="left">The left-hand operand.</param>
/// <param name="operator">The binary operator to apply.</param>
/// <param name="right">The right-hand operand.</param>
internal sealed class BinaryExpression(XPathExpression left, BinaryOperator @operator, XPathExpression right) : XPathExpression
{
    /// <summary>Gets the left-hand operand.</summary>
    internal XPathExpression Left { get; } = left;

    /// <summary>Gets the binary operator.</summary>
    internal BinaryOperator Operator { get; } = @operator;

    /// <summary>Gets the right-hand operand.</summary>
    internal XPathExpression Right { get; } = right;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// <list type="bullet">
    ///   <item><description>A <see cref="double"/> for arithmetic operators.</description></item>
    ///   <item><description>A <see cref="bool"/> for comparison and logical operators.</description></item>
    /// </list>
    /// </returns>
    internal override object Evaluate(XPathEvaluationContext context)
    {
        // Short-circuit evaluation for logical operators.
        if (Operator is BinaryOperator.And)
        {
            return XPathConvert.ToBoolean(Left.Evaluate(context)) && XPathConvert.ToBoolean(Right.Evaluate(context));
        }

        if (Operator is BinaryOperator.Or)
        {
            return XPathConvert.ToBoolean(Left.Evaluate(context)) || XPathConvert.ToBoolean(Right.Evaluate(context));
        }

        var leftValue = Left.Evaluate(context);
        var rightValue = Right.Evaluate(context);

        return Operator switch
        {
            BinaryOperator.Add => XPathConvert.ToNumber(leftValue) + XPathConvert.ToNumber(rightValue),
            BinaryOperator.Subtract => XPathConvert.ToNumber(leftValue) - XPathConvert.ToNumber(rightValue),
            BinaryOperator.Multiply => XPathConvert.ToNumber(leftValue) * XPathConvert.ToNumber(rightValue),
            BinaryOperator.Divide => XPathConvert.ToNumber(leftValue) / XPathConvert.ToNumber(rightValue),
            BinaryOperator.Modulo => XPathConvert.ToNumber(leftValue) % XPathConvert.ToNumber(rightValue),
            BinaryOperator.Equal => AreEqual(leftValue, rightValue),
            BinaryOperator.NotEqual => AreNotEqual(leftValue, rightValue),
            BinaryOperator.LessThan => XPathConvert.ToNumber(leftValue) < XPathConvert.ToNumber(rightValue),
            BinaryOperator.LessThanOrEqual => XPathConvert.ToNumber(leftValue) <= XPathConvert.ToNumber(rightValue),
            BinaryOperator.GreaterThan => XPathConvert.ToNumber(leftValue) > XPathConvert.ToNumber(rightValue),
            BinaryOperator.GreaterThanOrEqual => XPathConvert.ToNumber(leftValue) >= XPathConvert.ToNumber(rightValue),
            _ => throw new XPathException($"Unsupported binary operator: {Operator}"),
        };
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    // With a node-set operand and a string, number or node-set on the other side, != is existential like =: some
    // node's string value differs, so both are false for an empty node-set. A boolean on either side is compared
    // with the other operand's boolean value instead (XPath 1.0 section 3.4), so an empty node-set equals false().
    private static bool AreNotEqual(object left, object right)
    {
        if (left is bool || right is bool)
        {
            return XPathConvert.ToBoolean(left) != XPathConvert.ToBoolean(right);
        }

        if (left is IReadOnlyList<HtmlNode> leftNodes && right is IReadOnlyList<HtmlNode> rightNodes)
        {
            return leftNodes.Any(l =>
                rightNodes.Any(r =>
                    !string.Equals(XPathConvert.NodeToString(l), XPathConvert.NodeToString(r), StringComparison.Ordinal)
                )
            );
        }

        if (left is IReadOnlyList<HtmlNode> lns)
        {
            return lns.Any(n => !AreEqual(XPathConvert.NodeToString(n), right));
        }

        if (right is IReadOnlyList<HtmlNode> rns)
        {
            return rns.Any(n => !AreEqual(left, XPathConvert.NodeToString(n)));
        }

        return !AreEqual(left, right);
    }

    private static bool AreEqual(object left, object right)
    {
        if (left is bool || right is bool)
        {
            return XPathConvert.ToBoolean(left) == XPathConvert.ToBoolean(right);
        }

        // Node-set comparisons: true when any combination of string values are equal.
        if (left is IReadOnlyList<HtmlNode> leftNodes && right is IReadOnlyList<HtmlNode> rightNodes)
        {
            return leftNodes.Any(l =>
                rightNodes.Any(r =>
                    string.Equals(XPathConvert.NodeToString(l), XPathConvert.NodeToString(r), StringComparison.Ordinal)
                )
            );
        }

        if (left is IReadOnlyList<HtmlNode> lns)
        {
            return lns.Any(n => AreEqual(XPathConvert.NodeToString(n), right));
        }

        if (right is IReadOnlyList<HtmlNode> rns)
        {
            return rns.Any(n => AreEqual(left, XPathConvert.NodeToString(n)));
        }

        // Numeric comparisons.
        if (left is double ld)
        {
            return ld == XPathConvert.ToNumber(right);
        }

        if (right is double rd)
        {
            return XPathConvert.ToNumber(left) == rd;
        }

        // String comparison.
        return string.Equals(XPathConvert.ToString(left), XPathConvert.ToString(right), StringComparison.Ordinal);
    }

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString()
    {
        var op = Operator switch
        {
            BinaryOperator.Add => "+",
            BinaryOperator.Subtract => "-",
            BinaryOperator.Multiply => "*",
            BinaryOperator.Divide => "div",
            BinaryOperator.Modulo => "mod",
            BinaryOperator.Equal => "=",
            BinaryOperator.NotEqual => "!=",
            BinaryOperator.LessThan => "<",
            BinaryOperator.LessThanOrEqual => "<=",
            BinaryOperator.GreaterThan => ">",
            BinaryOperator.GreaterThanOrEqual => ">=",
            BinaryOperator.And => "and",
            BinaryOperator.Or => "or",
            _ => Operator.ToString(),
        };

        return $"({Left} {op} {Right})";
    }
}
