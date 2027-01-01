using System.Buffers;
using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// When the document last changed in what each kind of live collection reads, so that a loop over one that writes styles,
// text or data to its elements does not collect it again at every step; and the document's elements by id, its labels by
// control and the names that hide a form's own members.
internal sealed partial class DomBindings
{
    // The class names asked for whose changes are followed; past these the lists asked for are collected again once.
    private const int MaxFollowedClasses = 4096;

    private static readonly SearchValues<char> StyleBreaks = SearchValues.Create(" \t\n\f\r;:,()");

    private long _changes;
    private readonly Dictionary<string, long> _followedClasses;
    private readonly StringComparison _classNames;

    // Null until an id is first asked for, and while a mutation is under way: a script stopped in the middle of one then
    // leaves no index rather than a wrong one.
    private Dictionary<string, IdEntry>? _ids;

    private readonly Dictionary<HtmlElement, List<HtmlNode>> _labels = new(ReferenceEqualityComparer.Instance);
    private long _labelsVersion = -1;

    private readonly HashSet<string> _namesOverMembers = new(StringComparer.Ordinal);

    // The change that last put in or took out a node, one that did so with an element, and one of either kind or of an
    // attribute that names an element or ties it to another.
    public long NodeVersion { get; private set; }

    public long ElementVersion { get; private set; }

    public long NameVersion { get; private set; }

    // The attached elements with an id: how many, and which one it is when it is known to be alone.
    private readonly record struct IdEntry(HtmlElement? Only, int Count);

    private void TreeChanged(HtmlNode child)
    {
        NodeVersion = ++_changes;
        if (child is not HtmlElement)
            return;
        ElementVersion = NameVersion = _changes;
        if (_labels.Count > 0)
            _labels.Clear();
    }

    private void AttributeChanged(HtmlElement element, string name, string? oldValue, string? value)
    {
        if (value is null)
            WrapperOf(element)?.AttributeMap?.Gone(name, oldValue);
        switch (name.ToLowerInvariant())
        {
            case "id" or "name":
                NameVersion = ++_changes;
                RememberName(element);
                break;
            case "type" or "form" or "for":
                NameVersion = ++_changes;
                if (
                    name.Equals("type", StringComparison.OrdinalIgnoreCase)
                    && "password".Equals(oldValue, StringComparison.OrdinalIgnoreCase)
                )
                    PasswordMark.Set(element);
                break;
            case "href":
                _changes++;
                break;
            case "class":
                ClassesChanged(oldValue ?? "", value ?? "");
                break;
            case "style" when value is not null:
                ChargeStyle(value);
                break;
        }
    }

    // The memory a style attribute's parsed declarations take in the style engine, about, so that the live heap, which
    // counts them, is measured in time.
    private static void ChargeStyle(string text)
    {
        Heap.StepText(text.Length);
        Heap.Allocate(128L * text.AsSpan().CountAny(StyleBreaks));
    }

    // When an element with one of the classes last came, went, gained the class or lost it.
    private long ClassVersion(string[] names)
    {
        long version = ElementVersion;
        foreach (string name in names)
        {
            if (!_followedClasses.TryGetValue(name, out long changed))
            {
                if (_followedClasses.Count >= MaxFollowedClasses)
                    _followedClasses.Clear();
                Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(name.Length));
                _followedClasses[name] = changed = ++_changes;
            }
            version = Math.Max(version, changed);
        }
        return version;
    }

    private void ClassesChanged(string before, string after)
    {
        if (_followedClasses.Count == 0)
            return;
        var seen = new HashSet<string>(_followedClasses.Comparer);
        MarkMissing(before, after, seen);
        MarkMissing(after, before, seen);
    }

    // Marks the followed classes one attribute value has and the other has not.
    private void MarkMissing(string classes, string others, HashSet<string> seen)
    {
        Heap.StepText(classes.Length);
        var followed = _followedClasses.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (Range range in classes.AsSpan().SplitAny(AsciiWhitespace))
        {
            if (
                range.Start.Value == range.End.Value
                || !followed.TryGetValue(classes.AsSpan(range), out string? name, out _)
                || !seen.Add(name)
            )
                continue;
            Heap.Step(1 + (others.Length >> 8));
            if (!ClassSelector.ContainsWord(others, name, _classNames))
                _followedClasses[name] = ++_changes;
        }
    }

    // Ids.

    // The first element of the document, in document order, with an id.
    internal static HtmlElement? ById(HtmlDocument document, string id) =>
        document.RuntimeData is DomNode { Dom: var dom } && ReferenceEquals(dom.Document, document)
            ? dom.ById(id)
            : Elements(document).FirstOrDefault(element => element.GetAttributeValue("id") == id);

    // The element that another one of the page names by its id: one of the same tree.
    internal static HtmlElement? NamedBeside(HtmlElement element, string id) =>
        RootOf(element) switch
        {
            HtmlDocument { Inert: null } document => ById(document, id),
            HtmlShadowRoot tree when id.Length > 0 && IsInPage(tree) => Elements(tree)
                .FirstOrDefault(other => other.GetAttributeValue("id") == id),
            _ => null,
        };

    private HtmlElement? ById(string id)
    {
        if (id.Length == 0 || !Ids.TryGetValue(id, out IdEntry entry))
            return null;
        if (entry.Only is { } only)
            return only;
        HtmlElement first = Elements(Document).First(element => element.GetAttributeValue("id") == id);
        if (entry.Count == 1)
            Ids[id] = new IdEntry(first, 1);
        return first;
    }

    private Dictionary<string, IdEntry> Ids
    {
        get
        {
            if (_ids is { } known)
                return known;
            var ids = new Dictionary<string, IdEntry>(StringComparer.Ordinal);
            foreach (HtmlElement element in Elements(Document))
            {
                AddId(ids, element, element.GetAttributeValue("id"));
                // Those of a mutation that was stopped in the middle.
                if (IsNamedOnWindow(element) && element.GetAttributeValue("name") is { Length: > 0 } name)
                    RememberWindowName(name);
            }
            return _ids = ids;
        }
    }

    // The index for one mutation to bring up to date, and back.
    private Dictionary<string, IdEntry>? TakeIds()
    {
        Dictionary<string, IdEntry>? ids = _ids;
        _ids = null;
        return ids;
    }

    private void GiveIds(Dictionary<string, IdEntry>? ids) => _ids ??= ids;

    private static void AddId(Dictionary<string, IdEntry> ids, HtmlElement element, string? id)
    {
        if (id is not { Length: > 0 })
            return;
        ref IdEntry entry = ref CollectionsMarshal.GetValueRefOrAddDefault(ids, id, out bool known);
        if (!known)
            Heap.Allocate(Heap.ObjectBytes);
        entry = entry.Count == 0 ? new IdEntry(element, 1) : new IdEntry(null, entry.Count + 1);
    }

    private static void RemoveId(Dictionary<string, IdEntry> ids, string? id)
    {
        if (id is not { Length: > 0 } || !ids.TryGetValue(id, out IdEntry entry))
            return;
        if (entry.Count == 1)
            ids.Remove(id);
        else
            ids[id] = new IdEntry(null, entry.Count - 1);
    }

    // The one element a selector that is an id alone finds under a node; false when only a walk can tell.
    private bool TryById(HtmlNode root, CssSelector selector, bool first, out HtmlElement? found)
    {
        found = null;
        if (
            selector.Selectors is not [{ SelectsElements: true, Compounds: [[IdSelector { Id: var id }]] }]
            || !IsInDocument(root)
            || root.OwnerDocument is { IsQuirksMode: true }
            || root is HtmlDocument { IsQuirksMode: true }
        )
            return false;
        bool isDocument = root is HtmlDocument;
        if (Ids.GetValueOrDefault(id).Count > 1 && !(first && isDocument))
            return false;
        found = ById(id);
        if (isDocument || found is null)
            return true;
        for (HtmlNode? node = found.ParentNode; node is not null; node = node.ParentNode)
        {
            Heap.Step();
            if (ReferenceEquals(node, root))
                return true;
        }
        found = null;
        return true;
    }

    // Labels.

    // The control a label is for: the one its for attribute names, else the first in it.
    internal static HtmlElement? ControlOf(HtmlElement label)
    {
        if (label.GetAttributeValue("for") is { } id)
            return NamedBeside(label, id) is { } named && IsLabelable(named) ? named : null;
        return Elements(label).FirstOrDefault(IsLabelable);
    }

    internal static bool IsLabelable(HtmlElement element) =>
        element.LocalName is "button" or "meter" or "output" or "progress" or "select" or "textarea"
        || element.LocalName == "input" && InputType(element) != "hidden"
        || element.IsFormAssociated;

    // A control's labels in document order. The attached ones are found for all controls at once.
    private List<HtmlNode> LabelsOf(HtmlElement control)
    {
        HtmlNode root = RootOf(control);
        if (root is not HtmlDocument)
            return Collect(root, e => e.LocalName == "label" && ReferenceEquals(ControlOf(e), control));
        if (_labelsVersion != NameVersion)
        {
            _labels.Clear();
            foreach (HtmlElement label in Elements(root))
            {
                if (label.LocalName != "label" || ControlOf(label) is not { } labelled)
                    continue;
                Heap.Allocate(Heap.ObjectBytes);
                if (!_labels.TryGetValue(labelled, out List<HtmlNode>? labels))
                    _labels[labelled] = labels = [];
                labels.Add(label);
            }
            _labelsVersion = NameVersion;
        }
        return _labels.TryGetValue(control, out List<HtmlNode>? found) ? [.. found] : [];
    }

    // Names.

    // A control's name comes before the form's own member of that name. Few pages have such a name, and only for these is
    // the form's list of controls looked at when a script reads a member the form has anyway.
    private bool MayHideMember(string name) => _namesOverMembers.Contains(name);

    // The contents of a template are looked at when a script first reaches them.
    private void RememberNames(HtmlNode root)
    {
        foreach (HtmlElement element in Elements(root))
            RememberName(element);
    }

    private void RememberName(HtmlElement element)
    {
        if (IsNamedOnWindow(element) && element.GetAttributeValue("name") is { Length: > 0 } own)
            RememberWindowName(own);
        if (!IsListed(element) && element.LocalName != "img")
            return;
        Remember(element.GetAttributeValue("id"));
        Remember(element.GetAttributeValue("name"));
        void Remember(string? name)
        {
            if (name is { Length: > 0 and <= 64 } && _elementPrototypes["form"].HasProperty(name))
                _namesOverMembers.Add(name);
        }
    }

    // The names that the elements known to the window by them ever had, so that most names a script asks for are known to be no
    // element's without a walk; null once they are too many.
    private HashSet<string>? _windowNames = new(StringComparer.Ordinal);

    private const int MaxWindowNames = 4096;

    private static bool IsNamedOnWindow(HtmlElement element) => element.LocalName is "embed" or "form" or "img" or "object";

    private void RememberWindowName(string name)
    {
        if (_windowNames is null || _windowNames.Contains(name))
            return;
        if (_windowNames.Count == MaxWindowNames)
        {
            _windowNames = null;
            return;
        }
        Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(name.Length));
        _windowNames.Add(name);
    }

    // Whether an element of the document may stand for a name on the window.
    internal bool MayBeNamed(string name) => Ids.ContainsKey(name) || _windowNames?.Contains(name) != false;

    private void TraceLookups(HeapTracer tracer)
    {
        foreach (string name in _windowNames ?? [])
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.VisitReference(name);
        }
        tracer.Add((long)(_ids?.Count ?? 0) * Heap.ObjectBytes);
        tracer.Add((long)_labels.Count * (Heap.ObjectBytes + Heap.HeaderBytes));
        foreach (string name in _followedClasses.Keys)
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.VisitReference(name);
        }
    }
}
