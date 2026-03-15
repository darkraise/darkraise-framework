using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents a filtered path expression of the form <c>(expression)[predicate]*</c>.
/// </summary>
/// <remarks>
/// A path expression applies one or more predicates to an arbitrary expression result.
/// In XPath 1.0 the leading expression must evaluate to a node-set; the predicates then
/// filter that node-set in the same way as <see cref="LocationStep"/> predicates.
/// <para>
/// This node is produced by the parser when a non-location-path expression (such as a
/// function call or a parenthesised sub-expression) is followed by one or more predicates.
/// For example: <c>(//div | //span)[1]</c> or <c>id('header')[last()]</c>.
/// </para>
/// </remarks>
/// <param name="filterExpression">
/// The expression whose node-set result is to be filtered.
/// </param>
/// <param name="predicates">
/// One or more predicate expressions applied left-to-right to the node-set.
/// </param>
internal sealed class PathExpression(
    XPathExpression filterExpression,
    IReadOnlyList<XPathExpression> predicates) : XPathExpression
{
    /// <summary>Gets the expression that produces the initial node-set to be filtered.</summary>
    internal XPathExpression FilterExpression { get; } = filterExpression;

    /// <summary>
    /// Gets the ordered list of predicate expressions applied to the node-set.
    /// </summary>
    internal IReadOnlyList<XPathExpression> Predicates { get; } = predicates;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// An <see cref="IReadOnlyList{T}"/> of <see cref="HtmlNode"/> representing
    /// the filtered node-set.
    /// </returns>
    /// <exception cref="XPathException">
    /// Thrown when the filter expression does not return a node-set.
    /// </exception>
    internal override object Evaluate(XPathEvaluationContext context)
    {
        var rawResult = FilterExpression.Evaluate(context);

        if (rawResult is not IReadOnlyList<HtmlNode> nodes)
        {
            throw new XPathException(
                "A path expression filter must evaluate to a node-set.");
        }

        var filtered = nodes.ToList();

        foreach (var predicate in Predicates)
        {
            filtered = ApplyPredicate(predicate, filtered, context);
        }

        return (IReadOnlyList<HtmlNode>)filtered;
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    private static List<HtmlNode> ApplyPredicate(
        XPathExpression predicate,
        List<HtmlNode> nodes,
        XPathEvaluationContext parentContext)
    {
        var result = new List<HtmlNode>(nodes.Count);
        var size = nodes.Count;

        for (var i = 0; i < nodes.Count; i++)
        {
            var predicateContext = parentContext.WithNode(nodes[i], i + 1, size);
            var value = predicate.Evaluate(predicateContext);

            var matches = value switch
            {
                bool b => b,
                double d => d == i + 1,
                string s => s.Length > 0,
                IReadOnlyList<HtmlNode> ns => ns.Count > 0,
                _ => false,
            };

            if (matches)
            {
                result.Add(nodes[i]);
            }
        }

        return result;
    }

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString()
    {
        var predicateParts = string.Join(string.Empty, Predicates.Select(p => $"[{p}]"));
        return $"({FilterExpression}){predicateParts}";
    }
}
