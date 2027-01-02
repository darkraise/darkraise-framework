using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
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

    // The CSS property of a name in camel case; null for any other name.
    internal static string? CssNameOf(string name) => name.Contains('-') ? null : Names.GetValueOrDefault(name);

    // The rule whose declarations these are, for a script.
    public virtual JsValue ParentRule => JsValue.Null;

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

    // Counts the characters of one text as it grows, and refuses one longer than a string may be.
    protected static Action<int> TextMeter()
    {
        long length = 0;
        return count =>
        {
            length += count;
            if (length > Realm.MaxStringLength)
                throw JsException.Range("Invalid string length");
            Heap.Allocate(2L * count);
            Heap.StepText(count);
        };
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

    // The declarations' names by index.
    public override bool MayHaveIndices => true;

    public override void CollectOwnKeys(List<PropertyKey> keys)
    {
        OrderKeys(keys, Enumerable.Range(0, Length).Select(i => (uint)i), null);
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (key.TryGetIndex(out uint index))
        {
            string item = index < int.MaxValue ? ItemAt((int)index) : "";
            descriptor = PropertyDescriptor.Data(item, PropertyFlags.Enumerable | PropertyFlags.Configurable);
            return item.Length > 0;
        }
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
        if (key.TryGetIndex(out _))
            return false;
        if (Names.TryGetValue(key.Name, out string? name))
        {
            Set(name, descriptor.Value.IsNull ? "" : DomBindings.Text(dom.Realm, descriptor.Value), important: false);
            return true;
        }
        if (!base.TryGetOwnProperty(key, out _) && Prototype?.HasProperty(key) != true)
            dom.Page.Report(PageIssueKind.Css, $"Unsupported property {RuntimeIssues.Cut(Dashed(key.Name))}.");
        return base.DefineOwnProperty(key, descriptor);
    }

    public override bool Delete(in PropertyKey key) => !key.IsSymbol && Names.ContainsKey(key.Name) ? false : base.Delete(key);
}

/// <summary>The declarations of an element's <c>style</c> attribute or of a rule, which every change writes back.</summary>
internal sealed class DomStyle(JsObject prototype, DomBindings dom, StyleHome home) : DomStyleObject(prototype, dom)
{
    // One declaration: a longhand, a custom property or one read without effect. Shared is the text, with var(), of the
    // shorthand that set a longhand whose own value is not known.
    private sealed class Entry(string name, CssProperty? property, CssValue? value, string? text, bool important, Shared? shared)
    {
        private string? _text = text;

        public string Name { get; } = name;

        public CssProperty? Property { get; } = property;

        public CssValue? Value { get; } = value;

        public bool Important { get; } = important;

        public Shared? Shared { get; } = shared;

        public bool IsSameAs(Entry other) =>
            Important == other.Important && Shared?.Text == other.Shared?.Text && Text == other.Text;

        // As Chrome writes it; empty for a longhand set by a shorthand with var().
        public string Text => _text ??= Value is null ? "" : CssValueWriter.Write(Property!, Value, null);

        public int Length => _text?.Length ?? 0;
    }

    private sealed class Shared(CssProperty shorthand, string text)
    {
        public CssProperty Shorthand { get; } = shorthand;

        public string Text { get; } = text;
    }

    // For each longhand, the shorthands a declaration block is written with, the ones that set the most first.
    private static readonly Dictionary<CssProperty, CssProperty[]> Shorthands = CssProperties
        .Names.Select(name => CssProperties.Find(name)!)
        .Distinct()
        .Where(p => p.IsShorthand)
        .SelectMany(p => p.Longhands.Select(longhand => (Longhand: longhand, Shorthand: p)))
        .GroupBy(pair => pair.Longhand)
        .ToDictionary(
            group => group.Key,
            group => (CssProperty[])[.. group.Select(p => p.Shorthand).OrderByDescending(p => p.Longhands.Count)]
        );

    private string _text = "";
    private List<Entry> _entries = [];

    private List<Entry> Entries
    {
        get
        {
            string text = home.Text;
            if (ReferenceEquals(text, _text))
                return _entries;
            DomBindings.ChargeCss(text);
            _entries = Parse(text);
            _text = text;
            return _entries;
        }
    }

    // A later declaration of a property takes the place at the end; an important one is only replaced by another.
    private List<Entry> Parse(string text) =>
        Parse(CssParser.ParseDeclarationList(text, CssLimits.Default, default), home.IsQuirky);

    private static List<Entry> Parse(IReadOnlyList<CssDeclaration> declarations, bool isQuirky)
    {
        var last = new Dictionary<string, (Entry Entry, int Order)>(StringComparer.Ordinal);
        int order = 0;
        foreach (CssDeclaration declaration in declarations)
        foreach (Entry entry in Read(declaration.Name, declaration.Value, declaration.Important, isQuirky))
            if (entry.Important || !last.TryGetValue(entry.Name, out var earlier) || !earlier.Entry.Important)
                last[entry.Name] = (entry, order++);
        Heap.Step(order);
        // The important ones stand behind the others.
        return [.. last.Values.OrderBy(item => item.Entry.Important).ThenBy(item => item.Order).Select(item => item.Entry)];
    }

    // Declarations as Chrome writes them.
    internal static string TextOf(IReadOnlyList<CssDeclaration> declarations, bool isQuirky) =>
        CssTextOf(Parse(declarations, isQuirky));

    public override JsValue ParentRule => home.Rule;

    public override int Length => Entries.Count;

    public override string ItemAt(int index) => index < Entries.Count ? Entries[index].Name : "";

    public override string CssText
    {
        get => CssTextOf(Entries);
        set
        {
            DomBindings.ChargeCss(value);
            Write(Parse(value));
        }
    }

    public override bool IsImportant(string name) =>
        CssProperties.Find(name) is { } property
            ? property.Longhands.All(longhand => Find(longhand.Name) is { Important: true })
            : Find(name) is { Important: true };

    private Entry? Find(string name)
    {
        List<Entry> entries = Entries;
        Heap.Step(entries.Count);
        return entries.Find(entry => entry.Name == name);
    }

    public override string Get(string name)
    {
        if (CssProperties.Find(name) is not { IsShorthand: true } shorthand)
            return Find(CssProperties.Find(name)?.Name ?? name)?.Text ?? "";
        var longhands = new Entry[shorthand.Longhands.Count];
        for (int i = 0; i < longhands.Length; i++)
        {
            if (Find(shorthand.Longhands[i].Name) is not { } entry)
                return "";
            longhands[i] = entry;
        }
        return TextOf(shorthand, longhands);
    }

    // The shorthand's text from its longhands; empty when it cannot say them all at once.
    private static string TextOf(CssProperty shorthand, Entry[] longhands)
    {
        if (Array.Exists(longhands, entry => entry.Important != longhands[0].Important))
            return "";
        if (Array.Exists(longhands, entry => entry.Value is null))
            return
                longhands[0].Shared is { } shared
                && shared.Shorthand == shorthand
                && Array.TrueForAll(longhands, entry => entry.Shared == shared)
                ? shared.Text
                : "";
        // The writer asks for each longhand once, in the shorthand's order, which is theirs.
        int next = 0;
        return CssShorthandWriter.Write(shorthand, _ => longhands[next++].Value!, null, TextMeter());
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
        List<Entry> set = Read(name, value, important, home.IsQuirky);
        if (set.Count == 0)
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
        // Setting what is set already is no change, or an observer of the style that sets it would hear itself for ever.
        List<Entry> entries = [.. Entries];
        HashSet<string>? overridden = OverriddenIn(entries, set);
        if (overridden is null && set.TrueForAll(entry => Find(entry.Name) is { } known && known.IsSameAs(entry)))
            return;
        if (overridden is not null)
            entries.RemoveAll(entry => overridden.Contains(entry.Name));
        if (CssProperties.Find(name) is { } shorthand)
            entries.RemoveAll(entry => IsLogicalPart(shorthand, entry));
        // A shorthand with var() sets every longhand it has, so it is kept in the order it was set.
        if (set[0].Shared is not null)
            entries.RemoveAll(entry => set.Exists(e => e.Name == entry.Name));
        foreach (Entry entry in set)
        {
            Heap.Step(1 + entries.Count);
            int at = entries.FindIndex(e => e.Name == entry.Name);
            if (at < 0)
                entries.Add(entry);
            else
                entries[at] = entry;
        }
        Write(entries);
    }

    // CSSOM §6.6.1, "set a CSS declaration": the ones of set that stand before a declaration that may set the same side in the
    // other form, logical or physical. In place they would not win.
    private static HashSet<string>? OverriddenIn(List<Entry> entries, List<Entry> set)
    {
        HashSet<string>? overridden = null;
        foreach (Entry entry in set)
        {
            if (entry.Property is not { Group: { } group } property)
                continue;
            Heap.Step(1 + entries.Count);
            int at = entries.FindIndex(e => e.Name == entry.Name);
            if (at >= 0 && entries.FindIndex(at + 1, e => IsOtherForm(e, group, property.IsLogical)) >= 0)
                (overridden ??= new(StringComparer.Ordinal)).Add(entry.Name);
        }
        return overridden;
    }

    // "all" is made of the physical longhands alone, but leaves nothing of the logical ones either.
    private static bool IsLogicalPart(CssProperty shorthand, Entry entry) =>
        shorthand.Name == "all" && entry.Property is { IsLogical: true };

    private static bool IsOtherForm(Entry entry, string group, bool isLogical) =>
        entry.Property is { } property && property.Group == group && property.IsLogical != isLogical;

    private void Remove(string name)
    {
        List<Entry> entries = Entries;
        CssProperty? property = CssProperties.Find(name);
        Heap.Step(entries.Count);
        bool Removes(Entry entry) =>
            property is null
                ? entry.Name == name
                : property.Longhands.Contains(entry.Property!) || IsLogicalPart(property, entry);
        // What is left of a shorthand with var() cannot be written.
        HashSet<Shared?> split = [.. entries.Where(Removes).Select(entry => entry.Shared)];
        split.Remove(null);
        List<Entry> kept = [.. entries.Where(entry => !Removes(entry) && !split.Contains(entry.Shared))];
        if (kept.Count != entries.Count)
            Write(kept);
    }

    private void Write(List<Entry> entries)
    {
        _entries = entries;
        _text = CssTextOf(entries);
        home.Write(_text);
    }

    // CSSOM §6.6.1: longhands are written as a shorthand that holds them all.
    private static string CssTextOf(List<Entry> entries)
    {
        var text = new StringBuilder();
        var longhands = new Dictionary<CssProperty, (Entry Entry, int Index)>();
        var shares = new Dictionary<Shared, int>();
        for (int i = 0; i < entries.Count; i++)
        {
            Entry entry = entries[i];
            if (entry.Property is not null)
                longhands[entry.Property] = (entry, i);
            if (entry.Shared is { } shared)
                shares[shared] = shares.GetValueOrDefault(shared) + 1;
        }
        var written = new HashSet<CssProperty>();
        // A shorthand with var() that another declaration took a part of goes before that one, and behind what stood before both.
        Dictionary<int, List<Entry>>? split = null;
        foreach (Entry entry in entries)
            if (
                entry.Shared is { } shared
                && shares.TryGetValue(shared, out int count)
                && count < shared.Shorthand.Longhands.Count
            )
            {
                Heap.Step(shared.Shorthand.Longhands.Count);
                int first = shared.Shorthand.Longhands.Min(longhand =>
                    longhands.TryGetValue(longhand, out (Entry Entry, int Index) known) ? known.Index : int.MaxValue
                );
                (CollectionsMarshal.GetValueRefOrAddDefault(split ??= [], first, out _) ??= []).Add(entry);
                shares.Remove(shared);
            }
        for (int i = 0; i < entries.Count; i++)
        {
            Entry entry = entries[i];
            foreach (Entry parted in split?.GetValueOrDefault(i) ?? [])
                Declare(text, parted.Shared!.Shorthand.Name, parted.Shared.Text, parted.Important);
            Heap.Step();
            if (entry.Shared is { } shared)
            {
                if (shares.Remove(shared))
                    Declare(text, shared.Shorthand.Name, shared.Text, entry.Important);
            }
            else if (entry.Property is not { } property)
                Declare(text, entry.Name, entry.Text, entry.Important);
            else if (!written.Contains(property) && !DeclareShorthand(text, property, entries, longhands, written))
                Declare(text, entry.Name, entry.Text, entry.Important);
        }
        return text.ToString();
    }

    private static bool DeclareShorthand(
        StringBuilder text,
        CssProperty property,
        List<Entry> entries,
        Dictionary<CssProperty, (Entry Entry, int Index)> longhands,
        HashSet<CssProperty> written
    )
    {
        foreach (CssProperty shorthand in Shorthands.GetValueOrDefault(property) ?? [])
        {
            if (!shorthand.Longhands.All(longhand => longhands.ContainsKey(longhand) && !written.Contains(longhand)))
                continue;
            Heap.Step(shorthand.Longhands.Count);
            if (IsInterrupted(shorthand, entries, longhands))
                continue;
            string value = TextOf(shorthand, [.. shorthand.Longhands.Select(longhand => longhands[longhand].Entry)]);
            if (value.Length == 0)
                continue;
            Declare(text, shorthand.Name, value, longhands[property].Entry.Important);
            written.UnionWith(shorthand.Longhands);
            return true;
        }
        return false;
    }

    // Whether a declaration of the other form, logical or physical, stands between the longhands of a shorthand: written
    // together they would come before it, and one of them that wins now would not.
    private static bool IsInterrupted(
        CssProperty shorthand,
        List<Entry> entries,
        Dictionary<CssProperty, (Entry Entry, int Index)> longhands
    )
    {
        int first = entries.Count;
        int last = 0;
        bool hasSides = false;
        foreach (CssProperty longhand in shorthand.Longhands)
        {
            hasSides |= longhand.Group is not null;
            int index = longhands[longhand].Index;
            (first, last) = (Math.Min(first, index), Math.Max(last, index));
        }
        if (!hasSides)
            return false;
        Heap.Step(1 + last - first);
        for (int i = first + 1; i < last; i++)
            if (
                entries[i].Property is { Group: { } group } other
                && other.IsLogical != shorthand.Longhands[0].IsLogical
                && shorthand.Longhands.Any(longhand => longhand.Group == group)
            )
                return true;
        return false;
    }

    private static void Declare(StringBuilder text, string name, string value, bool important)
    {
        Heap.Allocate(2L * (name.Length + value.Length + 14));
        if (text.Length > 0)
            text.Append(' ');
        text.Append(name).Append(": ").Append(value).Append(important ? " !important;" : ";");
    }

    // The declarations a name and value stand for, none for a name or value the subset has not.
    private static List<Entry> Read(string name, IReadOnlyList<CssComponentValue> value, bool important, bool isQuirky)
    {
        CssParsedDeclaration parsed = CssDeclarationParser.Parse(name, value);
        if (isQuirky && parsed.Status == CssDeclarationStatus.Invalid && QuirkyValues.Read(name, value) is { } quirky)
            parsed = CssDeclarationParser.Parse(name, quirky);
        switch (parsed.Status)
        {
            case CssDeclarationStatus.Valid:
                // A keyword is given back as itself where it stands for another (overlay for auto).
                string? keyword =
                    parsed.Values is [{ Value: CssKeyword }] && value is [CssToken { Kind: CssTokenKind.Ident } word]
                        ? CssValueReader.Lower(word.Value)
                        : null;
                return [.. parsed.Values.Select(v => new Entry(v.Property.Name, v.Property, v.Value, keyword, important, null))];
            case CssDeclarationStatus.NeedsSubstitution:
                string text = CssComponentWriter.Write(value);
                CssProperty property = parsed.Property!;
                if (!property.IsShorthand)
                    return [new Entry(property.Name, property, null, text, important, null)];
                var shared = new Shared(property, text);
                return [.. property.Longhands.Select(l => new Entry(l.Name, l, null, null, important, shared))];
            case CssDeclarationStatus.Custom or CssDeclarationStatus.Ignored:
                return [new Entry(name, null, null, CssComponentWriter.Write(value), important, null)];
            default:
                return [];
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
            tracer.Add(2 * Heap.ObjectBytes + Heap.StringBytes(entry.Length + (entry.Shared?.Text.Length ?? 0)));
        home.Trace(tracer);
    }
}

/// <summary>What <c>getComputedStyle</c> gives: the element's computed style when a property is read; read-only.</summary>
internal sealed class DomComputedStyle(JsObject prototype, DomBindings dom, HtmlElement element, string? pseudo)
    : DomStyleObject(prototype, dom)
{
    public override int Length => Style() is null ? 0 : CssProperties.Longhands.Length;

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
        return Dom.Page.IsShown && DomBindings.IsInPage(element) ? Dom.Page.StyleOf(element, pseudo) : null;
    }

    public override string Get(string name)
    {
        if (Style() is not { } style)
            return "";
        if (CssProperties.Find(name) is not { } property)
            return style.GetPropertyValue(name);
        if (!property.IsShorthand)
            return CssValueWriter.Write(property, Used(style, property.In(style.Flow)), style);
        // Chrome writes the tracks of the template itself here, and the used ones where it has none.
        bool template = property.Name == "grid-template";
        return CssShorthandWriter.Write(
            property,
            longhand =>
                template && style.Get(longhand) != CssKeyword.None ? style.Get(longhand) : Used(style, longhand.In(style.Flow)),
            style,
            TextMeter()
        );
    }

    // CSSOM §9's resolved value: the used one where the element's box has it, else the computed one.
    private CssValue Used(ComputedStyle style, CssProperty property)
    {
        CssValue computed = style.Get(property);
        // An automatic minimum size is one of a flex or grid item's alone (CSS Sizing 3 §3.2.2).
        if (property.Name is "min-width" or "min-height" && computed is CssKeyword { Name: "auto" })
            return IsItem() ? computed : Px(0);
        if (pseudo is not null)
            return computed;
        switch (property.Name)
        {
            // A margin given as a length stands even where the layout could not keep to it.
            case "margin-top"
            or "margin-right"
            or "margin-bottom"
            or "margin-left" when computed is CssNumericLiteral { Unit: CssUnit.Px }:
                return computed;
            case "width"
            or "height"
            or "margin-top"
            or "margin-right"
            or "margin-bottom"
            or "margin-left"
            or "padding-top"
            or "padding-right"
            or "padding-bottom"
            or "padding-left":
                return Box() is { Kind: BoxKind.Block or BoxKind.Atomic } sized ? Px(Extent(sized, property.Name)) : computed;
            case "top" or "right" or "bottom" or "left" when style.PositionScheme() is not ("static" or "sticky"):
                return Box()?.Insets is { } insets ? Px(Side(insets, property.Name)) : computed;
            case "grid-template-columns" when style.IsGridContainer():
                return Box()?.Tracks is { } columns ? Tracks(computed, columns.Columns) : computed;
            case "grid-template-rows" when style.IsGridContainer():
                return Box()?.Tracks is { } rows ? Tracks(computed, rows.Rows) : computed;
            case "transform" when computed is CssValueList:
                if (Box() is { } transformed)
                    return Matrix(style, transformed.Width, transformed.Height);
                return ShapeReference() is { } of ? Matrix(style, of.X, of.Y) : CssKeyword.None;
            // The style sheet of an svg's shapes starts at 0 0.
            case "transform-origin" when !style.IsDeclared(property) && ShapeReference() is not null:
                return new CssValueList([Px(0), Px(0), Px(0)], CssSeparator.Space);
            case "transform-origin" when computed is CssValueList { Items: [CssNumeric x, CssNumeric y, var z] }:
                return (Box() is { } box ? new Vector2(box.Width, box.Height) : ShapeReference()) is { } size
                    ? new CssValueList(
                        [Px((float)x.Resolve(style.Lengths, size.X)), Px((float)y.Resolve(style.Lengths, size.Y)), z],
                        CssSeparator.Space
                    )
                    : computed;
            default:
                return computed;
        }
    }

    private bool IsItem() =>
        pseudo is null
        && FlatTree.Parent(element) is { } parent
        && Dom.Page.StyleOf(parent, null)?.BlockifiesChildren == true
        && Box() is { IsOutOfFlow: false };

    private LayoutBox? Box() => Dom.Page.Layout()?.BoxOf(element);

    // What percentages of the transform of an svg's shape are of; null for any other element.
    private Vector2? ShapeReference() =>
        Dom.Page.Layout() is { } layout && layout.SvgAround(element) is { } svg
            ? layout.DrawingOf(svg)?.ReferenceOf(element)
            : null;

    private static CssNumericLiteral Px(float value) => CssNumeric.Px(value);

    private static float Extent(LayoutBox box, string property)
    {
        bool borderBox = box.Style.IsBorderBox();
        return property switch
        {
            "width" => borderBox ? box.Width : box.ContentWidth,
            "height" => borderBox ? box.Height : box.ContentHeight,
            _ => Side(property[0] == 'm' ? box.Margin : box.Padding, property[(property.IndexOf('-') + 1)..]),
        };
    }

    private static float Side(BoxEdges edges, string side) =>
        side switch
        {
            "top" => edges.Top,
            "right" => edges.Right,
            "bottom" => edges.Bottom,
            _ => edges.Left,
        };

    private static CssFunctionValue Matrix(ComputedStyle style, float width, float height)
    {
        Matrix3x2 m = style.TransformList(width, height);
        return new CssFunctionValue(
            "matrix",
            [.. new[] { m.M11, m.M12, m.M21, m.M22, m.M31, m.M32 }.Select(part => CssNumeric.Number(part))]
        );
    }

    // The tracks as laid out, with the template's line names between them.
    // A subgrid's own names, one list for each of its lines.
    private static CssValueList Lines(CssValueList template, int count)
    {
        Action<int> meter = TextMeter();
        Heap.Allocate((long)IntPtr.Size * count);
        long written = template
            .Items.OfType<CssFunctionValue>()
            .Where(repeat => repeat.Arguments[0] is CssNumericLiteral)
            .Sum(repeat => (long)Times(repeat) * Repeated(repeat).Count);
        written += template.Items.Count(item => item is CssLineNames);
        var lines = new List<CssValue> { CssKeyword.Of("subgrid") };
        foreach (CssValue item in template.Items)
        {
            if (item is CssLineNames)
                Add(item);
            else if (item is CssFunctionValue repeat)
            {
                long times =
                    repeat.Arguments[0] is CssNumericLiteral
                        ? Times(repeat)
                        : Math.Max(0, count - written) / Repeated(repeat).Count;
                for (int i = 0; i < times && lines.Count <= count; i++)
                    foreach (CssValue part in Repeated(repeat))
                        Add(part);
            }
        }
        while (lines.Count <= count)
            Add(NoNames);
        return new CssValueList(lines, CssSeparator.Space);

        static int Times(CssFunctionValue repeat) => (int)((CssNumericLiteral)repeat.Arguments[0]).Value;

        static IReadOnlyList<CssValue> Repeated(CssFunctionValue repeat) => ((CssValueList)repeat.Arguments[1]).Items;

        void Add(CssValue names)
        {
            if (lines.Count > count)
                return;
            Heap.Step(1);
            meter(2);
            foreach (string name in ((CssLineNames)names).Names)
                meter(name.Length + 1);
            lines.Add(names);
        }
    }

    private static readonly CssLineNames NoNames = new([]);

    private static CssValue Tracks(CssValue template, UsedTracks used)
    {
        Heap.Step(used.Sizes.Length);
        bool isSubgrid = template is CssValueList { Items: [CssKeyword { Name: "subgrid" }, ..] };
        if (used.Sizes.Length == 0)
            return isSubgrid ? CssKeyword.None : template;
        if (isSubgrid && used.IsSubgrid)
            return Lines((CssValueList)template, used.Sizes.Length + 1);
        Action<int> meter = TextMeter();
        var names = new Dictionary<int, List<string>>();
        int line = used.First;
        foreach (CssValue item in isSubgrid ? [] : (template as CssValueList)?.Items ?? [])
        {
            if (item is not CssFunctionValue { Name: "repeat" } repeat)
            {
                Add(item);
                continue;
            }
            int count = repeat.Arguments[0] is CssNumericLiteral times ? (int)times.Value : used.Repetitions;
            for (int i = 0; i < count && line < used.Sizes.Length; i++)
                foreach (CssValue part in ((CssValueList)repeat.Arguments[1]).Items)
                    Add(part);
        }
        var tracks = new List<CssValue>(used.Sizes.Length + names.Count);
        for (int i = 0; i <= used.Sizes.Length; i++)
        {
            if (names.TryGetValue(i, out List<string>? at))
                tracks.Add(new CssLineNames(at));
            if (i < used.Sizes.Length)
                tracks.Add(Px(used.Sizes[i]));
        }
        return new CssValueList(tracks, CssSeparator.Space);

        void Add(CssValue part)
        {
            if (part is not CssLineNames { Names: var written })
            {
                line++;
                return;
            }
            // Repeated tracks repeat their names, in the list and in the text written from it.
            Heap.Step(written.Count);
            Heap.Allocate((2L * Heap.ObjectBytes) + ((long)IntPtr.Size * written.Count));
            foreach (string name in written)
                meter(name.Length + 1);
            if (!names.TryGetValue(line, out List<string>? here))
                names[line] = here = [];
            here.AddRange(written);
        }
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
