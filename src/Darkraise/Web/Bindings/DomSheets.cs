using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>A CSSStyleSheet: the rules of a style or link element, or of a sheet that a script made.</summary>
internal sealed class DomStyleSheet(JsObject prototype, DomBindings dom, ScriptedSheet sheet, bool isConstructed)
    : JsObject(prototype)
{
    // The wrappers of rules a script asked for, the same object each time while the rule is there.
    private readonly Dictionary<CssRule, DomRule> _rules = new(ReferenceEqualityComparer.Instance);

    public DomBindings Dom => dom;

    public ScriptedSheet Sheet => sheet;

    public bool IsConstructed => isConstructed;

    public DomRuleList? List { get; set; }

    public DomMedia? Media { get; set; }

    public DomRule Wrap(CssRule rule, DomRule? parent)
    {
        if (_rules.TryGetValue(rule, out DomRule? known))
            return known;
        Heap.Allocate(2 * Heap.ObjectBytes);
        var made = new DomRule(dom.RulePrototype(ScriptedRules.KindOf(rule, parent?.Rule)), this, parent, rule);
        _rules.Add(rule, made);
        return made;
    }

    // Another rule takes the place of one, in its sheet or in the rule it is in.
    public void Replace(DomRule wrapper, CssRule next, long more)
    {
        CssRule old = wrapper.Rule;
        _rules.Remove(old);
        wrapper.Rule = next;
        _rules[next] = wrapper;
        if (wrapper.Parent is { } parent)
        {
            IReadOnlyList<CssRule> children = ScriptedRules.ChildrenOf(parent.Rule);
            Heap.Step(1 + children.Count / 8);
            Replace(
                parent,
                ScriptedRules.WithChildren(parent.Rule, [.. children.Select(c => ReferenceEquals(c, old) ? next : c)]),
                more
            );
            return;
        }
        Heap.Step(1 + sheet.Rules.Count / 8);
        sheet.Replace(old, next, more);
        dom.Page.Styles.SheetChanged(sheet);
    }

    // A rule left: it keeps what it says and belongs to nothing.
    public void Forget(CssRule rule)
    {
        if (_rules.Remove(rule, out DomRule? wrapper))
            (wrapper.Sheet, wrapper.Parent) = (null, null);
    }

    public void Clear()
    {
        foreach (CssRule rule in sheet.Rules)
            Forget(rule);
        sheet.Clear();
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        // Those of an element count with the page's styles.
        if (isConstructed)
            tracer.Add(sheet.Bytes);
        tracer.Visit(List);
        tracer.Visit(Media);
        foreach (DomRule rule in _rules.Values)
            tracer.Visit(rule);
        if (sheet.Owner is { } owner)
            DomBindings.TraceTree(tracer, owner);
    }
}

/// <summary>A CSSRule of any kind: its prototype has what the kind has.</summary>
internal sealed class DomRule(JsObject prototype, DomStyleSheet? sheet, DomRule? parent, CssRule rule) : JsObject(prototype)
{
    public CssRule Rule { get; set; } = rule;

    // Null once it was deleted.
    public DomStyleSheet? Sheet { get; set; } = sheet;

    public DomRule? Parent { get; set; } = parent;

    public CssRuleKind Kind { get; } = ScriptedRules.KindOf(rule, parent?.Rule);

    public DomBindings Dom { get; } = sheet!.Dom;

    public DomRuleList? List { get; set; }

    public DomMedia? Media { get; set; }

    public DomStyleObject? Style { get; set; }

    // The rules of @keyframes are its indices.
    public override bool MayHaveIndices => Kind == CssRuleKind.Keyframes || base.MayHaveIndices;

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (Kind != CssRuleKind.Keyframes || !key.TryGetIndex(out _))
            return base.TryGetOwnProperty(key, out descriptor);
        return Dom.ListOf(this).TryGetOwnProperty(key, out descriptor);
    }

    public void Change(CssRule next, long more = 0)
    {
        if (Sheet is { } sheet)
            sheet.Replace(this, next, more);
        else
            Rule = next;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Sheet);
        tracer.Visit(Parent);
        tracer.Visit(List);
        tracer.Visit(Media);
        tracer.Visit(Style);
    }
}

/// <summary>A live list whose items are its indices: a CSSRuleList, a StyleSheetList or a MediaList.</summary>
internal abstract class DomIndexed(JsObject prototype) : JsObject(prototype)
{
    public abstract int Count { get; }

    public abstract JsValue ItemAt(int index);

    public override bool MayHaveIndices => true;

    public override void CollectOwnKeys(List<PropertyKey> keys)
    {
        Heap.Step(Count);
        var own = new List<PropertyKey>();
        base.CollectOwnKeys(own);
        OrderKeys(keys, Enumerable.Range(0, Count).Select(i => (uint)i), null);
        keys.AddRange(own);
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (!key.TryGetIndex(out uint index))
            return base.TryGetOwnProperty(key, out descriptor);
        bool isThere = index < Count;
        descriptor = isThere
            ? PropertyDescriptor.Data(ItemAt((int)index), PropertyFlags.Enumerable | PropertyFlags.Configurable)
            : default;
        return isThere;
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) =>
        !key.TryGetIndex(out _) && base.DefineOwnProperty(key, descriptor);
}

/// <summary>The rules of a sheet or of a rule.</summary>
internal sealed class DomRuleList(JsObject prototype, DomStyleSheet? sheet, DomRule? parent) : DomIndexed(prototype)
{
    private IReadOnlyList<CssRule>? _children;
    private CssRule? _of;

    private IReadOnlyList<CssRule> Rules
    {
        get
        {
            if (parent is null)
                return sheet!.Sheet.Rules;
            if (_children is null || !ReferenceEquals(_of, parent.Rule))
                (_children, _of) = (ScriptedRules.ChildrenOf(parent.Rule), parent.Rule);
            return _children;
        }
    }

    public IReadOnlyList<CssRule> Items => Rules;

    public override int Count => Rules.Count;

    public override JsValue ItemAt(int index) => (parent?.Sheet ?? sheet)!.Wrap(Rules[index], parent).AsValue();

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(sheet);
        tracer.Visit(parent);
    }
}

/// <summary>The sheets of a document or of a shadow tree, in the order of their elements.</summary>
internal sealed class DomSheetList(JsObject prototype, DomBindings dom, HtmlNode root) : DomIndexed(prototype)
{
    private readonly List<HtmlElement> _owners = [];
    private long _version = -1;

    private List<HtmlElement> Sheets()
    {
        if (_version != dom.ElementVersion)
        {
            _owners.Clear();
            foreach (HtmlElement element in DomBindings.Elements(root))
                if (element.LocalName is "style" or "link" && element is { IsMathMl: false, Foreign: null })
                    _owners.Add(element);
            _version = dom.ElementVersion;
        }
        Heap.Step(1 + _owners.Count);
        return _owners.FindAll(dom.Page.Styles.HasSheet);
    }

    public override int Count => Sheets().Count;

    public override JsValue ItemAt(int index) => dom.SheetOf(Sheets()[index]);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)_owners.Count * IntPtr.Size);
        DomBindings.TraceTree(tracer, root);
    }
}

/// <summary>A MediaList: the queries of a sheet or a rule, each a text.</summary>
internal sealed class DomMedia(JsObject prototype, JsObject owner, Func<string> read, Action<string> write)
    : DomIndexed(prototype)
{
    private string? _read;
    private List<string> _queries = [];

    public List<string> Queries
    {
        get
        {
            string text = read();
            if (_read == text)
                return _queries;
            _read = text;
            DomBindings.ChargeCss(text);
            return _queries = MediaText.Queries(CssDeclarationParser.Components(text));
        }
    }

    public string Text
    {
        get => string.Join(", ", Queries);
        set => write(string.Join(", ", MediaText.Queries(CssDeclarationParser.Components(value))));
    }

    public override int Count => Queries.Count;

    public override JsValue ItemAt(int index) => Queries[index];

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(_read);
        tracer.Visit(owner);
    }
}

/// <summary>Media queries and other conditions as CSSOM writes them.</summary>
internal static class MediaText
{
    internal static List<string> Queries(IReadOnlyList<CssComponentValue> values)
    {
        var queries = new List<string>();
        var one = new List<CssComponentValue>();
        foreach (CssComponentValue value in values)
            if (value is CssToken { Kind: CssTokenKind.Comma })
                Add();
            else
                one.Add(value);
        if (one.Any(value => value is not CssToken { Kind: CssTokenKind.Whitespace }) || queries.Count > 0)
            Add();
        return queries;

        void Add()
        {
            queries.Add(Write(one));
            one.Clear();
        }
    }

    // Names in lower case, one space between the parts and one behind a colon.
    internal static string Write(IReadOnlyList<CssComponentValue> values)
    {
        var text = new StringBuilder();
        Append(text, values);
        return text.ToString().Trim();
    }

    private static void Append(StringBuilder text, IReadOnlyList<CssComponentValue> values)
    {
        foreach (CssComponentValue value in values)
            switch (value)
            {
                case CssToken { Kind: CssTokenKind.Whitespace }:
                    if (text.Length > 0 && text[^1] is not (' ' or '('))
                        text.Append(' ');
                    break;
                case CssToken { Kind: CssTokenKind.Colon }:
                    while (text.Length > 0 && text[^1] == ' ')
                        text.Length--;
                    text.Append(": ");
                    break;
                case CssToken { Kind: CssTokenKind.Ident } name:
                    text.Append(name.Value.ToLowerInvariant());
                    break;
                case CssSimpleBlock { Opening: CssTokenKind.OpenParenthesis } block:
                    text.Append('(');
                    Append(text, block.Contents);
                    while (text[^1] == ' ')
                        text.Length--;
                    text.Append(')');
                    break;
                default:
                    text.Append(CssComponentWriter.Write([value]));
                    break;
            }
    }
}

/// <summary>Rules as CSSOM writes them (§6.4.1), in Chrome's form.</summary>
internal static class RuleText
{
    internal static string Of(CssRule rule, CssRule? parent, bool isQuirky)
    {
        var text = new StringBuilder();
        Append(text, rule, parent, isQuirky);
        Heap.Allocate(Heap.StringBytes(text.Length));
        return text.ToString();
    }

    private static void Append(StringBuilder text, CssRule rule, CssRule? parent, bool isQuirky)
    {
        Heap.Step();
        CssRuleKind kind = ScriptedRules.KindOf(rule, parent);
        int before = text.Length;
        switch (rule)
        {
            case CssNestedDeclarations nested:
                text.Append(DomStyle.TextOf(nested.Declarations, isQuirky));
                break;
            case CssStyleRule style:
                text.Append(kind == CssRuleKind.Keyframe ? KeyOf(style) : SelectorOf(style, parent)).Append(" {");
                string own = DomStyle.TextOf(style.Declarations, isQuirky);
                if (style.Rules.Count == 0)
                {
                    text.Append(' ').Append(own).Append(own.Length > 0 ? " }" : "}");
                    break;
                }
                if (own.Length > 0)
                    text.Append("\n  ").Append(own);
                Children(text, rule, isQuirky);
                break;
            case CssAtRule at:
                text.Append('@').Append(at.Name == "-webkit-keyframes" ? "-webkit-keyframes" : at.Name);
                string prelude = PreludeOf(at, kind);
                if (prelude.Length > 0)
                    text.Append(' ').Append(prelude);
                if (!at.HasBlock)
                    text.Append(';');
                else if (ScriptedRules.IsGroup(kind))
                {
                    text.Append(kind == CssRuleKind.Keyframes ? " { " : " {");
                    Children(text, rule, isQuirky);
                }
                else
                {
                    string declared = DescriptorsOf(at);
                    text.Append(" { ").Append(declared).Append(declared.Length > 0 ? " }" : "}");
                }
                break;
        }
        Heap.Allocate(2L * (text.Length - before));
    }

    private static void Children(StringBuilder text, CssRule rule, bool isQuirky)
    {
        foreach (CssRule child in ScriptedRules.ChildrenOf(rule))
        {
            text.Append("\n  ");
            Append(text, child, rule, isQuirky);
        }
        text.Append("\n}");
    }

    internal static string SelectorOf(CssStyleRule rule, CssRule? parent)
    {
        // Inside another rule a selector starts from that one's, which any text stands for here.
        CssSelector? around = parent is null or CssAtRule { Declarations.Count: 0 } ? null : Any;
        CssSelector? selector =
            (around is null ? rule.Read?.Selector ?? CssSelector.ParseRule(rule.Prelude, null) : null)
            ?? CssSelector.ParseRule(rule.Prelude, Any);
        if (selector is null)
            return CssComponentWriter.Write(rule.Prelude).Trim();
        var text = new StringBuilder();
        foreach (ComplexSelector complex in selector.Selectors)
        {
            if (text.Length > 0)
                text.Append(", ");
            complex.Write(text);
        }
        return text.ToString();
    }

    // Two, since what follows one selector alone is read as if it were written there.
    private static readonly CssSelector Any = CssSelector.Parse("*, *");

    internal static string KeyOf(CssStyleRule rule) =>
        string.Join(
            ", ",
            CssComponentWriter
                .Write(rule.Prelude)
                .Split(',')
                .Select(key =>
                    key.Trim().ToLowerInvariant() switch
                    {
                        "from" => "0%",
                        "to" => "100%",
                        var other => other,
                    }
                )
        );

    internal static string PreludeOf(CssAtRule rule, CssRuleKind kind) =>
        kind switch
        {
            CssRuleKind.Media => string.Join(", ", MediaText.Queries(rule.Prelude)),
            CssRuleKind.Container => MediaText.Write(rule.Prelude),
            CssRuleKind.LayerStatement => string.Join(", ", NamesOf(rule)),
            CssRuleKind.Import => ImportOf(rule),
            _ => CssComponentWriter.Write(rule.Prelude).Trim(),
        };

    internal static string[] NamesOf(CssAtRule layers) =>
        CssComponentWriter
            .Write(layers.Prelude)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string ImportOf(CssAtRule rule)
    {
        (string address, IReadOnlyList<CssComponentValue> rest) = AddressOf(rule);
        var text = new StringBuilder("url(");
        CssSerializer.WriteString(text, address);
        text.Append(')');
        string conditions = MediaText.Write(rest);
        if (conditions.Length > 0)
            text.Append(' ').Append(conditions);
        return text.ToString();
    }

    internal static (string Address, IReadOnlyList<CssComponentValue> Behind) AddressOf(CssAtRule import)
    {
        for (int i = 0; i < import.Prelude.Count; i++)
        {
            string? address = import.Prelude[i] switch
            {
                CssToken { Kind: CssTokenKind.String or CssTokenKind.Url } token => token.Value,
                CssFunction { Arguments: var arguments } => arguments
                    .OfType<CssToken>()
                    .FirstOrDefault(token => token.Kind == CssTokenKind.String)
                    ?.Value,
                _ => null,
            };
            if (address is not null)
                return (address, [.. import.Prelude.Skip(i + 1)]);
        }
        return ("", []);
    }

    internal static string DescriptorsOf(CssAtRule rule)
    {
        var text = new StringBuilder();
        foreach (CssDeclaration declaration in rule.Declarations)
        {
            if (text.Length > 0)
                text.Append(' ');
            text.Append(declaration.Name).Append(": ").Append(CssComponentWriter.Write(declaration.Value)).Append(';');
        }
        return text.ToString();
    }
}

/// <summary>The descriptors of a rule such as <c>@font-face</c>, which a script may read.</summary>
internal sealed class DomDescriptors(JsObject prototype, DomBindings dom, DomRule rule) : DomStyleObject(prototype, dom)
{
    private IReadOnlyList<CssDeclaration> Items => ((CssAtRule)rule.Rule).Declarations;

    public override JsValue ParentRule => rule.AsValue();

    public override int Length => Items.Count;

    public override string ItemAt(int index) => index < Items.Count ? Items[index].Name : "";

    public override string CssText
    {
        get => RuleText.DescriptorsOf((CssAtRule)rule.Rule);
        set { }
    }

    public override string Get(string name) =>
        Items.LastOrDefault(item => item.Name == name) is { } found ? CssComponentWriter.Write(found.Value) : "";

    public override void Set(string name, string text, bool important) { }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(rule);
    }
}

/// <summary>Where a declaration block that a script writes is kept: an element's <c>style</c> attribute, or a rule.</summary>
internal abstract class StyleHome
{
    // The same object until it changes.
    public abstract string Text { get; }

    public virtual JsValue Rule => JsValue.Null;

    // Whether lengths may leave out their unit and colours their #.
    public abstract bool IsQuirky { get; }

    public abstract void Write(string text);

    public abstract void Trace(HeapTracer tracer);
}

internal sealed class AttributeHome(HtmlElement element) : StyleHome
{
    public override string Text => element.GetAttributeValue("style") ?? "";

    public override bool IsQuirky => element.OwnerDocument is { IsQuirksMode: true };

    public override void Write(string text) => DomBindings.SetAttribute(element, "style", text);

    public override void Trace(HeapTracer tracer) => DomBindings.TraceTree(tracer, element);
}

internal sealed class RuleHome(DomRule rule) : StyleHome
{
    private CssRule? _of;
    private string _text = "";

    private static IReadOnlyList<CssDeclaration> DeclarationsOf(CssRule rule) =>
        rule switch
        {
            CssStyleRule style => style.Declarations,
            CssNestedDeclarations nested => nested.Declarations,
            _ => [],
        };

    public override JsValue Rule => rule.AsValue();

    public override bool IsQuirky => rule.Dom.Document.IsQuirksMode;

    public override string Text
    {
        get
        {
            if (!ReferenceEquals(_of, rule.Rule))
                (_text, _of) = (DomStyle.TextOf(DeclarationsOf(rule.Rule), IsQuirky), rule.Rule);
            return _text;
        }
    }

    public override void Write(string text)
    {
        List<CssDeclaration> declarations = CssParser.ParseDeclarationList(text, CssLimits.Default, default);
        CssRule next = rule.Rule is CssStyleRule style
            ? new CssStyleRule(style.Prelude, declarations, style.Rules, style.Position)
            : new CssNestedDeclarations(declarations, rule.Rule.Position);
        long more = DomBindings.RuleTextFactor * (text.Length - Text.Length);
        (_text, _of) = (text, next);
        rule.Change(next, more);
    }

    public override void Trace(HeapTracer tracer)
    {
        tracer.VisitReference(_text);
        tracer.Visit(rule);
    }
}
