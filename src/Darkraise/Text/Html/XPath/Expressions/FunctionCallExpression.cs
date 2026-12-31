using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents an XPath function call, e.g. <c>position()</c>, <c>contains(@class, 'foo')</c>,
/// or <c>normalize-space(.)</c>.
/// </summary>
/// <remarks>
/// XPath 1.0 defines a fixed set of core functions.  Unknown function names result in an
/// <see cref="XPathException"/> at evaluation time rather than at parse time, so that
/// extension functions can be handled by a future pluggable mechanism.
/// </remarks>
/// <param name="functionName">
/// The name of the function as it appears in the expression (e.g. <c>"contains"</c>).
/// </param>
/// <param name="arguments">
/// The ordered list of argument expressions passed to the function.
/// </param>
internal sealed class FunctionCallExpression(string functionName, IReadOnlyList<XPathExpression> arguments) : XPathExpression
{
    /// <summary>Gets the name of the function being called.</summary>
    internal string FunctionName { get; } = functionName;

    /// <summary>Gets the ordered list of argument expressions.</summary>
    internal IReadOnlyList<XPathExpression> Arguments { get; } = arguments;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <exception cref="XPathException">
    /// Thrown when the function name is not recognised or the argument count is invalid.
    /// </exception>
    internal override object Evaluate(XPathEvaluationContext context)
    {
        return FunctionName switch
        {
            // ---- Node-set functions ----
            "last" => EvaluateLast(context),
            "position" => EvaluatePosition(context),
            "count" => EvaluateCount(context),
            "local-name" => EvaluateLocalName(context),
            "name" => EvaluateName(context),
            "namespace-uri" => EvaluateNamespaceUri(context),
            "id" => EvaluateId(context),

            // ---- String functions ----
            "string" => EvaluateString(context),
            "concat" => EvaluateConcat(context),
            "starts-with" => EvaluateStartsWith(context),
            "contains" => EvaluateContains(context),
            "substring-before" => EvaluateSubstringBefore(context),
            "substring-after" => EvaluateSubstringAfter(context),
            "substring" => EvaluateSubstring(context),
            "string-length" => EvaluateStringLength(context),
            "normalize-space" => EvaluateNormalizeSpace(context),
            "translate" => EvaluateTranslate(context),

            // ---- Boolean functions ----
            "boolean" => EvaluateBoolean(context),
            "not" => EvaluateNot(context),
            "true" => true,
            "false" => false,
            "lang" => EvaluateLang(context),

            // ---- Number functions ----
            "number" => EvaluateNumber(context),
            "sum" => EvaluateSum(context),
            "floor" => EvaluateFloor(context),
            "ceiling" => EvaluateCeiling(context),
            "round" => EvaluateRound(context),

            _ => throw new XPathException($"Unknown XPath function: {FunctionName}"),
        };
    }

    // -------------------------------------------------------------------------
    // Node-set functions
    // -------------------------------------------------------------------------

    private double EvaluateLast(XPathEvaluationContext context)
    {
        RequireArgCount(0);
        return (double)context.Size;
    }

    private double EvaluatePosition(XPathEvaluationContext context)
    {
        RequireArgCount(0);
        return (double)context.Position;
    }

    private double EvaluateCount(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        var nodeSet = RequireNodeSet(Arguments[0].Evaluate(context), "count");
        return (double)nodeSet.Count;
    }

    private string EvaluateLocalName(XPathEvaluationContext context)
    {
        var node = Arguments.Count is 0 ? context.ContextNode : FirstNode(Arguments[0].Evaluate(context));

        return node switch
        {
            HtmlElement el => el.LocalName,
            HtmlAttribute attribute => attribute.Name,
            _ => string.Empty,
        };
    }

    private string EvaluateName(XPathEvaluationContext context)
    {
        // In HTML there are no namespace prefixes, so name() == local-name().
        return EvaluateLocalName(context);
    }

    private string EvaluateNamespaceUri(XPathEvaluationContext context)
    {
        var node = Arguments.Count is 0 ? context.ContextNode : FirstNode(Arguments[0].Evaluate(context));
        return node is HtmlElement element ? element.NamespaceUri : string.Empty;
    }

    // Whether the language that lang or xml:lang gives the node is the one asked for, or a kind of it (en-GB of en).
    private bool EvaluateLang(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        var asked = XPathConvert.ToString(Arguments[0].Evaluate(context));
        for (
            var node = context.ContextNode is HtmlAttribute attribute ? attribute.OwnerElement : context.ContextNode;
            node is not null;
            node = node.ParentNode
        )
        {
            if (node is not HtmlElement element)
            {
                continue;
            }

            var language = element.GetAttributeValue("xml:lang") ?? element.GetAttributeValue("lang");
            if (language is not null)
            {
                return language.StartsWith(asked, StringComparison.OrdinalIgnoreCase)
                    && (language.Length == asked.Length || language[asked.Length] == '-');
            }
        }

        return false;
    }

    private List<HtmlNode> EvaluateId(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        var idValue = XPathConvert.ToString(Arguments[0].Evaluate(context));
        var document = context.ContextNode.OwnerDocument ?? context.ContextNode as HtmlDocument;
        if (document is null)
        {
            return [];
        }

        var result = document
            .Descendants()
            .OfType<HtmlElement>()
            .Where(e => string.Equals(e.Id, idValue, StringComparison.Ordinal))
            .Cast<HtmlNode>()
            .ToList();

        return result;
    }

    // -------------------------------------------------------------------------
    // String functions
    // -------------------------------------------------------------------------

    private string EvaluateString(XPathEvaluationContext context)
    {
        if (Arguments.Count is 0)
        {
            return XPathConvert.NodeToString(context.ContextNode);
        }

        RequireArgCount(1);
        return XPathConvert.ToString(Arguments[0].Evaluate(context));
    }

    private string EvaluateConcat(XPathEvaluationContext context)
    {
        if (Arguments.Count < 2)
        {
            throw new XPathException("concat() requires at least 2 arguments.");
        }

        return string.Concat(Arguments.Select(a => XPathConvert.ToString(a.Evaluate(context))));
    }

    private bool EvaluateStartsWith(XPathEvaluationContext context)
    {
        RequireArgCount(2);
        var str = XPathConvert.ToString(Arguments[0].Evaluate(context));
        var prefix = XPathConvert.ToString(Arguments[1].Evaluate(context));
        return str.StartsWith(prefix, StringComparison.Ordinal);
    }

    private bool EvaluateContains(XPathEvaluationContext context)
    {
        RequireArgCount(2);
        var str = XPathConvert.ToString(Arguments[0].Evaluate(context));
        var substring = XPathConvert.ToString(Arguments[1].Evaluate(context));
        return str.Contains(substring, StringComparison.Ordinal);
    }

    private string EvaluateSubstringBefore(XPathEvaluationContext context)
    {
        RequireArgCount(2);
        var str = XPathConvert.ToString(Arguments[0].Evaluate(context));
        var needle = XPathConvert.ToString(Arguments[1].Evaluate(context));
        var index = str.IndexOf(needle, StringComparison.Ordinal);
        return index < 0 ? string.Empty : str[..index];
    }

    private string EvaluateSubstringAfter(XPathEvaluationContext context)
    {
        RequireArgCount(2);
        var str = XPathConvert.ToString(Arguments[0].Evaluate(context));
        var needle = XPathConvert.ToString(Arguments[1].Evaluate(context));
        var index = str.IndexOf(needle, StringComparison.Ordinal);
        return index < 0 ? string.Empty : str[(index + needle.Length)..];
    }

    private string EvaluateSubstring(XPathEvaluationContext context)
    {
        if (Arguments.Count is not (2 or 3))
        {
            throw new XPathException("substring() requires 2 or 3 arguments.");
        }

        var str = XPathConvert.ToString(Arguments[0].Evaluate(context));
        var start = (int)Math.Round(XPathConvert.ToNumber(Arguments[1].Evaluate(context))) - 1;
        var length = Arguments.Count is 3 ? (int)Math.Round(XPathConvert.ToNumber(Arguments[2].Evaluate(context))) : str.Length;

        // Clamp to valid range.
        var clampedStart = Math.Max(0, start);
        var clampedEnd = Math.Min(str.Length, start + length);
        var effectiveLength = Math.Max(0, clampedEnd - clampedStart);

        return str.Substring(clampedStart, effectiveLength);
    }

    private double EvaluateStringLength(XPathEvaluationContext context)
    {
        var str = Arguments.Count is 0
            ? XPathConvert.NodeToString(context.ContextNode)
            : XPathConvert.ToString(Arguments[0].Evaluate(context));

        return (double)str.Length;
    }

    private string EvaluateNormalizeSpace(XPathEvaluationContext context)
    {
        var str = Arguments.Count is 0
            ? XPathConvert.NodeToString(context.ContextNode)
            : XPathConvert.ToString(Arguments[0].Evaluate(context));

        return string.Join(' ', str.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private string EvaluateTranslate(XPathEvaluationContext context)
    {
        RequireArgCount(3);
        var str = XPathConvert.ToString(Arguments[0].Evaluate(context));
        var from = XPathConvert.ToString(Arguments[1].Evaluate(context));
        var to = XPathConvert.ToString(Arguments[2].Evaluate(context));

        var result = new System.Text.StringBuilder(str.Length);
        foreach (var ch in str)
        {
            var fromIndex = from.IndexOf(ch);
            if (fromIndex < 0)
            {
                result.Append(ch);
            }
            else if (fromIndex < to.Length)
            {
                result.Append(to[fromIndex]);
            }
            // Characters beyond the length of 'to' are removed.
        }

        return result.ToString();
    }

    // -------------------------------------------------------------------------
    // Boolean functions
    // -------------------------------------------------------------------------

    private bool EvaluateBoolean(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        return XPathConvert.ToBoolean(Arguments[0].Evaluate(context));
    }

    private bool EvaluateNot(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        return !XPathConvert.ToBoolean(Arguments[0].Evaluate(context));
    }

    // -------------------------------------------------------------------------
    // Number functions
    // -------------------------------------------------------------------------

    private double EvaluateNumber(XPathEvaluationContext context)
    {
        if (Arguments.Count is 0)
        {
            return XPathConvert.ToNumber(XPathConvert.NodeToString(context.ContextNode));
        }

        RequireArgCount(1);
        return XPathConvert.ToNumber(Arguments[0].Evaluate(context));
    }

    private double EvaluateSum(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        var nodeSet = RequireNodeSet(Arguments[0].Evaluate(context), "sum");
        return nodeSet.Sum(n => XPathConvert.ToNumber(XPathConvert.NodeToString(n)));
    }

    private double EvaluateFloor(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        return Math.Floor(XPathConvert.ToNumber(Arguments[0].Evaluate(context)));
    }

    private double EvaluateCeiling(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        return Math.Ceiling(XPathConvert.ToNumber(Arguments[0].Evaluate(context)));
    }

    private double EvaluateRound(XPathEvaluationContext context)
    {
        RequireArgCount(1);
        return Math.Round(XPathConvert.ToNumber(Arguments[0].Evaluate(context)), MidpointRounding.AwayFromZero);
    }

    // -------------------------------------------------------------------------
    // Argument validation helpers
    // -------------------------------------------------------------------------

    private void RequireArgCount(int expected)
    {
        if (Arguments.Count != expected)
        {
            throw new XPathException($"Function '{FunctionName}' expects {expected} argument(s) but received {Arguments.Count}.");
        }
    }

    private static IReadOnlyList<HtmlNode> RequireNodeSet(object value, string functionName)
    {
        if (value is not IReadOnlyList<HtmlNode> nodeSet)
        {
            throw new XPathException($"Function '{functionName}' requires a node-set argument.");
        }

        return nodeSet;
    }

    private static HtmlNode? FirstNode(object value) =>
        value is IReadOnlyList<HtmlNode> nodes && nodes.Count > 0 ? nodes[0] : null;

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString()
    {
        var args = string.Join(", ", Arguments.Select(a => a.ToString()));
        return $"{FunctionName}({args})";
    }
}
