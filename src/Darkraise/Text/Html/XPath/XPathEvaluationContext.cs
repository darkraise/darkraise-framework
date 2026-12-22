using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Carries the runtime state needed by an XPath expression during evaluation.
/// </summary>
/// <remarks>
/// XPath 1.0 defines three pieces of context that govern evaluation:
/// the <em>context node</em>, the <em>context position</em>, and the
/// <em>context size</em>.  An additional variable dictionary is provided
/// to support <c>$variable</c> references.
/// </remarks>
/// <param name="contextNode">
/// The node against which the expression is evaluated.
/// </param>
/// <param name="position">
/// The one-based position of <paramref name="contextNode"/> within its context node-set.
/// </param>
/// <param name="size">
/// The total number of nodes in the context node-set.
/// </param>
/// <param name="variables">
/// A dictionary of named variable bindings, keyed by variable name (without the leading <c>$</c>).
/// May be <see langword="null"/> when no variables are in scope.
/// </param>
/// <param name="order">
/// The document order of the evaluation this context belongs to, or <see langword="null"/> to start a new one.
/// </param>
internal sealed class XPathEvaluationContext(
    HtmlNode contextNode,
    int position,
    int size,
    IReadOnlyDictionary<string, object>? variables = null,
    XPathDocumentOrder? order = null
)
{
    /// <summary>Gets the node against which the current expression is being evaluated.</summary>
    internal HtmlNode ContextNode { get; } = contextNode;

    /// <summary>
    /// Gets the one-based position of the context node within its context node-set.
    /// </summary>
    internal int Position { get; } = position;

    /// <summary>Gets the total number of nodes in the context node-set.</summary>
    internal int Size { get; } = size;

    /// <summary>
    /// Gets the variable bindings available in this evaluation context,
    /// or <see langword="null"/> when no variables are in scope.
    /// </summary>
    internal IReadOnlyDictionary<string, object>? Variables { get; } = variables;

    /// <summary>
    /// Gets the document order shared by every context of one evaluation, so each tree is numbered at most twice.
    /// </summary>
    internal XPathDocumentOrder Order { get; } = order ?? new XPathDocumentOrder();

    /// <summary>
    /// Creates a new context that shares variable bindings but uses a different context node,
    /// position, and size.  Used when stepping into a sub-expression with a fresh node-set.
    /// </summary>
    /// <param name="node">The new context node.</param>
    /// <param name="position">The one-based position of the node in the new node-set.</param>
    /// <param name="size">The total size of the new node-set.</param>
    /// <returns>A new <see cref="XPathEvaluationContext"/> instance.</returns>
    internal XPathEvaluationContext WithNode(HtmlNode node, int position, int size) =>
        new(node, position, size, Variables, Order);

    // -------------------------------------------------------------------------
    // Factory methods
    // -------------------------------------------------------------------------

    /// <summary>
    /// Creates a top-level evaluation context for a single context node with no variable bindings.
    /// </summary>
    /// <remarks>
    /// The context position and size are both set to <c>1</c>, which is the correct starting
    /// state for a top-level evaluation where the context node-set consists of exactly one node.
    /// </remarks>
    /// <param name="node">The node against which the expression will be evaluated.</param>
    /// <returns>A new <see cref="XPathEvaluationContext"/> rooted at <paramref name="node"/>.</returns>
    internal static XPathEvaluationContext ForNode(HtmlNode node) => new(node, 1, 1);

    /// <summary>
    /// Creates a top-level evaluation context for a single context node with explicit variable bindings.
    /// </summary>
    /// <param name="node">The node against which the expression will be evaluated.</param>
    /// <param name="variables">
    /// Variable bindings available during evaluation, keyed by variable name (without the leading <c>$</c>).
    /// </param>
    /// <returns>A new <see cref="XPathEvaluationContext"/> rooted at <paramref name="node"/>.</returns>
    internal static XPathEvaluationContext ForNode(HtmlNode node, IReadOnlyDictionary<string, object> variables) =>
        new(node, 1, 1, variables);
}
