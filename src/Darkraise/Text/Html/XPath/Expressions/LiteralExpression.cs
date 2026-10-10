using System.Globalization;

namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents an XPath literal value: either a quoted string or a numeric constant.
/// </summary>
/// <remarks>
/// String literals are written with single or double quotes, e.g. <c>'hello'</c> or <c>"world"</c>.
/// Number literals are written as an optional sign followed by decimal digits with an optional
/// decimal point, e.g. <c>42</c> or <c>3.14</c>.
/// </remarks>
internal sealed class LiteralExpression : XPathExpression
{
    // -------------------------------------------------------------------------
    // Construction
    // -------------------------------------------------------------------------

    /// <summary>
    /// Initializes a new <see cref="LiteralExpression"/> that holds a string value.
    /// </summary>
    /// <param name="value">The string literal value.</param>
    internal LiteralExpression(string value)
    {
        StringValue = value;
        IsNumber = false;
    }

    /// <summary>
    /// Initializes a new <see cref="LiteralExpression"/> that holds a numeric value.
    /// </summary>
    /// <param name="value">The numeric literal value.</param>
    internal LiteralExpression(double value)
    {
        NumberValue = value;
        IsNumber = true;
    }

    // -------------------------------------------------------------------------
    // Properties
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets a value indicating whether this literal is a number (<see langword="true"/>)
    /// or a string (<see langword="false"/>).
    /// </summary>
    internal bool IsNumber { get; }

    /// <summary>
    /// Gets the string value when <see cref="IsNumber"/> is <see langword="false"/>,
    /// or <see langword="null"/> for numeric literals.
    /// </summary>
    internal string? StringValue { get; }

    /// <summary>
    /// Gets the numeric value when <see cref="IsNumber"/> is <see langword="true"/>,
    /// or <c>0</c> for string literals.
    /// </summary>
    internal double NumberValue { get; }

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// A <see cref="double"/> for numeric literals or a <see cref="string"/> for string literals.
    /// </returns>
    internal override object Evaluate(XPathEvaluationContext context) =>
        IsNumber ? NumberValue : (object)(StringValue ?? string.Empty);

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString() => IsNumber ? NumberValue.ToString(CultureInfo.InvariantCulture) : $"'{StringValue}'";
}
