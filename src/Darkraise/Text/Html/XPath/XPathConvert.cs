using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Provides the XPath 1.0 type-conversion rules for the four core data types:
/// boolean, number, string, and node-set.
/// </summary>
/// <remarks>
/// All methods follow the coercion semantics defined in the XPath 1.0 specification
/// (https://www.w3.org/TR/xpath-10/#corelib).
/// </remarks>
internal static class XPathConvert
{
    // -------------------------------------------------------------------------
    // ToBoolean
    // -------------------------------------------------------------------------

    /// <summary>
    /// Converts an XPath value to a boolean according to XPath 1.0 §4.3.
    /// </summary>
    /// <param name="value">
    /// The value to convert.  Must be a <see cref="bool"/>, <see cref="double"/>,
    /// <see cref="string"/>, or <see cref="IReadOnlyList{HtmlNode}"/>.
    /// </param>
    /// <returns>
    /// <list type="bullet">
    ///   <item><description><see cref="bool"/> — returned unchanged.</description></item>
    ///   <item><description><see cref="double"/> — <see langword="false"/> if the number is zero or NaN; otherwise <see langword="true"/>.</description></item>
    ///   <item><description><see cref="string"/> — <see langword="false"/> if the string is empty; otherwise <see langword="true"/>.</description></item>
    ///   <item><description>Node-set — <see langword="false"/> if the node-set is empty; otherwise <see langword="true"/>.</description></item>
    /// </list>
    /// </returns>
    internal static bool ToBoolean(object value) =>
        value switch
        {
            bool b => b,
            double d => d != 0.0 && !double.IsNaN(d),
            string s => s.Length > 0,
            IReadOnlyList<HtmlNode> ns => ns.Count > 0,
            _ => false,
        };

    // -------------------------------------------------------------------------
    // ToNumber
    // -------------------------------------------------------------------------

    /// <summary>
    /// Converts an XPath value to a number according to XPath 1.0 §4.4.
    /// </summary>
    /// <param name="value">
    /// The value to convert.  Must be a <see cref="bool"/>, <see cref="double"/>,
    /// <see cref="string"/>, or <see cref="IReadOnlyList{HtmlNode}"/>.
    /// </param>
    /// <returns>
    /// <list type="bullet">
    ///   <item><description><see cref="double"/> — returned unchanged.</description></item>
    ///   <item><description><see cref="bool"/> — <c>1</c> for <see langword="true"/>; <c>0</c> for <see langword="false"/>.</description></item>
    ///   <item><description><see cref="string"/> — parsed as a decimal number; <see cref="double.NaN"/> if not parseable.</description></item>
    ///   <item><description>Node-set — the string-value of the first node in document order converted to a number, or <see cref="double.NaN"/> for empty sets.</description></item>
    /// </list>
    /// </returns>
    internal static double ToNumber(object value) =>
        value switch
        {
            double d => d,
            bool b => b ? 1.0 : 0.0,
            string s => ParseNumber(s),
            IReadOnlyList<HtmlNode> ns => ns.Count > 0 ? ParseNumber(NodeToString(ns[0])) : double.NaN,
            _ => double.NaN,
        };

    // -------------------------------------------------------------------------
    // ToString
    // -------------------------------------------------------------------------

    /// <summary>
    /// Converts an XPath value to a string according to XPath 1.0 §4.2.
    /// </summary>
    /// <param name="value">
    /// The value to convert.  Must be a <see cref="bool"/>, <see cref="double"/>,
    /// <see cref="string"/>, or <see cref="IReadOnlyList{HtmlNode}"/>.
    /// </param>
    /// <returns>
    /// <list type="bullet">
    ///   <item><description><see cref="string"/> — returned unchanged.</description></item>
    ///   <item><description><see cref="bool"/> — <c>"true"</c> or <c>"false"</c>.</description></item>
    ///   <item><description><see cref="double"/> — the number formatted as per XPath rules.</description></item>
    ///   <item><description>Node-set — the string-value of the first node in document order, or an empty string for empty sets.</description></item>
    /// </list>
    /// </returns>
    internal static string ToString(object value) =>
        value switch
        {
            string s => s,
            bool b => b ? "true" : "false",
            double d => FormatNumber(d),
            IReadOnlyList<HtmlNode> ns => ns.Count > 0 ? NodeToString(ns[0]) : string.Empty,
            _ => string.Empty,
        };

    // -------------------------------------------------------------------------
    // NodeToString
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns the XPath string-value of an <see cref="HtmlNode"/> as defined in
    /// XPath 1.0 §5.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description>For text nodes the string-value is the node's text, with character references already decoded.</description></item>
    ///   <item><description>For comment nodes the string-value is the comment content.</description></item>
    ///   <item><description>For attribute nodes the string-value is the attribute value.</description></item>
    ///   <item><description>For element and document nodes the string-value is the concatenation of all descendant text nodes in document order.</description></item>
    ///   <item><description>All other node types fall back to <see cref="HtmlNode.NodeValue"/> or an empty string.</description></item>
    /// </list>
    /// </remarks>
    /// <param name="node">The node whose string-value is required. Must not be <see langword="null"/>.</param>
    /// <returns>The XPath string-value of <paramref name="node"/>.</returns>
    internal static string NodeToString(HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        return node switch
        {
            HtmlTextNode text => text.Text,
            HtmlComment comment => comment.Data,
            HtmlAttribute attribute => attribute.Value,
            _ => CollectTextContent(node),
        };
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    private static double ParseNumber(string s)
    {
        var trimmed = s.Trim();
        return double.TryParse(
            trimmed,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var result
        )
            ? result
            : double.NaN;
    }

    private static string FormatNumber(double d)
    {
        if (double.IsNaN(d))
            return "NaN";

        if (double.IsPositiveInfinity(d))
            return "Infinity";

        if (double.IsNegativeInfinity(d))
            return "-Infinity";

        // XPath requires no trailing decimal point and no exponent notation for integers.
        if (d == Math.Floor(d) && !double.IsInfinity(d))
            return ((long)d).ToString(System.Globalization.CultureInfo.InvariantCulture);

        return d.ToString("G", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string CollectTextContent(HtmlNode node)
    {
        if (node is HtmlTextNode text)
            return text.Text;

        var builder = new System.Text.StringBuilder();
        // Iterative traversal to avoid stack overflow on deeply nested trees
        foreach (var descendant in node.Descendants())
        {
            if (descendant is HtmlTextNode textNode)
                builder.Append(textNode.Text);
        }
        return builder.ToString();
    }
}
