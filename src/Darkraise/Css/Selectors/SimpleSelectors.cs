using System.Globalization;
using System.Text;
using Darkraise.Css.Cascade;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

internal abstract class SimpleSelector
{
    internal virtual CssSpecificity Specificity => CssSpecificity.Class;

    internal virtual int Size => 1;

    internal abstract bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor);

    // The same for the host of the shadow tree whose sheet this is in, which only :host tells of (CSS Scoping §3.1.1).
    internal virtual bool MatchesHost(HtmlElement host, SelectorContext context, HtmlElement? anchor) => false;

    internal abstract void Write(StringBuilder builder);

    // The element that an element takes its language and direction from: the host for one at the top of a shadow tree.
    protected static HtmlElement? Around(HtmlElement element) =>
        element.ParentElement ?? (element.ParentNode as HtmlShadowRoot)?.Host;

    // Ids and classes are compared without case in quirks mode.
    internal static StringComparison NameComparison(HtmlElement element) =>
        element.OwnerDocument is { IsQuirksMode: true } ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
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

internal sealed class TypeSelector(string? localName, NamespacePrefix prefix, string? written = null) : SimpleSelector
{
    internal static readonly TypeSelector Universal = new(null, NamespacePrefix.Default);

    // Null for the universal selector.
    internal string? LocalName { get; } = localName;

    internal bool IsBareUniversal => LocalName is null && prefix == NamespacePrefix.Default;

    internal override CssSpecificity Specificity => LocalName is null ? default : CssSpecificity.Type;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        prefix != NamespacePrefix.None
        && (
            LocalName is null
            || LocalName == element.LocalName
            || element.Foreign is { QualifiedName: var name } && name.AsSpan(name.IndexOf(':') + 1).SequenceEqual(written)
        );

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
        element.IdText is { } id && string.Equals(context.Read(id), Id, NameComparison(element));

    internal override void Write(StringBuilder builder) => CssSerializer.WriteIdentifier(builder.Append('#'), Id);
}

internal sealed class ClassSelector(string name) : SimpleSelector
{
    internal string Name { get; } = name;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        element.ClassText is { } classes && ContainsWord(context.Read(classes), Name, NameComparison(element));

    internal override void Write(StringBuilder builder) => CssSerializer.WriteIdentifier(builder.Append('.'), Name);

    // A whitespace-separated list holds the word: the DOM's class list and the ~= operator.
    internal static bool ContainsWord(string list, string word, StringComparison comparison = StringComparison.Ordinal)
    {
        if (word.Length == 0)
            return false;
        // In a long list a search could compare much of the word at each place.
        if (comparison == StringComparison.Ordinal && list.Length <= 1024)
            return HasWord(list, word);
        ReadOnlySpan<char> rest = list;
        while (TryNextWord(ref rest, out ReadOnlySpan<char> next))
            if (next.Equals(word, comparison))
                return true;
        return false;
    }

    private static bool HasWord(string list, string word)
    {
        for (int at = 0; (at = list.IndexOf(word, at, StringComparison.Ordinal)) >= 0; at += word.Length)
        {
            int end = at + word.Length;
            if ((at == 0 || IsAsciiWhitespace(list[at - 1])) && (end == list.Length || IsAsciiWhitespace(list[end])))
                return !word.AsSpan().ContainsAny(" \t\n\f\r");
        }
        return false;
    }

    // Takes the first word off a list written with white space between them; false when none is left.
    internal static bool TryNextWord(ref ReadOnlySpan<char> list, out ReadOnlySpan<char> word)
    {
        int start = 0;
        while (start < list.Length && IsAsciiWhitespace(list[start]))
            start++;
        int end = start;
        while (end < list.Length && !IsAsciiWhitespace(list[end]))
            end++;
        word = list[start..end];
        list = list[end..];
        return word.Length > 0;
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
        context.Read(actual);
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
            _ => value.Length > 0 && Contains(actual, context.Meter),
        };
    }

    // .NET's search may compare the whole value at every position, so a counted one goes a stretch of positions at a time.
    private bool Contains(string text, ISelectorMeter? meter)
    {
        if (meter is null)
            return text.Contains(value, _comparison);
        const int Compared = 1 << 20;
        int positions = text.Length - value.Length + 1;
        int stretch = Math.Max(1, Compared / value.Length);
        for (int from = 0; from < positions; from += stretch)
        {
            int count = Math.Min(stretch, positions - from);
            meter.Step((int)((long)count * value.Length >> 8));
            if (text.AsSpan(from, count + value.Length - 1).Contains(value, _comparison))
                return true;
        }
        return false;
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
    Indeterminate,
    Modal,
    PopoverOpen,
    Disabled,
    Enabled,
    PlaceholderShown,
    Required,
    Optional,
    Valid,
    Invalid,
    UserValid,
    UserInvalid,
    ReadOnly,
    ReadWrite,
    InRange,
    OutOfRange,
    Default,
    Open,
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

    // A state nothing here is ever in, such as :fullscreen.
    Never,
}

internal sealed class PseudoClassSelector(PseudoClass kind, string name) : SimpleSelector
{
    internal PseudoClass Kind { get; } = kind;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        Kind switch
        {
            PseudoClass.Hover => IsInclusiveAncestor(element, context.Hovered) || IsAmong(element, context.HoveredControls),
            PseudoClass.Active => IsInclusiveAncestor(element, context.Active) || IsAmong(element, context.ActiveControls),
            PseudoClass.Focus => element == context.Focused || TakesFocusFor(element, context.Focused),
            PseudoClass.FocusVisible => context.FocusVisible && element == context.Focused,
            PseudoClass.FocusWithin => IsInclusiveAncestor(element, context.Focused),
            PseudoClass.Checked => FormStates.IsChecked(element, context),
            PseudoClass.Indeterminate => FormStates.IsIndeterminate(element, context),
            PseudoClass.Modal => context.IsModal?.Invoke(element) == true,
            PseudoClass.PopoverOpen => context.IsPopoverOpen?.Invoke(element) == true,
            PseudoClass.Disabled => FormStates.IsDisabled(element, context),
            PseudoClass.Enabled => FormStates.CanBeDisabled(element) && !FormStates.IsDisabled(element, context),
            PseudoClass.Required => FormStates.CanBeRequired(element) && element.HasAttribute("required"),
            PseudoClass.Optional => FormStates.IsOptional(element),
            PseudoClass.ReadWrite => FormStates.IsEditable(element, context),
            PseudoClass.ReadOnly => !FormStates.IsEditable(element, context),
            PseudoClass.Open => element.LocalName is "details" or "dialog" && element.HasAttribute("open"),
            PseudoClass.PlaceholderShown
            or PseudoClass.Valid
            or PseudoClass.Invalid
            or PseudoClass.UserValid
            or PseudoClass.UserInvalid
            or PseudoClass.InRange
            or PseudoClass.OutOfRange
            or PseudoClass.Default => context.HasFieldState?.Invoke(element, Kind) == true,
            PseudoClass.Link or PseudoClass.AnyLink => element.LocalName is "a" or "area" && element.HasAttribute("href"),
            PseudoClass.Visited or PseudoClass.Never => false,
            PseudoClass.Target => element == context.Target,
            PseudoClass.Root => element.ParentNode is HtmlDocument,
            PseudoClass.Scope => IsScope(element, context),
            PseudoClass.Empty => IsEmpty(element, context.Meter),
            PseudoClass.Defined => element.IsDefined,
            PseudoClass.FirstChild => context.PreviousOf(element) is null,
            PseudoClass.LastChild => context.NextOf(element) is null,
            PseudoClass.OnlyChild => context.PreviousOf(element) is null && context.NextOf(element) is null,
            PseudoClass.FirstOfType => !HasSiblingOfType(element, context, forward: false),
            PseudoClass.LastOfType => !HasSiblingOfType(element, context, forward: true),
            _ => !HasSiblingOfType(element, context, forward: false) && !HasSiblingOfType(element, context, forward: true),
        };

    internal override void Write(StringBuilder builder) => builder.Append(':').Append(name);

    internal static bool IsScope(HtmlElement element, SelectorContext context) =>
        context.Scope is { } scope ? element == scope : element.ParentNode is HtmlDocument;

    private static bool IsAmong(HtmlElement element, HtmlElement[] controls) => Array.IndexOf(controls, element) >= 0;

    private static bool IsInclusiveAncestor(HtmlElement element, HtmlElement? descendant)
    {
        for (HtmlElement? at = descendant; at is not null; at = FlatTree.Parent(at))
            if (at == element)
                return true;
        return false;
    }

    // The focus is in the shadow tree of a host that takes it for the tree.
    private static bool TakesFocusFor(HtmlElement element, HtmlElement? focused)
    {
        if (element.ShadowRoot is not { DelegatesFocus: true } root)
            return false;
        for (HtmlNode? node = focused; node is not null; node = FlatTree.ComposedParent(node))
            if (node == root)
                return true;
        return false;
    }

    private static bool IsEmpty(HtmlElement element, ISelectorMeter? meter)
    {
        for (HtmlNode? child = element.FirstChild; child is not null; child = child.NextSibling)
        {
            meter?.Step(1);
            if (child is HtmlElement || child is HtmlTextNode { NodeValue.Length: > 0 })
                return false;
        }
        return true;
    }

    private static bool HasSiblingOfType(HtmlElement element, SelectorContext context, bool forward)
    {
        for (
            HtmlElement? sibling = forward ? context.NextOf(element) : context.PreviousOf(element);
            sibling is not null;
            sibling = forward ? context.NextOf(sibling) : context.PreviousOf(sibling)
        )
            if (sibling.LocalName == element.LocalName)
                return true;
        return false;
    }
}

/// <summary><c>:lang()</c>: the nearest <c>lang</c> attribute names the language or a kind of it.</summary>
internal sealed class LanguageSelector(string language) : SimpleSelector
{
    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor)
    {
        for (HtmlElement? e = element; e is not null; e = Around(e))
        {
            context.Meter?.Step(1);
            if (e.GetAttributeValue("lang") is { } named)
                return named.StartsWith(language, StringComparison.OrdinalIgnoreCase)
                    && (named.Length == language.Length || named[language.Length] == '-');
        }
        return false;
    }

    internal override void Write(StringBuilder builder)
    {
        CssSerializer.WriteIdentifier(builder.Append(":lang("), language);
        builder.Append(')');
    }
}

/// <summary><c>:dir()</c>: the direction that the markup and the text give (HTML §3.2.6.4), whatever the style says.</summary>
internal sealed class DirectionSelector(string direction) : SimpleSelector
{
    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        (IsRightToLeft(element, context) ? "rtl" : "ltr").Equals(direction, StringComparison.OrdinalIgnoreCase);

    private static bool IsRightToLeft(HtmlElement element, SelectorContext context)
    {
        for (HtmlElement? e = element; e is not null; e = Around(e))
        {
            context.Meter?.Step(1);
            DirectionState state = ElementDirection.StateOf(e);
            if (state == DirectionState.Auto)
                return context.Siblings is { } kept
                    ? kept.IsRightToLeft(e, context.Meter)
                    : ElementDirection.IsRightToLeft(e, context.Meter);
            if (state != DirectionState.None)
                return state == DirectionState.RightToLeft;
        }
        return false;
    }

    internal override void Write(StringBuilder builder)
    {
        CssSerializer.WriteIdentifier(builder.Append(":dir("), direction);
        builder.Append(')');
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
        SiblingIndexes siblings = context.Siblings ?? new SiblingIndexes();
        int index = of is null
            ? siblings.IndexOf(element, kind, context)
            : siblings.IndexOf(element, fromEnd: kind == NthKind.LastChild, of, context, anchor);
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
            builder.Append(CultureInfo.InvariantCulture, $"{b}");
        else
        {
            builder.Append(
                a switch
                {
                    1 => "",
                    -1 => "-",
                    _ => a.ToString(CultureInfo.InvariantCulture),
                }
            );
            builder.Append('n');
            if (b != 0)
                builder.Append(b > 0 ? "+" : "").Append(CultureInfo.InvariantCulture, $"{b}");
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

    internal override bool MatchesHost(HtmlElement host, SelectorContext context, HtmlElement? anchor) =>
        Kind != LogicalKind.Not && Matches(host, context, anchor);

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
    internal static readonly NestingSelector TopLevel = new(null);

    internal ComplexSelector[]? Parent => parent;

    // Computed once: every rule nested in the parent's reads them, and its list has no cap.
    internal override CssSpecificity Specificity { get; } = parent is null ? default : CssSpecificity.Max(parent);

    internal override int Size { get; } = 1 + (parent?.Sum(s => s.Size) ?? 0);

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) =>
        parent is null
            ? PseudoClassSelector.IsScope(element, context)
            : SelectorMatcher.MatchesAny(parent, element, context, anchor);

    internal override bool MatchesHost(HtmlElement host, SelectorContext context, HtmlElement? anchor) =>
        parent is not null && SelectorMatcher.MatchesAny(parent, host, context, anchor);

    internal override void Write(StringBuilder builder) => builder.Append('&');
}

// The element a :has() argument is relative to: the first compound of a relative selector.
internal sealed class AnchorSelector : SimpleSelector
{
    internal static readonly AnchorSelector Instance = new();

    internal override CssSpecificity Specificity => default;

    internal override int Size => 0;

    internal override bool Matches(HtmlElement element, SelectorContext context, HtmlElement? anchor) => element == anchor;

    internal override bool MatchesHost(HtmlElement host, SelectorContext context, HtmlElement? anchor) => host == anchor;

    internal override void Write(StringBuilder builder) { }
}
