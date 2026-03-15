using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents the XPath union operator (<c>|</c>) that merges two node-sets.
/// </summary>
/// <remarks>
/// Both operands must evaluate to node-sets.  The result is a node-set containing
/// all nodes from both operands, deduplicated by identity and returned in document order.
/// <para>
/// Example: <c>//div | //span</c> selects all <c>div</c> and <c>span</c> elements
/// in the document without duplicates.
/// </para>
/// </remarks>
/// <param name="left">The left-hand operand node-set expression.</param>
/// <param name="right">The right-hand operand node-set expression.</param>
internal sealed class UnionExpression(XPathExpression left, XPathExpression right) : XPathExpression
{
    /// <summary>Gets the left-hand operand.</summary>
    internal XPathExpression Left { get; } = left;

    /// <summary>Gets the right-hand operand.</summary>
    internal XPathExpression Right { get; } = right;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// An <see cref="IReadOnlyList{T}"/> of <see cref="HtmlNode"/> that is the union
    /// of the two operand node-sets in document order without duplicates.
    /// </returns>
    /// <exception cref="XPathException">
    /// Thrown when either operand does not evaluate to a node-set.
    /// </exception>
    internal override object Evaluate(XPathEvaluationContext context)
    {
        var leftResult = Left.Evaluate(context);
        var rightResult = Right.Evaluate(context);

        if (leftResult is not IReadOnlyList<HtmlNode> leftNodes)
        {
            throw new XPathException("The left operand of a union expression must evaluate to a node-set.");
        }

        if (rightResult is not IReadOnlyList<HtmlNode> rightNodes)
        {
            throw new XPathException("The right operand of a union expression must evaluate to a node-set.");
        }

        // Fast paths.
        if (leftNodes.Count is 0)
        {
            return rightNodes;
        }

        if (rightNodes.Count is 0)
        {
            return leftNodes;
        }

        var seen = new HashSet<HtmlNode>(ReferenceEqualityComparer.Instance);
        var result = new List<HtmlNode>(leftNodes.Count + rightNodes.Count);

        foreach (var node in leftNodes)
        {
            if (seen.Add(node))
            {
                result.Add(node);
            }
        }

        foreach (var node in rightNodes)
        {
            if (seen.Add(node))
            {
                result.Add(node);
            }
        }

        return (IReadOnlyList<HtmlNode>)result;
    }

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString() => $"({Left} | {Right})";
}
