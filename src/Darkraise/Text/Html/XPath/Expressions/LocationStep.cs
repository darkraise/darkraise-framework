namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents a single step in an XPath location path.
/// </summary>
/// <remarks>
/// A location step has the general form <c>axis::node-test[predicate]*</c>.
/// For example, <c>child::div[@id]</c> uses the <c>child</c> axis, the name test
/// <c>div</c>, and the predicate <c>[@id]</c>.
/// <para>
/// Abbreviated syntax is desugared by the parser before the AST is built:
/// <list type="bullet">
///   <item><description><c>foo</c> becomes <c>child::foo</c>.</description></item>
///   <item><description><c>@attr</c> becomes <c>attribute::attr</c>.</description></item>
///   <item><description><c>.</c> becomes <c>self::node()</c>.</description></item>
///   <item><description><c>..</c> becomes <c>parent::node()</c>.</description></item>
/// </list>
/// </para>
/// </remarks>
/// <param name="axis">The axis along which the step navigates.</param>
/// <param name="nodeTest">The node test that filters nodes selected by the axis.</param>
/// <param name="predicates">
/// Zero or more predicate expressions applied left-to-right to further filter the node-set.
/// </param>
internal sealed class LocationStep(XPathAxis axis, NodeTest nodeTest, IReadOnlyList<XPathExpression> predicates)
{
    /// <summary>Gets the axis along which this step navigates.</summary>
    internal XPathAxis Axis { get; } = axis;

    /// <summary>Gets the node test applied to nodes on this axis.</summary>
    internal NodeTest NodeTest { get; } = nodeTest;

    /// <summary>
    /// Gets the ordered list of predicate expressions that further filter the node-set.
    /// The list is empty when no predicates are present.
    /// </summary>
    internal IReadOnlyList<XPathExpression> Predicates { get; } = predicates;

    // -------------------------------------------------------------------------
    // Factory helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Creates a step with no predicates.
    /// </summary>
    /// <param name="axis">The axis for the step.</param>
    /// <param name="nodeTest">The node test for the step.</param>
    internal static LocationStep WithoutPredicates(XPathAxis axis, NodeTest nodeTest) =>
        new(axis, nodeTest, []);

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString()
    {
        var step = $"{Axis.ToAxisName()}{NodeTest}";

        if (Predicates.Count is 0)
        {
            return step;
        }

        var predicateParts = string.Join(string.Empty, Predicates.Select(p => $"[{p}]"));
        return $"{step}{predicateParts}";
    }
}
