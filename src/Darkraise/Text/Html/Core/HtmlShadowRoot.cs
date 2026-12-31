namespace Darkraise.Text.Html.Core;

/// <summary>
/// The root of an element's shadow tree (DOM §4.8). It has no parent: <see cref="Host"/> is the element it is shown in, and what
/// follows <see cref="HtmlNode.ParentNode"/> stays inside its own tree.
/// </summary>
internal sealed class HtmlShadowRoot : HtmlDocumentFragment
{
    private Dictionary<string, HtmlElement>? _slots;
    private Dictionary<HtmlElement, List<HtmlNode>>? _assigned;
    private Dictionary<HtmlNode, (HtmlElement Slot, int Index)>? _places;

    // The nodes a script gave each slot, where it assigns them itself.
    private Dictionary<HtmlElement, HtmlNode[]>? _manual;
    private Dictionary<HtmlNode, HtmlElement>? _manualSlots;

    // The slots known before the last one came or went, and how many nodes were looked at to know those of now.
    private Dictionary<string, HtmlElement>? _slotsBefore;
    private int _slotSteps;

    internal HtmlShadowRoot(HtmlElement host, bool isOpen)
        : base(host.OwnerDocument)
    {
        Host = host;
        IsOpen = isOpen;
    }

    internal HtmlElement Host { get; }

    internal bool IsOpen { get; }

    internal bool DelegatesFocus { get; init; }

    /// <summary>Whether a script says what each slot shows, whatever the names are.</summary>
    internal bool IsManual { get; init; }

    internal bool IsClonable { get; init; }

    internal bool IsSerializable { get; init; }

    /// <summary>Whether markup made it, so that the first <c>attachShadow</c> takes it over.</summary>
    internal bool IsDeclarative { get; set; }

    /// <summary>The style sheets a script gave the tree beside those of its own elements; the web runtime's.</summary>
    internal object? Adopted { get; set; }

    /// <summary>Whether an element may have a shadow tree (DOM §4.9, a valid shadow host name).</summary>
    internal static bool CanHost(HtmlElement element) =>
        element is { IsSvg: false, IsMathMl: false, Foreign: null }
        && (
            element.LocalName
                is "article"
                    or "aside"
                    or "blockquote"
                    or "body"
                    or "div"
                    or "footer"
                    or "h1"
                    or "h2"
                    or "h3"
                    or "h4"
                    or "h5"
                    or "h6"
                    or "header"
                    or "main"
                    or "nav"
                    or "p"
                    or "section"
                    or "span"
            || IsCustomName(element.LocalName)
        );

    /// <summary>Whether a script can define elements of a name (WHATWG HTML §4.13.3, a valid custom element name).</summary>
    internal static bool IsCustomName(string name)
    {
        if (name.Length < 2 || !char.IsAsciiLetterLower(name[0]) || !name.Contains('-'))
            return false;
        foreach (char c in name)
            if (char.IsAsciiLetterUpper(c) || c is '\0' or '\t' or '\n' or '\f' or '\r' or ' ' or '/' or '>')
                return false;
        return name
            is not (
                "annotation-xml"
                or "color-profile"
                or "font-face"
                or "font-face-src"
                or "font-face-uri"
                or "font-face-format"
                or "font-face-name"
                or "missing-glyph"
            );
    }

    /// <summary>The first slot of each name, in tree order; "" names the default one.</summary>
    private Dictionary<string, HtmlElement> Slots
    {
        get
        {
            if (_slots is null)
            {
                _slots = new(StringComparer.Ordinal);
                _slotSteps = 0;
                foreach (HtmlElement element in DescendantElements())
                {
                    _slotSteps++;
                    if (IsSlot(element))
                        _slots.TryAdd(NameOf(element), element);
                }
            }
            return _slots;
        }
    }

    internal bool HasSlots => Slots.Count > 0;

    internal static bool IsSlot(HtmlElement element) =>
        element is { LocalName: "slot", IsSvg: false, IsMathMl: false, Foreign: null };

    internal static string NameOf(HtmlElement slot) => slot.GetAttributeValue("name") ?? "";

    /// <summary>The nodes of the host that a slot shows, in their order; empty for one that shows its own content.</summary>
    internal IReadOnlyList<HtmlNode> AssignedTo(HtmlElement slot)
    {
        Assign();
        return _assigned!.TryGetValue(slot, out List<HtmlNode>? nodes) ? nodes : [];
    }

    /// <summary>The slot that shows a child of the host; null for none.</summary>
    internal HtmlElement? SlotOf(HtmlNode child)
    {
        if (_places is null)
        {
            if (IsManual)
                return _manualSlots?.GetValueOrDefault(child) is { } given && ReferenceEquals(RootOf(given), this) ? given : null;
            return child is HtmlElement or HtmlTextNode ? Slots.GetValueOrDefault(SlotNameOf(child)) : null;
        }
        return _places.TryGetValue(child, out var place) ? place.Slot : null;
    }

    /// <summary>The node shown after a child of the host in its slot.</summary>
    internal HtmlNode? NextAssigned(HtmlNode child)
    {
        Assign();
        return _places!.TryGetValue(child, out var place) && _assigned![place.Slot] is { } nodes && place.Index + 1 < nodes.Count
            ? nodes[place.Index + 1]
            : null;
    }

    internal HtmlNode? PreviousAssigned(HtmlNode child)
    {
        Assign();
        return _places!.TryGetValue(child, out var place) && place.Index > 0 ? _assigned![place.Slot][place.Index - 1] : null;
    }

    /// <summary>
    /// Says which nodes a slot shows, where a script assigns them; each leaves the slot it was given to before. Gives the slots
    /// that show others now.
    /// </summary>
    internal List<HtmlElement> AssignTo(HtmlElement slot, HtmlNode[] nodes, out int steps)
    {
        _manual ??= new(ReferenceEqualityComparer.Instance);
        _manualSlots ??= new(ReferenceEqualityComparer.Instance);
        HtmlNode[] old = _manual.GetValueOrDefault(slot, []);
        nodes = [.. nodes.Distinct<HtmlNode>(ReferenceEqualityComparer.Instance)];
        steps = old.Length;
        if (old.AsSpan().SequenceEqual(nodes))
            return [];
        foreach (HtmlNode node in old)
            _manualSlots.Remove(node);
        var robbed = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        foreach (HtmlNode node in nodes)
        {
            if (_manualSlots.TryGetValue(node, out HtmlElement? other))
                robbed.Add(other);
            _manualSlots[node] = slot;
        }
        foreach (HtmlElement other in robbed)
        {
            steps += _manual[other].Length;
            _manual[other] = [.. _manual[other].Where(node => ReferenceEquals(_manualSlots[node], other))];
        }
        _manual[slot] = nodes;
        ForgetAssigned();
        if (robbed.Count == 0)
            return [slot];
        // They are told in tree order.
        robbed.Add(slot);
        var inOrder = new List<HtmlElement>();
        foreach (HtmlElement element in DescendantElements())
        {
            steps++;
            if (robbed.Contains(element))
                inOrder.Add(element);
        }
        return inOrder;
    }

    /// <summary>Whether a slot was given nodes that the host has.</summary>
    internal bool IsGivenShown(HtmlElement slot) =>
        _manual?.TryGetValue(slot, out HtmlNode[]? nodes) == true
        && Array.Exists(nodes, node => ReferenceEquals(node.ParentNode, Host));

    /// <summary>The slot of a name before the last one came or went, and now.</summary>
    internal (HtmlElement? Before, HtmlElement? Now) SlotsBeforeAndNow(string name, out int steps)
    {
        bool isKnown = _slots is not null;
        HtmlElement? now = Slots.GetValueOrDefault(name);
        steps = isKnown ? 0 : _slotSteps;
        return (_slotsBefore?.GetValueOrDefault(name), now);
    }

    /// <summary>The slot that children of a name are shown in.</summary>
    internal HtmlElement? SlotNamed(string name) => IsManual ? null : Slots.GetValueOrDefault(name);

    /// <summary>The slot that asks for a node as it does for a child of the host, whether it is one or not.</summary>
    internal HtmlElement? SlotFor(HtmlNode node) => IsManual ? SlotOf(node) : SlotNamed(SlotNameOf(node));

    /// <summary>Whether a node is one that the slot of a name shows.</summary>
    internal static bool AsksFor(string name, HtmlNode node) => node is HtmlElement or HtmlTextNode && name == SlotNameOf(node);

    /// <summary>The nodes a script gave a slot, whether they are children of the host or not.</summary>
    internal IEnumerable<HtmlNode> Given => _manual?.Values.SelectMany(nodes => nodes) ?? [];

    internal void ForgetAssigned() => (_assigned, _places) = (null, null);

    internal void ForgetSlots()
    {
        (_slots, _slotsBefore) = (null, _slots ?? _slotsBefore);
        ForgetAssigned();
    }

    private static string SlotNameOf(HtmlNode child) => (child as HtmlElement)?.GetAttributeValue("slot") ?? "";

    private void Assign()
    {
        if (_assigned is not null)
            return;
        _assigned = new(ReferenceEqualityComparer.Instance);
        _places = new(ReferenceEqualityComparer.Instance);
        if (IsManual)
        {
            foreach ((HtmlElement slot, HtmlNode[] nodes) in _manual ?? [])
                if (ReferenceEquals(RootOf(slot), this))
                    foreach (HtmlNode node in nodes)
                        if (ReferenceEquals(node.ParentNode, Host))
                            Place(slot, node);
            return;
        }
        if (Slots.Count == 0)
            return;
        for (HtmlNode? child = Host.FirstChild; child is not null; child = child.NextSibling)
            if (child is HtmlElement or HtmlTextNode && Slots.TryGetValue(SlotNameOf(child), out HtmlElement? slot))
                Place(slot, child);
    }

    private void Place(HtmlElement slot, HtmlNode node)
    {
        if (!_assigned!.TryGetValue(slot, out List<HtmlNode>? nodes))
            _assigned[slot] = nodes = [];
        if (_places!.TryAdd(node, (slot, nodes.Count)))
            nodes.Add(node);
    }

    private static HtmlNode RootOf(HtmlNode node)
    {
        while (node.ParentNode is { } parent)
            node = parent;
        return node;
    }

    internal HtmlShadowRoot EmptyCopyFor(HtmlElement host) =>
        new(host, IsOpen)
        {
            DelegatesFocus = DelegatesFocus,
            IsManual = IsManual,
            IsClonable = IsClonable,
            IsSerializable = IsSerializable,
            IsDeclarative = IsDeclarative,
        };

    /// <summary>A shadow tree is copied with its host alone, and this gives what is in it.</summary>
    public override HtmlNode Clone(bool deep = true)
    {
        var clone = new HtmlDocumentFragment(OwnerDocument);
        if (deep)
            for (HtmlNode? child = FirstChild; child is not null; child = child.NextSibling)
                clone.AppendChild(child.Clone(deep: true));
        return clone;
    }
}
