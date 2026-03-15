namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents the XPath unary negation operator applied to a numeric expression.
/// </summary>
/// <remarks>
/// XPath 1.0 defines a single unary operator: the minus sign (<c>-</c>).
/// The operand is coerced to a number before negation.
/// For example, <c>-position()</c> or <c>-3</c>.
/// </remarks>
/// <param name="operand">The expression whose numeric value is to be negated.</param>
internal sealed class UnaryExpression(XPathExpression operand) : XPathExpression
{
    /// <summary>Gets the operand whose value is negated.</summary>
    internal XPathExpression Operand { get; } = operand;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// A <see cref="double"/> that is the arithmetic negation of the operand's numeric value.
    /// If the operand cannot be converted to a number, the result is <see cref="double.NaN"/>.
    /// </returns>
    internal override object Evaluate(XPathEvaluationContext context)
    {
        var value = Operand.Evaluate(context);
        var number = XPathConvert.ToNumber(value);
        return -number;
    }

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString() => $"-{Operand}";
}
