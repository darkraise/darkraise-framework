using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>
/// A CSSStyleDeclaration: the properties of the subset as own properties, under their CSS names and their camel case
/// ones. A name the subset has not is an ordinary property of the object.
/// </summary>
internal abstract class DomStyleObject(JsObject prototype, DomBindings dom) : JsObject(prototype)
{
    // Both spellings of every property, and of those read without effect (D4), to the CSS name.
    private static readonly Dictionary<string, string> Names = AllNames();

    protected DomBindings Dom => dom;

    public abstract int Length { get; }

    public abstract string ItemAt(int index);

    public abstract string CssText { get; set; }

    public abstract string Get(string name);

    public virtual bool IsImportant(string name) => false;

    // An empty text removes the property.
    public abstract void Set(string name, string text, bool important);

    private static Dictionary<string, string> AllNames()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in CssProperties.Names.Concat(CssProperties.Ignored))
        {
            names[name] = name;
            string camel = Camel(name);
            names[camel] = name;
            // webkitFoo and WebkitFoo are both -webkit-foo.
            if (name.StartsWith("-webkit-", StringComparison.Ordinal))
                names[char.ToLowerInvariant(camel[0]) + camel[1..]] = name;
        }
        names["cssFloat"] = "float";
        return names;
    }

    private static string Camel(string name)
    {
        var text = new StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
            if (name[i] == '-' && i + 1 < name.Length)
                text.Append(char.ToUpperInvariant(name[++i]));
            else
                text.Append(name[i]);
        return text.ToString();
    }

    // The CSS name a script's property name stands for: fontSize and font-size are font-size.
    private static string Dashed(string name)
    {
        var text = new StringBuilder(name.Length + 8);
        foreach (char c in name)
            if (c is >= 'A' and <= 'Z')
                text.Append('-').Append((char)(c + 32));
            else
                text.Append(c);
        return text.ToString();
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (!key.IsSymbol && Names.TryGetValue(key.Name, out string? name))
        {
            string value = Get(name);
            Heap.Allocate(Heap.StringBytes(value.Length));
            descriptor = PropertyDescriptor.Data(value);
            return true;
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (key.IsSymbol)
            return base.DefineOwnProperty(key, descriptor);
        if (Names.TryGetValue(key.Name, out string? name))
        {
            Set(name, descriptor.Value.IsNull ? "" : DomBindings.Text(dom.Realm, descriptor.Value), important: false);
            return true;
        }
        if (!base.TryGetOwnProperty(key, out _) && !key.TryGetIndex(out _) && Prototype?.HasProperty(key) != true)
            dom.Page.Report(PageIssueKind.Css, $"Unsupported property {RuntimeIssues.Cut(Dashed(key.Name))}.");
        return base.DefineOwnProperty(key, descriptor);
    }

    public override bool Delete(in PropertyKey key) => !key.IsSymbol && Names.ContainsKey(key.Name) ? false : base.Delete(key);

    // The value of a shorthand whose longhands are all known: one value, or one for each side or axis.
    protected static string Joined(CssProperty shorthand, Func<CssProperty, string> valueOf)
    {
        if (shorthand.Longhands.Count is not (2 or 4))
            return "";
        string[] values = [.. shorthand.Longhands.Select(valueOf)];
        if (values.Contains(""))
            return "";
        if (values.Length == 2)
            return values[0] == values[1] ? values[0] : string.Join(' ', values);
        // Top, right, bottom, left.
        int count =
            values[1] != values[3] ? 4
            : values[0] != values[2] ? 3
            : values[0] != values[1] ? 2
            : 1;
        return string.Join(' ', values.Take(count));
    }
}

/// <summary>An element's inline style: its <c>style</c> attribute's declarations, which every change writes back.</summary>
internal sealed class DomStyle(JsObject prototype, DomBindings dom, HtmlElement element) : DomStyleObject(prototype, dom)
{
    // One declaration as it is written. Values holds what each longhand gets; null for a custom property, one read
    // without effect, and a value with var(), whose longhands are not known.
    private sealed class Entry(string name, CssProperty? property, CssParsedDeclaration? parsed, string text, bool important)
    {
        public string Name { get; } = name;

        public CssProperty? Property { get; } = property;

        public CssParsedDeclaration? Parsed { get; } = parsed;

        public string Text { get; } = text;

        public bool Important { get; } = important;

        public bool Covers(CssProperty longhand) => Property is not null && Property.Longhands.Contains(longhand);

        public bool Overlaps(Entry other) =>
            Property is null || other.Property is null
                ? Name == other.Name
                : Property.Longhands.Any(other.Property.Longhands.Contains);

        public bool IsCoveredBy(Entry other) =>
            Property is null || other.Property is null
                ? Name == other.Name
                : Property.Longhands.All(other.Property.Longhands.Contains);
    }

    private string _text = "";
    private List<Entry> _entries = [];

    private List<Entry> Entries
    {
        get
        {
            string text = element.GetAttributeValue("style") ?? "";
            if (ReferenceEquals(text, _text))
                return _entries;
            DomBindings.ChargeCss(text);
            var entries = new List<Entry>();
            foreach (CssDeclaration declaration in CssParser.ParseDeclarationList(text, CssLimits.Default, default))
                if (Read(declaration.Name, declaration.Value, declaration.Important) is { } entry)
                    // An important declaration is not overridden by a later one that is not.
                    if (entry.Important || !entries.Exists(e => e.Important && entry.IsCoveredBy(e)))
                        Put(entries, entry);
            _entries = entries;
            _text = text;
            return entries;
        }
    }

    public override int Length => Entries.Sum(entry => entry.Property?.Longhands.Count ?? 1);

    public override string ItemAt(int index)
    {
        foreach (Entry entry in Entries)
        {
            int count = entry.Property?.Longhands.Count ?? 1;
            if (index < count)
                return entry.Property?.Longhands[index].Name ?? entry.Name;
            index -= count;
        }
        return "";
    }

    public override string CssText
    {
        get => CssTextOf(Entries);
        set
        {
            DomBindings.SetAttribute(element, "style", value);
            Write(Entries);
        }
    }

    public override bool IsImportant(string name)
    {
        CssProperty? property = CssProperties.Find(name);
        return property is null
            ? Entries.Exists(entry => entry.Name == name && entry.Important)
            : property.Longhands.All(longhand => Entries.FindLast(entry => entry.Covers(longhand)) is { Important: true });
    }

    public override string Get(string name)
    {
        List<Entry> entries = Entries;
        Heap.Step(entries.Count);
        if (CssProperties.Find(name) is not { } property)
            return entries.Find(entry => entry.Name == name)?.Text ?? "";
        // The declaration of the property itself, unless a later one took a part of it.
        int own = entries.FindLastIndex(entry => entry.Property == property);
        if (own >= 0 && !entries.Skip(own + 1).Any(entry => entry.Overlaps(entries[own])))
            return entries[own].Text;
        return property.IsShorthand ? Joined(property, longhand => ValueOf(entries, longhand)) : ValueOf(entries, property);
    }

    private static string ValueOf(List<Entry> entries, CssProperty longhand)
    {
        if (entries.FindLast(entry => entry.Covers(longhand)) is not { } entry)
            return "";
        if (entry.Property == longhand)
            return entry.Text;
        foreach (CssPropertyValue value in entry.Parsed?.Values ?? [])
            if (value.Property == longhand)
                return SpecifiedValueWriter.Write(value.Value);
        return "";
    }

    public override void Set(string name, string text, bool important)
    {
        if (text.AsSpan().Trim(" \t\n\f\r").IsEmpty)
        {
            Remove(name);
            return;
        }
        DomBindings.ChargeCss(text);
        List<CssComponentValue> value = Trimmed(CssDeclarationParser.Components(text));
        if (!IsValue(value, nested: false))
            return;
        if (Read(name, value, important) is not { } entry)
        {
            string shown = RuntimeIssues.Cut(name);
            Dom.Page.Report(
                PageIssueKind.Css,
                CssProperties.Find(name) is null
                    ? $"Unsupported property {shown}."
                    : $"Unsupported value {shown}: {CssComponentWriter.Write(value, 60)}."
            );
            return;
        }
        List<Entry> entries = [.. Entries];
        Put(entries, entry);
        Write(entries);
    }

    private void Remove(string name)
    {
        List<Entry> entries = [.. Entries];
        CssProperty? property = CssProperties.Find(name);
        var kept = new List<Entry>(entries.Count);
        foreach (Entry entry in entries)
        {
            Heap.Step();
            bool overlaps = property is null
                ? entry.Name == name
                : entry.Property is not null && entry.Property.Longhands.Any(property.Longhands.Contains);
            if (!overlaps)
            {
                kept.Add(entry);
                continue;
            }
            // What is left of a shorthand is written as its longhands.
            foreach (CssPropertyValue value in entry.Parsed?.Values ?? [])
                if (property is not null && !property.Longhands.Contains(value.Property))
                {
                    var parsed = new CssParsedDeclaration(CssDeclarationStatus.Valid, value.Property, [value]);
                    string text = SpecifiedValueWriter.Write(value.Value);
                    kept.Add(new Entry(value.Property.Name, value.Property, parsed, text, entry.Important));
                }
        }
        if (kept.Count != entries.Count || !kept.SequenceEqual(entries))
            Write(kept);
    }

    // Replaces what the declaration covers: in its place when nothing after it matters to it, else at the end.
    private static void Put(List<Entry> entries, Entry entry)
    {
        Heap.Step(1 + entries.Count);
        int at = entries.FindIndex(e => e.Name == entry.Name);
        if (at >= 0 && !entries.Skip(at + 1).Any(entry.Overlaps))
        {
            entries[at] = entry;
            return;
        }
        entries.RemoveAll(e => e.IsCoveredBy(entry));
        entries.Add(entry);
    }

    private void Write(List<Entry> entries)
    {
        _entries = entries;
        _text = CssTextOf(entries);
        DomBindings.SetAttribute(element, "style", _text);
    }

    private static string CssTextOf(List<Entry> entries)
    {
        var text = new StringBuilder();
        foreach (Entry entry in entries)
        {
            Heap.Allocate(2L * (entry.Name.Length + entry.Text.Length + 14));
            if (text.Length > 0)
                text.Append(' ');
            text.Append(entry.Name).Append(": ").Append(entry.Text).Append(entry.Important ? " !important;" : ";");
        }
        return text.ToString();
    }

    // Null for a name or value the subset has not.
    private static Entry? Read(string name, IReadOnlyList<CssComponentValue> value, bool important)
    {
        CssParsedDeclaration parsed = CssDeclarationParser.Parse(name, value);
        switch (parsed.Status)
        {
            case CssDeclarationStatus.Valid:
                string text =
                    parsed.Property!.IsShorthand || parsed.Values is not [{ } single]
                        ? CssComponentWriter.Write(value)
                        : SpecifiedValueWriter.Write(single.Value, value);
                return new Entry(parsed.Property.Name, parsed.Property, parsed, text, important);
            case CssDeclarationStatus.NeedsSubstitution:
                return new Entry(parsed.Property!.Name, parsed.Property, null, CssComponentWriter.Write(value), important);
            case CssDeclarationStatus.Custom or CssDeclarationStatus.Ignored:
                return new Entry(name, null, null, CssComponentWriter.Write(value), important);
            default:
                return null;
        }
    }

    private static List<CssComponentValue> Trimmed(List<CssComponentValue> values)
    {
        int start = 0;
        int end = values.Count;
        while (start < end && values[start] is CssToken { Kind: CssTokenKind.Whitespace })
            start++;
        while (end > start && values[end - 1] is CssToken { Kind: CssTokenKind.Whitespace })
            end--;
        return values[start..end];
    }

    // Whether the text is one declaration's value: nothing in it ends the declaration or breaks the ones after it.
    private static bool IsValue(IReadOnlyList<CssComponentValue> values, bool nested)
    {
        foreach (CssComponentValue value in values)
            switch (value)
            {
                case CssToken { Kind: CssTokenKind.BadString or CssTokenKind.BadUrl }:
                case CssToken { Kind: CssTokenKind.CloseBrace or CssTokenKind.CloseBracket or CssTokenKind.CloseParenthesis }:
                case CssToken { Kind: CssTokenKind.Semicolon } when !nested:
                case CssToken { Kind: CssTokenKind.Delim, Value: "!" } when !nested:
                case CssFunction function when !IsValue(function.Arguments, nested: true):
                case CssSimpleBlock block when !IsValue(block.Contents, nested: true):
                    return false;
            }
        return true;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        foreach (Entry entry in _entries)
            tracer.Add(2 * Heap.ObjectBytes + Heap.StringBytes(entry.Text.Length));
        DomBindings.TraceTree(tracer, element);
    }
}

/// <summary>What <c>getComputedStyle</c> gives: the element's computed style when a property is read; read-only.</summary>
internal sealed class DomComputedStyle(JsObject prototype, DomBindings dom, HtmlElement element, string? pseudo)
    : DomStyleObject(prototype, dom)
{
    public override int Length => Style() is null ? 0 : CssProperties.Longhands.Count;

    public override string ItemAt(int index) => index < Length ? CssProperties.Longhands[index].Name : "";

    public override string CssText
    {
        get => "";
        set => throw ReadOnly("cssText");
    }

    // Null for an element outside the document, or a document no longer shown.
    private ComputedStyle? Style()
    {
        Dom.Realm.Interpreter.RequestCheck();
        return Dom.Page.IsShown && DomBindings.RootOf(element) is HtmlDocument
            ? Dom.Page.Styles.GetComputedStyle(element, pseudo)
            : null;
    }

    public override string Get(string name)
    {
        if (Style() is not { } style)
            return "";
        if (CssProperties.Find(name) is not { } property)
            return style.GetPropertyValue(name);
        return property.IsShorthand ? Joined(property, longhand => Resolved(style, longhand)) : Resolved(style, property);
    }

    // CSSOM §9: the sizes, margins and paddings of an element with a box are the used ones.
    private string Resolved(ComputedStyle style, CssProperty property)
    {
        string computed = style.GetPropertyValue(property.Name);
        // A margin given as a length stands even where the layout could not keep to it.
        if (property.Name.StartsWith("margin", StringComparison.Ordinal) && computed.EndsWith("px", StringComparison.Ordinal))
            return computed;
        if (
            pseudo is null
            && property.Name
                is "width"
                    or "height"
                    or "margin-top"
                    or "margin-right"
                    or "margin-bottom"
                    or "margin-left"
                    or "padding-top"
                    or "padding-right"
                    or "padding-bottom"
                    or "padding-left"
            && Dom.Page.Layout()?.BoxOf(element) is { Kind: BoxKind.Block or BoxKind.Atomic } box
        )
        {
            bool borderBox = style.GetPropertyValue("box-sizing") == "border-box";
            float used = property.Name switch
            {
                "width" => borderBox ? box.Width : box.ContentWidth,
                "height" => borderBox ? box.Height : box.ContentHeight,
                "margin-top" => box.Margin.Top,
                "margin-right" => box.Margin.Right,
                "margin-bottom" => box.Margin.Bottom,
                "margin-left" => box.Margin.Left,
                "padding-top" => box.Padding.Top,
                "padding-right" => box.Padding.Right,
                "padding-bottom" => box.Padding.Bottom,
                _ => box.Padding.Left,
            };
            return ComputedValueWriter.Number(used) + "px";
        }
        return computed;
    }

    public override void Set(string name, string text, bool important) => throw ReadOnly(name);

    private JsException ReadOnly(string name) =>
        Dom.Realm.DomException(
            "NoModificationAllowedError",
            $"Failed to set a named property '{name}' on 'CSSStyleDeclaration': These styles are computed, and therefore the '{name}' property is read-only."
        );

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        DomBindings.TraceTree(tracer, element);
    }
}
