namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Identifies the kind of test applied to nodes during a location step.
/// </summary>
internal enum NodeTestKind
{
    /// <summary>
    /// Match nodes whose local name equals a specific name, e.g. <c>div</c> or <c>@href</c>.
    /// </summary>
    Name,

    /// <summary>
    /// Match all nodes on the axis, expressed as <c>*</c>.
    /// For the attribute axis this matches all attributes;
    /// for other axes it matches all element nodes.
    /// </summary>
    Wildcard,

    /// <summary>
    /// Match any node regardless of type, expressed as <c>node()</c>.
    /// </summary>
    Node,

    /// <summary>
    /// Match text nodes only, expressed as <c>text()</c>.
    /// </summary>
    Text,

    /// <summary>
    /// Match comment nodes only, expressed as <c>comment()</c>.
    /// </summary>
    Comment,

    /// <summary>
    /// Match processing-instruction nodes, expressed as <c>processing-instruction()</c>
    /// or <c>processing-instruction('target')</c>.
    /// </summary>
    ProcessingInstruction,
}

/// <summary>
/// Represents the node-test component of an XPath location step.
/// </summary>
/// <remarks>
/// A node test selects which nodes on the axis are included in the step result.
/// The test is one of:
/// <list type="bullet">
///   <item><description>A specific element or attribute name (e.g. <c>div</c>, <c>@id</c>).</description></item>
///   <item><description>The wildcard <c>*</c>, matching all principal node types on the axis.</description></item>
///   <item><description>A type test: <c>node()</c>, <c>text()</c>, <c>comment()</c>, or <c>processing-instruction()</c>.</description></item>
/// </list>
/// </remarks>
/// <param name="kind">
/// The kind of node test to apply.
/// </param>
/// <param name="name">
/// For <see cref="NodeTestKind.Name"/> tests, the local name to match.
/// For <see cref="NodeTestKind.ProcessingInstruction"/> tests, an optional target name filter;
/// <see langword="null"/> means match all processing instructions.
/// Ignored for all other kinds.
/// </param>
internal sealed class NodeTest(NodeTestKind kind, string? name = null)
{
    /// <summary>Gets the kind of this node test.</summary>
    internal NodeTestKind Kind { get; } = kind;

    /// <summary>
    /// Gets the name associated with this test, or <see langword="null"/> when not applicable.
    /// </summary>
    /// <remarks>
    /// For <see cref="NodeTestKind.Name"/> this is the element or attribute local name.
    /// For <see cref="NodeTestKind.ProcessingInstruction"/> this is the optional target filter.
    /// For all other kinds this property is <see langword="null"/>.
    /// </remarks>
    internal string? Name { get; } = name;

    // -------------------------------------------------------------------------
    // Shared instances for the commonly used type tests
    // -------------------------------------------------------------------------

    /// <summary>A shared <c>node()</c> node test instance.</summary>
    internal static readonly NodeTest AnyNode = new(NodeTestKind.Node);

    /// <summary>A shared <c>text()</c> node test instance.</summary>
    internal static readonly NodeTest TextNode = new(NodeTestKind.Text);

    /// <summary>A shared <c>comment()</c> node test instance.</summary>
    internal static readonly NodeTest CommentNode = new(NodeTestKind.Comment);

    /// <summary>A shared <c>*</c> wildcard node test instance.</summary>
    internal static readonly NodeTest Wildcard = new(NodeTestKind.Wildcard);

    // -------------------------------------------------------------------------
    // Factory helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Creates a <see cref="NodeTestKind.Name"/> test for the given local name.
    /// </summary>
    /// <param name="localName">The element or attribute local name to match.</param>
    internal static NodeTest ForName(string localName) => new(NodeTestKind.Name, localName);

    /// <summary>
    /// Creates a <see cref="NodeTestKind.ProcessingInstruction"/> test with an optional target filter.
    /// </summary>
    /// <param name="target">
    /// The processing-instruction target to match, or <see langword="null"/> to match all targets.
    /// </param>
    internal static NodeTest ForProcessingInstruction(string? target = null) =>
        new(NodeTestKind.ProcessingInstruction, target);

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString() =>
        Kind switch
        {
            NodeTestKind.Name => Name ?? "*",
            NodeTestKind.Wildcard => "*",
            NodeTestKind.Node => "node()",
            NodeTestKind.Text => "text()",
            NodeTestKind.Comment => "comment()",
            NodeTestKind.ProcessingInstruction =>
                Name is null ? "processing-instruction()" : $"processing-instruction('{Name}')",
            _ => Kind.ToString(),
        };
}
