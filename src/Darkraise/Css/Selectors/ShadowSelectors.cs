using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

/// <summary>
/// <c>:host</c>, <c>:host()</c> and <c>:host-context()</c>: the element whose shadow tree the sheet belongs to. Anywhere else they
/// match nothing.
/// </summary>
internal sealed class HostSelector(ComplexSelector[]? argument, bool isContext) : SimpleSelector
{
    internal static readonly HostSelector Plain = new(null, isContext: false);

    // The one compound in the brackets; null for :host alone.
    internal ComplexSelector[]? Argument => argument;

    internal bool IsContext => isContext;

    internal override CssSpecificity Specificity =>
        argument is null ? CssSpecificity.Class : CssSpecificity.Class + CssSpecificity.Max(argument);

    internal override int Size => 1 + (argument?.Sum(s => s.Size) ?? 0);

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) => false;

    // The argument is asked of the host as the tree it stands in sees it.
    internal override bool MatchesHost(HtmlElement host, SelectorContext context, HtmlElement? anchor)
    {
        if (argument is null)
            return true;
        HtmlElement? own = context.ShadowHost;
        context.ShadowHost = null;
        try
        {
            if (!isContext)
                return SelectorMatcher.Matches(argument[0], host, context);
            for (HtmlNode? node = host; node is not null; node = FlatTree.ComposedParent(node))
                if (node is HtmlElement element && SelectorMatcher.Matches(argument[0], element, context))
                    return true;
            return false;
        }
        finally
        {
            context.ShadowHost = own;
        }
    }

    internal override void Write(StringBuilder builder)
    {
        builder.Append(isContext ? ":host-context" : ":host");
        if (argument is null)
            return;
        builder.Append('(');
        argument[0].Write(builder);
        builder.Append(')');
    }
}

/// <summary><c>::part()</c>: an element of a shadow tree by the names that its tree shows outside.</summary>
internal sealed class PartSelector(string[] names) : SimpleSelector
{
    // How many trees outwards a part is passed on by exportparts.
    private const int MaxTrees = 64;

    internal override CssSpecificity Specificity => default;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        HostOf(element, context, out string[] shown) is not null && Array.TrueForAll(names, name => shown.Contains(name));

    // The host by which a part is known in the tree of the context's sheet, and the names it has there; null for none.
    internal static HtmlElement? HostOf(HtmlElement element, SelectorContext context, out string[] names)
    {
        names = Words(element.GetAttributeValue("part"), context);
        HtmlElement? at = element;
        for (int trees = 0; trees < MaxTrees && at is not null && names.Length > 0; trees++)
        {
            if (RootOf(at, context) is not HtmlShadowRoot root)
                return null;
            HtmlElement host = root.Host;
            if (
                host == context.ShadowHost
                || RootOf(host, context) is var outer && (outer as HtmlShadowRoot)?.Host == context.ShadowHost
            )
                return host;
            names = Exported(host, names, context);
            at = host;
        }
        return null;
    }

    private static string[] Exported(HtmlElement host, string[] names, SelectorContext context)
    {
        var outside = new List<string>();
        foreach (string pair in (context.Read(host.GetAttributeValue("exportparts") ?? "")).Split(','))
        {
            context.Meter?.Step(1);
            int colon = pair.IndexOf(':');
            string inner = (colon < 0 ? pair : pair[..colon]).Trim();
            if (names.Contains(inner))
                outside.Add(colon < 0 ? inner : pair[(colon + 1)..].Trim());
        }
        return [.. outside];
    }

    private static string[] Words(string? text, SelectorContext context) =>
        text is null
            ? []
            : context.Read(text).Split((char[])[' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries);

    internal static HtmlNode RootOf(HtmlNode node, SelectorContext context)
    {
        while (node.ParentNode is { } parent)
        {
            context.Meter?.Step(1);
            node = parent;
        }
        return node;
    }

    internal override void Write(StringBuilder builder)
    {
        builder.Append("::part(");
        for (int i = 0; i < names.Length; i++)
            CssSerializer.WriteIdentifier(i == 0 ? builder : builder.Append(' '), names[i]);
        builder.Append(')');
    }
}

/// <summary><c>:state()</c>: a custom element whose class says that it is in a state of the name.</summary>
internal sealed class StateSelector(string name) : SimpleSelector
{
    internal override CssSpecificity Specificity => CssSpecificity.Class;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        element.CustomStates?.Contains(name) == true;

    internal override bool MatchesHost(HtmlElement host, SelectorContext context, HtmlElement? anchor) => false;

    internal override void Write(StringBuilder builder)
    {
        builder.Append(":state(");
        CssSerializer.WriteIdentifier(builder, name);
        builder.Append(')');
    }
}
