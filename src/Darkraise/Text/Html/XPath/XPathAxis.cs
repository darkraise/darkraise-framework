namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Identifies the axis along which an XPath step navigates the document tree.
/// </summary>
internal enum XPathAxis
{
    /// <summary>
    /// Selects all ancestors (parent, grandparent, etc.) of the context node.
    /// Corresponds to the <c>ancestor::</c> axis specifier.
    /// </summary>
    Ancestor,

    /// <summary>
    /// Selects all ancestors of the context node and the context node itself.
    /// Corresponds to the <c>ancestor-or-self::</c> axis specifier.
    /// </summary>
    AncestorOrSelf,

    /// <summary>
    /// Selects all attributes of the context node.
    /// Corresponds to the <c>attribute::</c> axis specifier (shorthand: <c>@</c>).
    /// </summary>
    Attribute,

    /// <summary>
    /// Selects all direct children of the context node.
    /// Corresponds to the <c>child::</c> axis specifier (the default axis).
    /// </summary>
    Child,

    /// <summary>
    /// Selects all descendants (children, grandchildren, etc.) of the context node.
    /// Corresponds to the <c>descendant::</c> axis specifier.
    /// </summary>
    Descendant,

    /// <summary>
    /// Selects all descendants of the context node and the context node itself.
    /// Corresponds to the <c>descendant-or-self::</c> axis specifier (shorthand: <c>//</c>).
    /// </summary>
    DescendantOrSelf,

    /// <summary>
    /// Selects all nodes that appear after the context node in document order,
    /// excluding descendants, attributes, and namespace nodes.
    /// Corresponds to the <c>following::</c> axis specifier.
    /// </summary>
    Following,

    /// <summary>
    /// Selects all sibling nodes that appear after the context node in document order.
    /// Corresponds to the <c>following-sibling::</c> axis specifier.
    /// </summary>
    FollowingSibling,

    /// <summary>
    /// Selects all namespace nodes of the context node.
    /// Corresponds to the <c>namespace::</c> axis specifier.
    /// </summary>
    Namespace,

    /// <summary>
    /// Selects the direct parent of the context node.
    /// Corresponds to the <c>parent::</c> axis specifier (shorthand: <c>..</c>).
    /// </summary>
    Parent,

    /// <summary>
    /// Selects all nodes that appear before the context node in document order,
    /// excluding ancestors, attributes, and namespace nodes.
    /// Corresponds to the <c>preceding::</c> axis specifier.
    /// </summary>
    Preceding,

    /// <summary>
    /// Selects all sibling nodes that appear before the context node in document order.
    /// Corresponds to the <c>preceding-sibling::</c> axis specifier.
    /// </summary>
    PrecedingSibling,

    /// <summary>
    /// Selects the context node itself.
    /// Corresponds to the <c>self::</c> axis specifier (shorthand: <c>.</c>).
    /// </summary>
    Self,
}

/// <summary>
/// Extension methods for <see cref="XPathAxis"/>.
/// </summary>
internal static class XPathAxisExtensions
{
    /// <summary>
    /// Returns the canonical XPath axis name string as it appears in an expression,
    /// including the trailing double-colon separator (e.g. <c>"child::"</c>).
    /// </summary>
    /// <param name="axis">The axis value to convert.</param>
    /// <returns>The axis name with <c>::</c> appended.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="axis"/> is not a recognised <see cref="XPathAxis"/> member.
    /// </exception>
    public static string ToAxisName(this XPathAxis axis) =>
        axis switch
        {
            XPathAxis.Ancestor => "ancestor::",
            XPathAxis.AncestorOrSelf => "ancestor-or-self::",
            XPathAxis.Attribute => "attribute::",
            XPathAxis.Child => "child::",
            XPathAxis.Descendant => "descendant::",
            XPathAxis.DescendantOrSelf => "descendant-or-self::",
            XPathAxis.Following => "following::",
            XPathAxis.FollowingSibling => "following-sibling::",
            XPathAxis.Namespace => "namespace::",
            XPathAxis.Parent => "parent::",
            XPathAxis.Preceding => "preceding::",
            XPathAxis.PrecedingSibling => "preceding-sibling::",
            XPathAxis.Self => "self::",
            _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, $"Unknown XPath axis: {axis}"),
        };

    /// <summary>
    /// Attempts to parse an axis keyword (without the trailing <c>::</c>) into an
    /// <see cref="XPathAxis"/> value using an ordinal, case-sensitive comparison.
    /// </summary>
    /// <param name="keyword">The keyword to parse (e.g. <c>"child"</c>, <c>"ancestor-or-self"</c>).</param>
    /// <param name="axis">
    /// When this method returns <see langword="true"/>, contains the parsed axis;
    /// otherwise contains the default value.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="keyword"/> is a recognised axis name;
    /// otherwise <see langword="false"/>.
    /// </returns>
    public static bool TryParseAxis(string keyword, out XPathAxis axis)
    {
        axis = keyword switch
        {
            "ancestor" => XPathAxis.Ancestor,
            "ancestor-or-self" => XPathAxis.AncestorOrSelf,
            "attribute" => XPathAxis.Attribute,
            "child" => XPathAxis.Child,
            "descendant" => XPathAxis.Descendant,
            "descendant-or-self" => XPathAxis.DescendantOrSelf,
            "following" => XPathAxis.Following,
            "following-sibling" => XPathAxis.FollowingSibling,
            "namespace" => XPathAxis.Namespace,
            "parent" => XPathAxis.Parent,
            "preceding" => XPathAxis.Preceding,
            "preceding-sibling" => XPathAxis.PrecedingSibling,
            "self" => XPathAxis.Self,
            _ => (XPathAxis)(-1),
        };

        return (int)axis >= 0;
    }
}
