namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents an XPath predicate filter written in square brackets, e.g. <c>[position() = 1]</c>
/// or <c>[@class]</c>.
/// </summary>
/// <remarks>
/// A predicate wraps any XPath expression and tests its value:
/// <list type="bullet">
///   <item>
///     <description>
///       When the inner expression evaluates to a <see cref="double"/>, the predicate is satisfied
///       when that number equals the context position.  This is the mechanism behind <c>[1]</c>,
///       <c>[2]</c>, and so on.
///     </description>
///   </item>
///   <item>
///     <description>
///       For all other types the value is coerced to <see cref="bool"/> via
///       <see cref="XPathConvert.ToBoolean"/>.
///     </description>
///   </item>
/// </list>
/// The <see cref="PredicateExpression"/> node itself is a thin wrapper used by the parser to mark
/// a bracketed sub-expression.  The filtering logic is applied by the parent
/// <see cref="LocationPath"/> or <see cref="PathExpression"/> during step evaluation.
/// </remarks>
/// <param name="inner">The expression inside the brackets.</param>
internal sealed class PredicateExpression(XPathExpression inner) : XPathExpression
{
    /// <summary>Gets the expression contained within the predicate brackets.</summary>
    internal XPathExpression Inner { get; } = inner;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// A <see cref="bool"/> indicating whether the predicate is satisfied for the current context.
    /// When the inner expression returns a <see cref="double"/>, the result is <see langword="true"/>
    /// if and only if that value equals the context position.
    /// </returns>
    internal override object Evaluate(XPathEvaluationContext context)
    {
        var value = Inner.Evaluate(context);

        return value switch
        {
            double d => d == context.Position,
            _ => XPathConvert.ToBoolean(value),
        };
    }

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString() => $"[{Inner}]";
}
