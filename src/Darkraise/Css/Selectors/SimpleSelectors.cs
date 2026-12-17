using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

internal abstract class SimpleSelector
{
    internal virtual CssSpecificity Specificity => CssSpecificity.Class;

    internal virtual int Size => 1;

    internal abstract bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor);

    internal abstract void Write(StringBuilder builder);
}

internal enum NamespacePrefix
{
    // No prefix: the default namespace, which is any namespace with no @namespace rule.
    Default,

    // *|
    Any,

    // |: no namespace, which no HTML element is in.
    None,
}

internal sealed class TypeSelector(string? localName, NamespacePrefix prefix) : SimpleSelector
{
    internal static readonly TypeSelector Universal = new(null, NamespacePrefix.Default);

    // Null for the universal selector.
    internal string? LocalName { get; } = localName;

    internal bool IsBareUniversal => LocalName is null && prefix == NamespacePrefix.Default;

    internal override CssSpecificity Specificity => LocalName is null ? default : CssSpecificity.Type;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        prefix != NamespacePrefix.None && (LocalName is null || LocalName == element.LocalName);

    internal override void Write(StringBuilder builder)
    {
        builder.Append(
            prefix switch
            {
                NamespacePrefix.Any => "*|",
                NamespacePrefix.None => "|",
                _ => "",
            }
        );
        if (LocalName is null)
            builder.Append('*');
        else
            CssSerializer.WriteIdentifier(builder, LocalName);
    }
}

internal sealed class IdSelector(string id) : SimpleSelector
{
    internal string Id { get; } = id;

    internal override CssSpecificity Specificity => new(1, 0, 0);

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        element.GetAttributeValue("id") == Id;

    internal override void Write(StringBuilder builder) => CssSerializer.WriteIdentifier(builder.Append('#'), Id);
}

internal sealed class ClassSelector(string name) : SimpleSelector
{
    internal string Name { get; } = name;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        element.GetAttributeValue("class") is { } classes && ContainsWord(classes, Name);

    internal override void Write(StringBuilder builder) => CssSerializer.WriteIdentifier(builder.Append('.'), Name);

    // A whitespace-separated list holds the word: the DOM's class list and the ~= operator.
    internal static bool ContainsWord(string list, string word, StringComparison comparison = StringComparison.Ordinal)
    {
        if (word.Length == 0)
            return false;
        ReadOnlySpan<char> rest = list;
        while (true)
        {
            int start = 0;
            while (start < rest.Length && IsAsciiWhitespace(rest[start]))
                start++;
            if (start == rest.Length)
                return false;
            int end = start;
            while (end < rest.Length && !IsAsciiWhitespace(rest[end]))
                end++;
            if (rest[start..end].Equals(word, comparison))
                return true;
            rest = rest[end..];
        }
    }

    internal static bool IsAsciiWhitespace(char c) => c is ' ' or '\t' or '\n' or '\f' or '\r';
}

internal enum AttributeOperator
{
    Exists,
    Equals,
    Includes,
    DashMatch,
    Prefix,
    Suffix,
    Substring,
}

internal sealed class AttributeSelector(
    string name,
    NamespacePrefix prefix,
    AttributeOperator op,
    string value,
    bool caseInsensitive
) : SimpleSelector
{
    internal string Name => name;

    // The HTML standard's attributes whose values selectors compare without ASCII case on HTML elements (§4.16.2).
    private static readonly HashSet<string> CaseInsensitiveValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "accept",
        "accept-charset",
        "align",
        "alink",
        "axis",
        "bgcolor",
        "charset",
        "checked",
        "clear",
        "codetype",
        "color",
        "compact",
        "declare",
        "defer",
        "dir",
        "direction",
        "disabled",
        "enctype",
        "face",
        "frame",
        "hreflang",
        "http-equiv",
        "lang",
        "language",
        "link",
        "media",
        "method",
        "multiple",
        "nohref",
        "noresize",
        "noshade",
        "nowrap",
        "readonly",
        "rel",
        "rev",
        "rules",
        "scope",
        "scrolling",
        "selected",
        "shape",
        "target",
        "text",
        "type",
        "valign",
        "valuetype",
        "vlink",
    };

    private readonly StringComparison _comparison =
        caseInsensitive || CaseInsensitiveValues.Contains(name) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor)
    {
        if (element.GetAttributeValue(name) is not { } actual)
            return false;
        return op switch
        {
            AttributeOperator.Exists => true,
            AttributeOperator.Equals => actual.Equals(value, _comparison),
            AttributeOperator.Includes => !value.Any(ClassSelector.IsAsciiWhitespace)
                && ClassSelector.ContainsWord(actual, value, _comparison),
            AttributeOperator.DashMatch => actual.Equals(value, _comparison)
                || actual.Length > value.Length
                    && actual[value.Length] == '-'
                    && actual.AsSpan(0, value.Length).Equals(value, _comparison),
            AttributeOperator.Prefix => value.Length > 0 && actual.StartsWith(value, _comparison),
            AttributeOperator.Suffix => value.Length > 0 && actual.EndsWith(value, _comparison),
            _ => value.Length > 0 && actual.Contains(value, _comparison),
        };
    }

    internal override void Write(StringBuilder builder)
    {
        builder.Append('[');
        builder.Append(
            prefix switch
            {
                NamespacePrefix.Any => "*|",
                NamespacePrefix.None => "|",
                _ => "",
            }
        );
        CssSerializer.WriteIdentifier(builder, name);
        if (op != AttributeOperator.Exists)
        {
            builder.Append(
                op switch
                {
                    AttributeOperator.Equals => "=",
                    AttributeOperator.Includes => "~=",
                    AttributeOperator.DashMatch => "|=",
                    AttributeOperator.Prefix => "^=",
                    AttributeOperator.Suffix => "$=",
                    _ => "*=",
                }
            );
            CssSerializer.WriteString(builder, value);
            if (caseInsensitive)
                builder.Append(" i");
        }
        builder.Append(']');
    }
}

internal enum PseudoClass
{
    Hover,
    Active,
    Focus,
    FocusVisible,
    FocusWithin,
    Checked,
    Disabled,
    Enabled,
    Link,
    AnyLink,
    Visited,
    Target,
    Root,
    Scope,
    Empty,
    Defined,
    FirstChild,
    LastChild,
    OnlyChild,
    FirstOfType,
    LastOfType,
    OnlyOfType,
}

internal sealed class PseudoClassSelector(PseudoClass kind, string name) : SimpleSelector
{
    internal PseudoClass Kind { get; } = kind;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        Kind switch
        {
            PseudoClass.Hover => IsInclusiveAncestor(element, context.Hovered),
            PseudoClass.Active => IsInclusiveAncestor(element, context.Active),
            PseudoClass.Focus => element == context.Focused,
            PseudoClass.FocusVisible => context.FocusVisible && element == context.Focused,
            PseudoClass.FocusWithin => IsInclusiveAncestor(element, context.Focused),
            PseudoClass.Checked => FormStates.IsChecked(element, context),
            PseudoClass.Disabled => FormStates.IsDisabled(element),
            PseudoClass.Enabled => FormStates.CanBeDisabled(element) && !FormStates.IsDisabled(element),
            PseudoClass.Link or PseudoClass.AnyLink => element.LocalName is "a" or "area" && element.HasAttribute("href"),
            PseudoClass.Visited => false,
            PseudoClass.Target => element == context.Target,
            PseudoClass.Root => element.ParentNode is HtmlDocument,
            PseudoClass.Scope => IsScope(element, context),
            PseudoClass.Empty => IsEmpty(element),
            PseudoClass.Defined => !element.LocalName.Contains('-'),
            PseudoClass.FirstChild => element.PreviousElementSibling is null,
            PseudoClass.LastChild => element.NextElementSibling is null,
            PseudoClass.OnlyChild => element.PreviousElementSibling is null && element.NextElementSibling is null,
            PseudoClass.FirstOfType => !HasSiblingOfType(element, forward: false),
            PseudoClass.LastOfType => !HasSiblingOfType(element, forward: true),
            _ => !HasSiblingOfType(element, forward: false) && !HasSiblingOfType(element, forward: true),
        };

    internal override void Write(StringBuilder builder) => builder.Append(':').Append(name);

    internal static bool IsScope(HtmlElement element, SelectorContext context) =>
        context.Scope is { } scope ? element == scope : element.ParentNode is HtmlDocument;

    private static bool IsInclusiveAncestor(HtmlElement element, HtmlElement? descendant)
    {
        for (HtmlNode? node = descendant; node is not null; node = node.ParentNode)
            if (node == element)
                return true;
        return false;
    }

    private static bool IsEmpty(HtmlElement element)
    {
        for (HtmlNode? child = element.FirstChild; child is not null; child = child.NextSibling)
            if (child is HtmlElement || child is HtmlTextNode { NodeValue.Length: > 0 })
                return false;
        return true;
    }

    private static bool HasSiblingOfType(HtmlElement element, bool forward)
    {
        for (
            HtmlElement? sibling = forward ? element.NextElementSibling : element.PreviousElementSibling;
            sibling is not null;
            sibling = forward ? sibling.NextElementSibling : sibling.PreviousElementSibling
        )
            if (sibling.LocalName == element.LocalName)
                return true;
        return false;
    }
}

internal enum NthKind
{
    Child,
    LastChild,
    OfType,
    LastOfType,
}

internal sealed class NthSelector(NthKind kind, int a, int b, ComplexSelector[]? of) : SimpleSelector
{
    internal ComplexSelector[]? Of => of;

    internal override CssSpecificity Specificity =>
        of is null ? CssSpecificity.Class : CssSpecificity.Class + CssSpecificity.Max(of);

    internal override int Size => 1 + (of?.Sum(s => s.Size) ?? 0);

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor)
    {
        if (of is not null && !SelectorMatcher.MatchesAny(of, element, context, anchor))
            return false;
        bool forward = kind is NthKind.LastChild or NthKind.LastOfType;
        long index = 1;
        for (
            HtmlElement? sibling = forward ? element.NextElementSibling : element.PreviousElementSibling;
            sibling is not null;
            sibling = forward ? sibling.NextElementSibling : sibling.PreviousElementSibling
        )
        {
            bool counts = kind switch
            {
                NthKind.Child or NthKind.LastChild => of is null || SelectorMatcher.MatchesAny(of, sibling, context, anchor),
                _ => sibling.LocalName == element.LocalName,
            };
            if (counts)
                index++;
        }
        return IsNth(a, b, index);
    }

    // Some n >= 0 gives a*n + b == index.
    internal static bool IsNth(long a, long b, long index)
    {
        long offset = index - b;
        if (a == 0)
            return offset == 0;
        return offset % a == 0 && offset / a >= 0;
    }

    internal override void Write(StringBuilder builder)
    {
        builder.Append(
            kind switch
            {
                NthKind.Child => ":nth-child(",
                NthKind.LastChild => ":nth-last-child(",
                NthKind.OfType => ":nth-of-type(",
                _ => ":nth-last-of-type(",
            }
        );
        if (a == 0)
            builder.Append(b);
        else
        {
            builder.Append(
                a switch
                {
                    1 => "",
                    -1 => "-",
                    _ => a.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }
            );
            builder.Append('n');
            if (b != 0)
                builder.Append(b > 0 ? "+" : "").Append(b);
        }
        if (of is not null)
        {
            builder.Append(" of ");
            CssSerializer.WriteList(builder, of);
        }
        builder.Append(')');
    }
}

internal enum LogicalKind
{
    Is,
    Where,
    Not,
    Has,
}

internal sealed class LogicalSelector(LogicalKind kind, ComplexSelector[] selectors) : SimpleSelector
{
    internal LogicalKind Kind { get; } = kind;

    internal ComplexSelector[] Selectors { get; } = selectors;

    internal override CssSpecificity Specificity => Kind == LogicalKind.Where ? default : CssSpecificity.Max(Selectors);

    internal override int Size => 1 + Selectors.Sum(s => s.Size);

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        Kind switch
        {
            LogicalKind.Not => !SelectorMatcher.MatchesAny(Selectors, element, context, anchor),
            LogicalKind.Has => SelectorMatcher.HasRelative(Selectors, element, context),
            _ => SelectorMatcher.MatchesAny(Selectors, element, context, anchor),
        };

    internal override void Write(StringBuilder builder)
    {
        builder.Append(
            Kind switch
            {
                LogicalKind.Is => ":is(",
                LogicalKind.Where => ":where(",
                LogicalKind.Not => ":not(",
                _ => ":has(",
            }
        );
        CssSerializer.WriteList(builder, Selectors);
        builder.Append(')');
    }
}

/// <summary>
/// <c>&amp;</c>: the parent rule's selectors, as <c>:is()</c> of them (CSS Nesting §3); with no parent rule it is
/// <c>:scope</c> with no specificity.
/// </summary>
internal sealed class NestingSelector(ComplexSelector[]? parent) : SimpleSelector
{
    internal ComplexSelector[]? Parent => parent;

    internal override CssSpecificity Specificity => parent is null ? default : CssSpecificity.Max(parent);

    internal override int Size => 1 + (parent?.Sum(s => s.Size) ?? 0);

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        parent is null
            ? PseudoClassSelector.IsScope(element, context)
            : SelectorMatcher.MatchesAny(parent, element, context, anchor);

    internal override void Write(StringBuilder builder) => builder.Append('&');
}

// The element a :has() argument is relative to: the first compound of a relative selector.
internal sealed class AnchorSelector : SimpleSelector
{
    internal static readonly AnchorSelector Instance = new();

    internal override CssSpecificity Specificity => default;

    internal override int Size => 0;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) => element == anchor;

    internal override void Write(StringBuilder builder) { }
}
