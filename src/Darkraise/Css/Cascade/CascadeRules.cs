using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Cascade;

internal enum CssOrigin : byte
{
    UserAgent,
    Author,
}

/// <summary>A declaration read once for the cascade: a longhand set, a custom property, or one waiting for <c>var()</c>.</summary>
internal sealed class CascadeDeclaration(
    string name,
    CssParsedDeclaration parsed,
    IReadOnlyList<CssComponentValue> raw,
    bool important,
    CssIssueLocation location
)
{
    // The property name as written: a custom property's keeps its case.
    internal string Name { get; } = name;

    internal CssParsedDeclaration Parsed { get; } = parsed;

    internal IReadOnlyList<CssComponentValue> Raw { get; } = raw;

    internal bool Important { get; } = important;

    internal CssIssueLocation Location { get; } = location;
}

internal sealed class DeclarationBlock(IReadOnlyList<CascadeDeclaration> items)
{
    internal static readonly DeclarationBlock Empty = new([]);

    internal IReadOnlyList<CascadeDeclaration> Items { get; } = items;

    // What applying the block sets: a shorthand sets a value for each of its longhands.
    internal int ValueCount { get; } =
        items.Sum(d =>
            Math.Max(
                1,
                d.Parsed.Status == CssDeclarationStatus.NeedsSubstitution
                    ? d.Parsed.Property!.Longhands.Count
                    : d.Parsed.Values.Count
            )
        );

    internal bool HasImportant { get; } = items.Any(d => d.Important);

    internal bool HasNormal { get; } = items.Any(d => !d.Important);

    // Whether a declaration sets content, itself, through all, or once its var() is substituted.
    internal bool SetsContent { get; } = Sets(items, property => property.Name == "content");

    // The same for what decides which sides the logical properties are.
    internal bool SetsFlow { get; } = Sets(items, FlowProperties.SetsFlow);

    internal bool SetsAnimation => Sets(Items, property => property.Name == "animation-name");

    internal bool Declares(CssProperty longhand) => Sets(Items, property => property == longhand);

    private static bool Sets(IReadOnlyList<CascadeDeclaration> items, Func<CssProperty, bool> isMeant) =>
        items.Any(d =>
            d.Parsed.Status switch
            {
                CssDeclarationStatus.Valid => d.Parsed.Values.Any(v => isMeant(v.Property)),
                CssDeclarationStatus.NeedsSubstitution => d.Parsed.Property!.Longhands.Any(isMeant),
                _ => false,
            }
        );
}

/// <summary>One complex selector of a style rule with its block: a rule of several selectors is several of these.</summary>
internal sealed class CascadeRule(
    ComplexSelector selector,
    long order,
    CssOrigin origin,
    CascadeLayer layer,
    DeclarationBlock block,
    ContainerQuery? container = null
)
{
    internal ComplexSelector Selector { get; } = selector;

    internal CssSpecificity Specificity { get; } = selector.Specificity;

    // Position in the cascade: sheets in order, rules in tree order.
    internal long Order { get; set; } = order;

    internal CssOrigin Origin { get; } = origin;

    internal CascadeLayer Layer { get; } = layer;

    // The @container rules around it.
    internal ContainerQuery? Container { get; } = container;

    internal DeclarationBlock Block { get; } = block;
}

internal sealed class CssKeyframes(
    string name,
    IReadOnlyList<(double Offset, DeclarationBlock Block)> frames,
    IReadOnlyList<CssValue?> easings
)
{
    internal string Name { get; } = name;

    // Keyframe blocks in source order; several may share an offset.
    internal IReadOnlyList<(double Offset, DeclarationBlock Block)> Frames { get; } = frames;

    // The animation-timing-function of each block, for the way from it to the next.
    internal IReadOnlyList<CssValue?> Easings { get; } = easings;

    // What each block does with the value below it, where the block says so itself.
    internal IReadOnlyList<Motion.MotionComposite?>? Composites { get; init; }

    // The frames that set each physical longhand of an element of the flow, by their offsets and one for each; made when an
    // animation first runs in such an element.
    internal IReadOnlyList<(CssProperty Property, int[] Frames)> TracksOf(StyleFlow flow, ISelectorMeter? meter) =>
        _tracks[flow.Index] ??= MakeTracks(flow, meter);

    private readonly IReadOnlyList<(CssProperty Property, int[] Frames)>?[] _tracks = new IReadOnlyList<(
        CssProperty Property,
        int[] Frames
    )>?[StyleFlow.Count];

    /// <summary>What the tracks take, once they are made.</summary>
    internal long TrackBytes =>
        _tracks.Sum(static tracks =>
            tracks?.Sum(static track => CssMemory.Object + (long)sizeof(int) * track.Frames.Length) ?? 0
        );

    private List<(CssProperty, int[])> MakeTracks(StyleFlow flow, ISelectorMeter? meter)
    {
        var tracks = new SortedDictionary<int, List<int>>();
        foreach (int frame in Enumerable.Range(0, Frames.Count).OrderBy(i => Frames[i].Offset))
        foreach (CascadeDeclaration declaration in Frames[frame].Block.Items)
        {
            meter?.Step(1);
            CssParsedDeclaration parsed = declaration.Parsed;
            IEnumerable<CssProperty> set = parsed.Status switch
            {
                CssDeclarationStatus.Valid => parsed.Values.Select(value => value.Property),
                CssDeclarationStatus.NeedsSubstitution => parsed.Property!.Longhands,
                _ => [],
            };
            foreach (
                CssProperty property in set.Select(longhand => longhand.In(flow)).Where(Motion.MotionProperties.IsAnimatable)
            )
            {
                meter?.Step(1);
                meter?.Allocate(sizeof(int));
                if (!tracks.TryGetValue(property.Id, out List<int>? track))
                    tracks[property.Id] = track = [];
                if (track.Count > 0 && Frames[track[^1]].Offset.Equals(Frames[frame].Offset))
                    track[^1] = frame;
                else
                    track.Add(frame);
            }
        }
        return [.. tracks.Select(track => (CssProperties.Longhands[track.Key], track.Value.ToArray()))];
    }
}

/// <summary>An <c>@font-face</c> rule's descriptors and the file its <c>url()</c>s are relative to.</summary>
internal sealed class CssFontFace(
    IReadOnlyList<(string Name, CssValue Value)> descriptors,
    string? source,
    IReadOnlyList<CssDeclaration>? declarations = null
)
{
    // The rule's own, by which the face is known again when the rules are built anew.
    private readonly CssDeclaration[] _declarations = [.. declarations ?? []];

    internal object? Key => _declarations.Length > 0 ? _declarations[0] : null;

    // Whether both were read from the same rule, which nothing changed in between.
    internal bool IsSame(CssFontFace other) =>
        Source == other.Source
        && _declarations.Length > 0
        && _declarations.AsSpan().SequenceEqual(other._declarations, ReferenceEqualityComparer.Instance)
        && (FeatureValues is null ? other.FeatureValues is null : other.FeatureValues?.IsSame(FeatureValues) == true);

    internal IReadOnlyList<(string Name, CssValue Value)> Descriptors { get; } = descriptors;

    internal string? Source { get; } = source;

    /// <summary>The names of its family's alternate glyphs; null where no rule gives any.</summary>
    internal CssFeatureValues? FeatureValues { get; private init; }

    internal string? Family
    {
        get
        {
            string? family = null;
            foreach ((string name, CssValue value) in Descriptors)
                if (name == "font-family")
                    family = NameOf(value);
            return family;
        }
    }

    internal CssFontFace With(CssFeatureValues values) => new(Descriptors, Source, _declarations) { FeatureValues = values };

    internal static string? NameOf(CssValue value) =>
        value switch
        {
            CssString quoted => quoted.Text,
            CssCustomIdent ident => ident.Name,
            CssKeyword keyword => keyword.Name,
            _ => null,
        };
}

/// <summary>
/// A rule as the cascade reads it, with the bytes that took and what it had to report. It is kept with the rule, so that the rules
/// of a document are built of the same parts until their text is another.
/// </summary>
/// <param name="Selector">Its selectors; null for declarations alone.</param>
/// <param name="Parent">The selectors of the rule it is nested in.</param>
/// <param name="Block">Its own declarations.</param>
/// <param name="Bytes">What it takes, about.</param>
/// <param name="IsQuirky">Whether quirks mode read it.</param>
/// <param name="Reports">What is to be reported each time it is read.</param>
internal sealed record ReadRule(
    CssSelector? Selector,
    CssSelector? Parent,
    DeclarationBlock Block,
    long Bytes,
    bool IsQuirky,
    IReadOnlyList<RuleReport> Reports
);

internal sealed record ReadKeyframes(CssKeyframes Keyframes, long Bytes, bool IsQuirky, IReadOnlyList<RuleReport> Reports);

internal readonly record struct RuleReport(CssIssueKind Kind, string Subject, CssSourcePosition Position);

/// <summary>A sheet as the cascade receives it: where it came from and the media it applies to.</summary>
internal sealed record CssSheetInput(
    StyleSheet Sheet,
    CssOrigin Origin,
    MediaQueryList Media,
    string? Source,
    int LineOffset,
    int ColumnOffset
)
{
    // The sheet when a script holds it, which rules are added to.
    internal ScriptedSheet? Scripted { get; init; }
}

/// <summary>A style sheet the loader read for an <c>@import</c> or a <c>link</c>: its text and its resolved location.</summary>
internal sealed class CssLoadedSheet(string text, string location)
{
    // The loader's answers for a sheet it is still reading, and for one past the most a page may read, which the loader
    // reports itself.
    internal static readonly CssLoadedSheet Pending = new("", "");
    internal static readonly CssLoadedSheet LeftOut = new("", "");

    private readonly ParsedSheet _parsed = new(text);

    internal string Text => _parsed.Text;

    internal string Location { get; } = location;

    // Whether the page's scripts may read it: it is of the page's origin, or its server allowed them to.
    internal bool IsReadable { get; init; }

    internal bool HasText => !ReferenceEquals(this, Pending) && !ReferenceEquals(this, LeftOut);

    internal StyleSheet Read(CssBudget budget) => _parsed.Read(budget);
}

/// <summary>Rules by the id, class or type of their rightmost compound, the first of those it names.</summary>
internal sealed class RuleIndex
{
    private readonly Dictionary<string, List<CascadeRule>> _byId;
    private readonly Dictionary<string, List<CascadeRule>> _byClass;
    private readonly Dictionary<string, List<CascadeRule>>.AlternateLookup<ReadOnlySpan<char>> _byClassLookup;
    private readonly Dictionary<string, List<CascadeRule>> _byType = new(StringComparer.Ordinal);
    private readonly List<CascadeRule> _universal = [];

    // Rules whose rightmost compound names no more than a list, as :is(.a, .b): each under what its selectors name.
    private RuleIndex? _ofLists;
    private readonly StringComparer _names;

    // A rule with a list that names more stays among the universal ones: so many entries for each rule of a sheet are its most.
    private const int MaxListed = 16;

    internal RuleIndex(StringComparer names)
    {
        _names = names;
        _byId = new(names);
        _byClass = new(names);
        _byClassLookup = _byClass.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    internal void Add(CascadeRule rule)
    {
        SimpleSelector[] last = rule.Selector.Compounds[^1];
        if (BucketOf(last) is { } bucket)
        {
            bucket.Add(rule);
            return;
        }
        var named = new List<SimpleSelector[]>();
        int steps = MaxListed;
        if (!Lists(last, named, ref steps))
        {
            _universal.Add(rule);
            return;
        }
        _ofLists ??= new RuleIndex(_names);
        foreach (SimpleSelector[] compound in named)
            if (_ofLists.BucketOf(compound) is { } one && (one.Count == 0 || !ReferenceEquals(one[^1], rule)))
                one.Add(rule);
    }

    // Where the rules of a compound are by the id, class or type it names; null for one that names none.
    private List<CascadeRule>? BucketOf(SimpleSelector[] compound)
    {
        string? id = null;
        string? cls = null;
        string? type = null;
        foreach (SimpleSelector simple in compound)
            switch (simple)
            {
                case IdSelector first:
                    id ??= first.Id;
                    break;
                case ClassSelector first:
                    cls ??= first.Name;
                    break;
                case TypeSelector first:
                    type ??= first.LocalName;
                    break;
            }
        return id is not null ? Bucket(_byId, id)
            : cls is not null ? Bucket(_byClass, cls)
            : type is not null ? Bucket(_byType, type)
            : null;
    }

    private static bool NamesAny(SimpleSelector[] compound) =>
        Array.Exists(compound, simple => simple is IdSelector or ClassSelector or TypeSelector { LocalName: not null });

    // Adds the compounds one of which an element has to match for a list of the compound to hold. False when none of its lists
    // tells that.
    private static bool Lists(SimpleSelector[] compound, List<SimpleSelector[]> into, ref int steps)
    {
        foreach (SimpleSelector simple in compound)
        {
            ComplexSelector[]? list = simple switch
            {
                LogicalSelector { Kind: LogicalKind.Is or LogicalKind.Where } any => any.Selectors,
                NestingSelector { Parent: { } parent } => parent,
                _ => null,
            };
            if (list is null)
                continue;
            int known = into.Count;
            bool isNamed = true;
            foreach (ComplexSelector selector in list)
            {
                SimpleSelector[] last = selector.Compounds[^1];
                isNamed = --steps >= 0;
                if (isNamed && NamesAny(last))
                    into.Add(last);
                else if (!isNamed || !(isNamed = Lists(last, into, ref steps)))
                    break;
            }
            if (isNamed)
                return true;
            into.RemoveRange(known, into.Count - known);
        }
        return false;
    }

    // The rules that may match the element, in no particular order.
    internal void Collect(HtmlElement element, List<CascadeRule> into)
    {
        if (element.IdText is { Length: > 0 } id && _byId.TryGetValue(id, out List<CascadeRule>? byId))
            into.AddRange(byId);
        if (element.ClassText is { Length: > 0 } classes)
            AddClasses(classes, into);
        if (_byType.TryGetValue(element.LocalName, out List<CascadeRule>? byType))
            into.AddRange(byType);
        into.AddRange(_universal);
        if (_ofLists is not { } lists)
            return;
        int from = into.Count;
        lists.Collect(element, into);
        // One that two of the element's names lead to counts once.
        if (into.Count - from < 2)
            return;
        HashSet<CascadeRule> seen = t_listed ??= new(ReferenceEqualityComparer.Instance);
        int kept = from;
        for (int i = from; i < into.Count; i++)
            if (seen.Add(into[i]))
                into[kept++] = into[i];
        into.RemoveRange(kept, into.Count - kept);
        seen.Clear();
    }

    [ThreadStatic]
    private static HashSet<CascadeRule>? t_listed;

    private void AddClasses(string classes, List<CascadeRule> into)
    {
        // A class written twice adds its rules once; the set holds buckets, so its size is bounded by the sheets.
        HashSet<List<CascadeRule>>? added = null;
        List<CascadeRule>? first = null;
        int i = 0;
        while (i < classes.Length)
        {
            while (i < classes.Length && ClassSelector.IsAsciiWhitespace(classes[i]))
                i++;
            int start = i;
            while (i < classes.Length && !ClassSelector.IsAsciiWhitespace(classes[i]))
                i++;
            if (i == start)
                break;
            if (!_byClassLookup.TryGetValue(classes.AsSpan(start, i - start), out List<CascadeRule>? rules))
                continue;
            if (first is null)
                first = rules;
            else if (ReferenceEquals(first, rules) || !(added ??= new(ReferenceEqualityComparer.Instance) { first }).Add(rules))
                continue;
            into.AddRange(rules);
        }
    }

    private static List<CascadeRule> Bucket(Dictionary<string, List<CascadeRule>> buckets, string key)
    {
        if (!buckets.TryGetValue(key, out List<CascadeRule>? list))
            buckets[key] = list = [];
        return list;
    }
}

/// <summary>Which elements a rule is for, as the tree of its sheet sees them.</summary>
internal enum RuleReach
{
    /// <summary>Those of the tree itself.</summary>
    Tree,

    /// <summary>The host of the tree.</summary>
    Host,

    /// <summary>What the slots of the tree show.</summary>
    Slotted,

    /// <summary>The parts of the shadow trees in the tree.</summary>
    Part,
}

/// <summary>The rules of a set for one kind of elements, and for their pseudo-elements.</summary>
internal sealed class RuleTable(StringComparer names)
{
    private readonly RuleIndex _elements = new(names);
    private readonly Dictionary<CssPseudoElement, RuleIndex> _pseudo = [];
    private readonly Dictionary<CssPseudoElement, RuleIndex> _pseudoContent = [];

    internal void Add(CascadeRule rule)
    {
        CssPseudoElement pseudo = rule.Selector.PseudoElement;
        if (pseudo == CssPseudoElement.None)
        {
            _elements.Add(rule);
            return;
        }
        IndexOf(_pseudo, pseudo).Add(rule);
        if (rule.Block.SetsContent)
            IndexOf(_pseudoContent, pseudo).Add(rule);
    }

    internal void Collect(HtmlElement element, CssPseudoElement pseudo, bool withContent, List<CascadeRule> into)
    {
        if (pseudo == CssPseudoElement.None)
            _elements.Collect(element, into);
        else if ((withContent ? _pseudoContent : _pseudo).TryGetValue(pseudo, out RuleIndex? rules))
            rules.Collect(element, into);
    }

    internal bool Has(CssPseudoElement pseudo) => _pseudo.ContainsKey(pseudo);

    internal bool HasContent(CssPseudoElement pseudo) => _pseudoContent.ContainsKey(pseudo);

    private RuleIndex IndexOf(Dictionary<CssPseudoElement, RuleIndex> indexes, CssPseudoElement pseudo)
    {
        if (!indexes.TryGetValue(pseudo, out RuleIndex? index))
            indexes[pseudo] = index = new RuleIndex(names);
        return index;
    }
}

/// <summary>
/// The style rules of a document's sheets for one media environment, indexed by the rightmost compound's id, class or
/// type, with the keyframes and font faces they define.
/// </summary>
internal sealed class CascadeRuleSet
{
    internal const int MaxImportDepth = 16;

    // @import rules followed in one build. The depth alone does not bound them: files that import each other several
    // times multiply at every level.
    internal const int MaxImports = 256;

    // Rules kept in one build. A block is kept once per selector of its rule, and each run of nested declarations once
    // per selector of the parent, so one sheet within the parser's caps could still ask for billions.
    internal const int MaxRules = 1_000_000;

    private readonly bool _isQuirky;
    private readonly RuleTable _tree;
    private RuleTable? _host;
    private RuleTable? _slotted;
    private RuleTable? _parts;
    private Dictionary<string, CssKeyframes> _keyframes = new(StringComparer.Ordinal);
    private readonly CascadeLayer _layers = new();
    private readonly List<(CascadeLayer Layer, CssKeyframes Keyframes)> _declaredKeyframes = [];
    private readonly List<(CascadeLayer Layer, CssFontFace Face)> _declaredFaces = [];
    private readonly List<(CascadeLayer Layer, string Family, CssFeatureRule Rule)> _featureValues = [];
    private readonly Dictionary<string, RegisteredProperty> _registered = new(StringComparer.Ordinal);
    private readonly PageRules _pages = new();
    private readonly List<CascadeRule> _all = [];
    private readonly List<CascadeRule> _ofAnimatedPseudos = [];
    private int _askedForAnimation;
    private long _order;
    private bool _full;

    // A script added rules to a sheet that others follow.
    private bool _isUnordered;

    // The orders of each sheet have room for the rules a script adds to it.
    private const long SheetOrders = 1L << 32;

    // The sheets it is made of, and those of them that a script holds.
    private readonly CssMedia _media;
    private List<SheetPart> _sheets = [];
    private readonly Dictionary<ScriptedSheet, SheetPart> _held = [];

    // Files that the sheets import may come or change.
    private bool _hasImports;

    // A rule was added whose layers, keyframes or faces were not put in their places.
    private bool _isUnsettled;

    // The rules of the sheet being added to, while there is one.
    private List<CascadeRule>? _added;
    private int _layersMade;
    private int _registrations;

    // In quirks mode ids and classes are the same whatever the case of their letters.
    private CascadeRuleSet(CssMedia media, bool isQuirky)
    {
        _media = media;
        _isQuirky = isQuirky;
        _tree = NewTable();
        Features = new SelectorFeatures(NamesOf(isQuirky));
    }

    internal static StringComparer NamesOf(bool isQuirky) => isQuirky ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private RuleTable NewTable() => new(NamesOf(_isQuirky));

    internal int RuleCount => _all.Count;

    // The bytes the rules were read into.
    internal long Bytes { get; private set; }

    internal bool IsQuirky => _isQuirky;

    internal bool HasLayers => _layers.HasLayers;

    // All the rules, the earlier ones first, whatever their layers.
    internal IReadOnlyList<CascadeRule> InOrder => _isUnordered ? [.. _all.OrderBy(rule => rule.Order)] : _all;

    // The rules that may animate a pseudo-element, found once: trees that share a sheet ask the same set again and again.
    internal IReadOnlyList<CascadeRule> OfAnimatedPseudos(ISelectorMeter? meter)
    {
        for (; _askedForAnimation < _all.Count; _askedForAnimation++)
        {
            CascadeRule rule = _all[_askedForAnimation];
            meter?.Step(1 + rule.Block.Items.Count);
            if (rule.Selector.PseudoElement != CssPseudoElement.None && rule.Block.SetsAnimation)
                _ofAnimatedPseudos.Add(rule);
        }
        return _ofAnimatedPseudos;
    }

    // What the selectors read, and which elements a change of it reaches.
    internal SelectorFeatures Features { get; }

    // The conditions of the @container rules.
    internal List<ContainerCondition> ContainerConditions { get; } = [];

    internal IReadOnlyDictionary<string, CssKeyframes> Keyframes => _keyframes;

    // What the @property rules register, the last of each name.
    internal RegisteredProperties Registered { get; private set; } = RegisteredProperties.None;

    internal IReadOnlyList<CssFontFace> FontFaces { get; private set; } = [];

    // Empty unless the page is printed.
    internal PageRules Pages => _pages;

    internal static CascadeRuleSet Build(
        IEnumerable<CssSheetInput> sheets,
        CssMedia media,
        Func<string, string?, CssLoadedSheet?>? loadSheet,
        CssIssueLog issues,
        CssBudget? parsing = null,
        CssBudget? reading = null,
        bool isQuirky = false
    )
    {
        var set = new CascadeRuleSet(media, isQuirky);
        var imports = new Imports(parsing ?? new CssBudget(long.MaxValue, meter: null));
        reading ??= new CssBudget(long.MaxValue, meter: null);
        long before = reading.Taken;
        foreach (CssSheetInput input in sheets)
        {
            var part = new SheetPart(input, media);
            set._sheets.Add(part);
            set.Read(part, set._sheets.Count - 1, loadSheet, issues, imports, reading);
        }
        set.Bytes = reading.Taken - before;
        set.OrderLayers();
        if (set._registered.Count > 0)
            set.Registered = new RegisteredProperties(set._registered);
        return set;
    }

    private void Read(
        SheetPart part,
        int place,
        Func<string, string?, CssLoadedSheet?>? loadSheet,
        CssIssueLog issues,
        Imports imports,
        CssBudget reading
    )
    {
        part.First = part.End = _order = place * SheetOrders;
        CssSheetInput input = part.Input;
        if (input.Scripted is { } held)
            _held[held] = part;
        if (!part.Matches)
            return;
        HashSet<string> loading = input.Source is { } source ? [source] : [];
        new Walker(this, input, _layers, _media, loadSheet, issues, depth: 0, loading, imports, reading).Sheet(input.Sheet);
        part.End = _order;
    }

    // Takes in the sheets that came, where those it is made of still stand as they did; gives what is others then, or null when
    // all the rules are to be read again.
    internal RuleChanges? Extend(
        IReadOnlyList<CssSheetInput> sheets,
        CssMedia media,
        Func<string, string?, CssLoadedSheet?>? loadSheet,
        CssIssueLog issues,
        CssBudget parsing,
        bool isQuirky
    )
    {
        if (IsTorn || _isUnsettled || _full || _hasImports || isQuirky != _isQuirky || media.IsPrint || !Equals(media, _media))
            return null;
        var parts = new List<SheetPart>(sheets.Count);
        int known = 0;
        foreach (CssSheetInput input in sheets)
            parts.Add(known < _sheets.Count && _sheets[known].Is(input, media) ? _sheets[known++] : new SheetPart(input, media));
        if (known < _sheets.Count)
            return null;
        // What came before others may set the order of layers, or give way to keyframes and faces that are there.
        int firstNew = parts.FindIndex(part => part.First < 0);
        int lastKnown = parts.FindLastIndex(part => part.First >= 0);
        for (int i = firstNew; i >= 0 && i < parts.Count; i++)
            if (parts[i] is { First: < 0, Matches: true } part && BringsMore(part.Input.Sheet.Rules, i < lastKnown, parsing))
                return null;

        IsTorn = true;
        if (firstNew >= 0 && firstNew < lastKnown)
            Move(parts);
        _sheets = parts;
        Dictionary<string, CssKeyframes> keyframes = _keyframes;
        (int layers, int declared, int registrations) = (
            _layersMade,
            _declaredKeyframes.Count + _declaredFaces.Count,
            _registrations
        );
        var reading = new CssBudget(Math.Max(0, CssBudget.MaxBytes - Bytes), parsing.Meter);
        var imports = new Imports(parsing);
        var added = new List<CascadeRule>();
        _added = added;
        try
        {
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].First < 0)
                    Read(parts[i], i, loadSheet, issues, imports, reading);
        }
        finally
        {
            _added = null;
        }
        Bytes += reading.Taken;
        // A file that one imports may register a property.
        if (_full || registrations != _registrations)
            return null;
        if (layers != _layersMade || declared != _declaredKeyframes.Count + _declaredFaces.Count)
            OrderLayers();
        IsTorn = false;
        return RuleChanges.OfAdded(added, keyframes, _keyframes);
    }

    // Whether sheets were taken in only in part: no difference to another set can be told.
    internal bool IsTorn { get; private set; }

    // Gives the rules there are the orders of where their sheets stand now.
    private void Move(List<SheetPart> parts)
    {
        var moves = new long[_sheets.Count];
        for (int i = 0; i < parts.Count; i++)
        {
            SheetPart part = parts[i];
            if (part.First < 0)
                continue;
            long move = i * SheetOrders - part.First;
            moves[part.First / SheetOrders] = move;
            part.First += move;
            part.End += move;
        }
        foreach (CascadeRule rule in _all)
            rule.Order += moves[rule.Order / SheetOrders];
        _isUnordered = true;
    }

    // Blocks nest no deeper than the parser lets them.
    private static bool BringsMore(IReadOnlyList<CssRule> rules, bool isBeforeOthers, CssBudget budget)
    {
        budget.Step(rules.Count);
        foreach (CssRule rule in rules)
        {
            if (rule is CssAtRule { Name: "property" })
                return true;
            if (
                isBeforeOthers
                && rule is CssAtRule { Name: "layer" or "import" or "font-face" or "keyframes" or "-webkit-keyframes" }
            )
                return true;
            IReadOnlyList<CssRule> inside = rule switch
            {
                CssStyleRule style => style.Rules,
                CssAtRule at => at.Rules,
                _ => [],
            };
            if (inside.Count > 0 && BringsMore(inside, isBeforeOthers, budget))
                return true;
        }
        return false;
    }

    // Adds a rule behind those of a sheet, and gives the ones it is read into. False when all rules are to be read again: the sheet
    // was not known, or the rule brings more than style rules in the layers there are.
    internal bool TryAppend(ScriptedSheet sheet, CssRule rule, CssIssueLog issues, CssBudget budget, List<CascadeRule> added)
    {
        if (!_held.TryGetValue(sheet, out SheetPart? part))
            return false;
        part.Version = sheet.Version;
        if (!part.Matches)
            return true;
        _order = part.End;
        _isUnordered = true;
        (int layers, int declared, long before) = (_layersMade, _declaredKeyframes.Count + _declaredFaces.Count, budget.Taken);
        _added = added;
        _isUnsettled = true;
        try
        {
            new Walker(this, part.Input, _layers, _media, null, issues, depth: 0, [], new Imports(budget), budget).Rule(
                rule,
                null
            );
        }
        finally
        {
            _added = null;
        }
        part.End = _order;
        Bytes += budget.Taken - before;
        _isUnsettled = layers != _layersMade || declared != _declaredKeyframes.Count + _declaredFaces.Count;
        return !_isUnsettled;
    }

    // A sheet of the set, and the orders its rules have; those of one not read yet are below zero.
    private sealed class SheetPart(CssSheetInput input, CssMedia media)
    {
        internal CssSheetInput Input { get; } = input;

        internal bool Matches { get; } = input.Media.Matches(media);

        internal long First { get; set; } = -1;

        internal long End { get; set; }

        internal int Version { get; set; } = input.Scripted?.Version ?? 0;

        internal bool Is(CssSheetInput other, CssMedia media) =>
            Input.Origin == other.Origin
            && Input.Source == other.Source
            && ReferenceEquals(Input.Scripted, other.Scripted)
            && (other.Scripted is { } held ? held.Version == Version : ReferenceEquals(Input.Sheet, other.Sheet))
            && Matches == other.Media.Matches(media);
    }

    // Of the keyframes and the faces of one name, the last of the highest layer count.
    private void OrderLayers()
    {
        _layers.RankAll();
        _keyframes = new(StringComparer.Ordinal);
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach ((CascadeLayer layer, CssKeyframes keyframes) in _declaredKeyframes)
            if (!ranks.TryGetValue(keyframes.Name, out int rank) || layer.Rank >= rank)
            {
                ranks[keyframes.Name] = layer.Rank;
                _keyframes[keyframes.Name] = keyframes;
            }
        var named = new Dictionary<string, CssFeatureValues>(StringComparer.OrdinalIgnoreCase);
        foreach ((_, string family, CssFeatureRule rule) in _featureValues.OrderBy(values => values.Layer.Rank))
        {
            if (!named.TryGetValue(family, out CssFeatureValues? values))
                named[family] = values = new CssFeatureValues();
            values.Add(rule);
        }
        FontFaces =
        [
            .. _declaredFaces
                .OrderBy(face => face.Layer.Rank)
                .Select(face => face.Face)
                .Select(face =>
                    named.Count > 0 && face.Family is { } family && named.TryGetValue(family, out CssFeatureValues? values)
                        ? face.With(values)
                        : face
                ),
        ];
    }

    // The rules whose rightmost compound may match the element or its pseudo-element, in no particular order; with content,
    // those of them alone that set it.
    internal void CollectCandidates(
        HtmlElement element,
        CssPseudoElement pseudo,
        bool withContent,
        RuleReach reach,
        List<CascadeRule> into
    ) => TableOf(reach)?.Collect(element, pseudo, withContent, into);

    internal bool HasRulesFor(RuleReach reach) => TableOf(reach) is not null;

    private RuleTable? TableOf(RuleReach reach) =>
        reach switch
        {
            RuleReach.Host => _host,
            RuleReach.Slotted => _slotted,
            RuleReach.Part => _parts,
            _ => _tree,
        };

    internal bool HasPseudo(CssPseudoElement pseudo) =>
        _tree.Has(pseudo) || _host?.Has(pseudo) == true || _slotted?.Has(pseudo) == true || _parts?.Has(pseudo) == true;

    internal bool HasPseudoContent(CssPseudoElement pseudo) =>
        _tree.HasContent(pseudo)
        || _host?.HasContent(pseudo) == true
        || _slotted?.HasContent(pseudo) == true
        || _parts?.HasContent(pseudo) == true;

    internal bool HasFirstLetter =>
        _tree.Has(CssPseudoElement.FirstLetter)
        || _host?.Has(CssPseudoElement.FirstLetter) == true
        || _slotted?.Has(CssPseudoElement.FirstLetter) == true
        || _parts?.Has(CssPseudoElement.FirstLetter) == true;

    private void Add(
        ComplexSelector selector,
        CssOrigin origin,
        CascadeLayer layer,
        DeclarationBlock block,
        long order,
        ContainerQuery? container
    )
    {
        var rule = new CascadeRule(selector, order, origin, layer, block, container);
        _all.Add(rule);
        _added?.Add(rule);
        Features.Add(selector);
        switch (selector.Reach)
        {
            case Combinator.Slotted:
                (_slotted ??= NewTable()).Add(rule);
                return;
            case Combinator.Part:
                (_parts ??= NewTable()).Add(rule);
                return;
        }
        SimpleSelector[] last = selector.Compounds[^1];
        if (last.Length > 0 && Array.TrueForAll(last, MayBeHost))
            (_host ??= NewTable()).Add(rule);
        if (!Array.Exists(last, simple => simple is HostSelector))
            _tree.Add(rule);
    }

    // Whether a selector can hold for the host of the tree.
    private static bool MayBeHost(SimpleSelector simple) =>
        simple switch
        {
            HostSelector => true,
            LogicalSelector { Kind: LogicalKind.Is or LogicalKind.Where } any => any.Selectors.Any(EndsAtHost),
            LogicalSelector { Kind: LogicalKind.Has } => true,
            NestingSelector { Parent: { } parent } => parent.Any(EndsAtHost),
            _ => false,
        };

    private static bool EndsAtHost(ComplexSelector selector) => Array.TrueForAll(selector.Compounds[^1], MayBeHost);

    // The imports of one build: how many were followed, and each file parsed once.
    private sealed class Imports(CssBudget parsing)
    {
        private readonly Dictionary<string, StyleSheet> _parsed = new(StringComparer.Ordinal);

        internal int Count { get; set; }

        internal StyleSheet Parse(CssLoadedSheet loaded)
        {
            if (!_parsed.TryGetValue(loaded.Location, out StyleSheet? sheet))
                _parsed[loaded.Location] = sheet = loaded.Read(parsing);
            return sheet;
        }
    }

    private sealed class Walker(
        CascadeRuleSet set,
        CssSheetInput input,
        CascadeLayer layer,
        CssMedia media,
        Func<string, string?, CssLoadedSheet?>? loadSheet,
        CssIssueLog issues,
        int depth,
        HashSet<string> loading,
        Imports imports,
        CssBudget budget
    )
    {
        // What a rule for one selector takes, and each component of the selectors.
        private const int RuleBytes = 144;
        private const int SelectorPartBytes = 96;

        // An offset and its block, in a list that doubles.
        private const long FrameBytes = 32;

        // Four margins of a declaration, each an entry of a table.
        private const long PageSettingBytes = 512;
        private const int LayerBytes = 512;

        // The layer the rules being read are in.
        private CascadeLayer _layer = layer;

        // The @container rules they are in.
        private ContainerQuery? _container;

        private bool Author => input.Origin == CssOrigin.Author;

        internal void Sheet(StyleSheet sheet)
        {
            if (Author && sheet.LimitHits != CssLimitHits.None)
                issues.Add(CssIssueKind.SheetLimit, sheet.LimitHits.ToString(), Location(new CssSourcePosition(1, 1)));
            bool importsAllowed = true;
            bool hasImport = false;
            foreach (CssRule rule in sheet.Rules)
            {
                if (rule is CssAtRule { Name: "import" } import)
                {
                    hasImport = true;
                    if (importsAllowed)
                        Import(import);
                    else
                        Report(CssIssueKind.IgnoredAtRule, "@import", import.Position);
                    continue;
                }
                // Layers may be named ahead of the imports, not between them.
                if (rule is not CssAtRule { Name: "charset" or "layer", HasBlock: false } || hasImport)
                    importsAllowed = false;
                Rule(rule, parent: null);
            }
        }

        private void Rules(IReadOnlyList<CssRule> rules, CssSelector? parent)
        {
            foreach (CssRule rule in rules)
                Rule(rule, parent);
        }

        internal void Rule(CssRule rule, CssSelector? parent)
        {
            switch (rule)
            {
                case CssStyleRule style:
                    StyleRule(style, parent);
                    break;
                case CssNestedDeclarations nested when parent is not null:
                    AddBlock(parent, BlockOf(nested, nested.Declarations));
                    break;
                case CssAtRule at:
                    AtRule(at, parent);
                    break;
            }
        }

        private void StyleRule(CssStyleRule rule, CssSelector? parent)
        {
            if (!Take((long)rule.Prelude.Count * SelectorPartBytes))
                return;
            if (Known(rule, parent) is { Selector: { } read } known)
            {
                AddBlock(read, known.Block);
                Rules(rule.Rules, read);
                return;
            }
            long before = Begin();
            if (CssSelector.ParseRule(rule.Prelude, parent) is not { } selector)
            {
                Report(CssIssueKind.UnsupportedSelector, CssComponentWriter.Write(rule.Prelude, 80).Trim(), rule.Position);
                return;
            }
            foreach (ComplexSelector complex in selector.Selectors)
                if (complex.PseudoElement == CssPseudoElement.Unsupported)
                    Report(CssIssueKind.UnsupportedSelector, "::" + complex.PseudoElementName, rule.Position);
            DeclarationBlock block = Block(rule.Declarations, keyframe: false);
            Keep(rule, selector, parent, block, before);
            AddBlock(selector, block);
            Rules(rule.Rules, selector);
        }

        // Quirks mode reads the declarations of authors otherwise.
        private bool IsQuirky => set._isQuirky && Author;

        // What the rule being read had to report.
        private List<RuleReport>? _reports;
        private bool _isReading;

        private long Begin()
        {
            (_reports, _isReading) = (null, true);
            return budget.Taken;
        }

        // The bytes taken since, those of the reports with them; null where not all of it was read.
        private long? End(long before)
        {
            _isReading = false;
            if (_reports is { Count: var count })
                Take(count * CssMemory.Entry);
            return budget.IsSpent || set._full ? null : budget.Taken - before;
        }

        private ReadRule? Known(CssRule rule, CssSelector? parent)
        {
            if (rule.Read is not { } known || known.IsQuirky != IsQuirky || !ReferenceEquals(known.Parent, parent))
                return null;
            Again(known.Bytes, known.Reports);
            return known;
        }

        private void Again(long bytes, IReadOnlyList<RuleReport> reports)
        {
            Take(bytes);
            foreach (RuleReport report in reports)
                Report(report.Kind, report.Subject, report.Position);
        }

        private void Keep(CssRule rule, CssSelector? selector, CssSelector? parent, DeclarationBlock block, long before)
        {
            if (End(before) is { } bytes)
                rule.Read = new ReadRule(selector, parent, block, bytes, IsQuirky, _reports ?? []);
        }

        // Declarations that stand among the rules of another.
        private DeclarationBlock BlockOf(CssRule rule, IReadOnlyList<CssDeclaration> declarations)
        {
            if (Known(rule, null) is { } known)
                return known.Block;
            long before = Begin();
            DeclarationBlock block = Block(declarations, keyframe: false);
            Keep(rule, null, null, block, before);
            return block;
        }

        private void AddBlock(CssSelector selector, DeclarationBlock block)
        {
            long order = set._order++;
            if (block.Items.Count == 0 || set._full)
                return;
            foreach (ComplexSelector complex in selector.Selectors)
            {
                if (complex.PseudoElement == CssPseudoElement.Unsupported)
                    continue;
                if (set.RuleCount >= MaxRules)
                {
                    set._full = true;
                    issues.Add(CssIssueKind.SheetLimit, "MaxRules", Location(new CssSourcePosition(1, 1)));
                    return;
                }
                if (!Take(RuleBytes))
                    return;
                set.Add(complex, input.Origin, _layer, block, order, _container);
            }
        }

        // False, once and for all the rules after, when they would keep more than they may.
        private bool Take(long bytes)
        {
            budget.Step((int)Math.Min(1 + bytes / SelectorPartBytes, int.MaxValue));
            if (set._full)
                return false;
            if (budget.Take(bytes))
                return true;
            set._full = true;
            issues.Add(CssIssueKind.SheetLimit, nameof(CssLimitHits.Memory), Location(new CssSourcePosition(1, 1)));
            return false;
        }

        private void AtRule(CssAtRule rule, CssSelector? parent)
        {
            budget.Step(1 + rule.Prelude.Count);
            switch (rule.Name)
            {
                case "media":
                    MediaQueryList list = MediaQueryList.Parse(rule.Prelude);
                    if (list.IsPrintOnly && !media.IsPrint)
                        Report(CssIssueKind.IgnoredAtRule, "@media print", rule.Position);
                    else if (rule.HasBlock && list.Matches(media))
                        Conditional(rule, parent);
                    break;
                case "supports":
                    if (rule.HasBlock && SupportsCondition.Evaluate(rule.Prelude) == true)
                        Conditional(rule, parent);
                    break;
                case "container":
                    Container(rule, parent);
                    break;
                case "layer":
                    Layer(rule, parent);
                    break;
                case "keyframes" or "-webkit-keyframes":
                    Keyframes(rule);
                    break;
                case "font-face":
                    FontFace(rule);
                    break;
                case "font-feature-values":
                    if (rule.HasBlock)
                        FeatureValues(rule);
                    break;
                case "property":
                    if (!Take(CssMemory.Object + RuleBytes) || !rule.HasBlock)
                        break;
                    if ((rule.Meaning ??= RegisteredProperty.Read(rule)) is RegisteredProperty registered)
                    {
                        set._registered[registered.Name] = registered;
                        set._registrations++;
                    }
                    break;
                case "charset":
                    break;
                case "page" when media.IsPrint:
                    foreach (CssDeclaration declaration in rule.Declarations)
                        budget.Step(4 + declaration.Value.Count);
                    if (Take(CssMemory.Object + PageSettingBytes * rule.Declarations.Count) && !set._pages.Add(rule, _layer))
                        Report(
                            CssIssueKind.IgnoredAtRule,
                            "@page " + CssComponentWriter.Write(rule.Prelude, 60).Trim(),
                            rule.Position
                        );
                    break;
                case "page" or "namespace":
                    Report(CssIssueKind.IgnoredAtRule, "@" + rule.Name, rule.Position);
                    break;
                case "import":
                    Report(CssIssueKind.IgnoredAtRule, "@import", rule.Position);
                    break;
                default:
                    Report(CssIssueKind.UnsupportedAtRule, "@" + rule.Name, rule.Position);
                    break;
            }
        }

        // The block of a conditional rule: inside a style rule, its declarations take the enclosing selector.
        private void Conditional(CssAtRule rule, CssSelector? parent)
        {
            if (parent is not null && rule.Declarations.Count > 0)
                AddBlock(parent, BlockOf(rule, rule.Declarations));
            Rules(rule.Rules, parent);
        }

        // Its rules are kept whatever the containers are: each element asks its own.
        private void Container(CssAtRule rule, CssSelector? parent)
        {
            if (!rule.HasBlock || !Take(CssMemory.Object + CssMemory.Of(rule.Prelude)))
                return;
            if (rule.Meaning is not ContainerQuery query || !ReferenceEquals(query.Outer, _container))
                rule.Meaning = query = ContainerQuery.Parse(rule.Prelude, _container);
            if (query.HasUnknown)
                Report(
                    CssIssueKind.UnsupportedAtRule,
                    "@container " + CssComponentWriter.Write(rule.Prelude, 60).Trim(),
                    rule.Position
                );
            set.ContainerConditions.AddRange(query.Conditions);
            _container = query;
            Conditional(rule, parent);
            _container = query.Outer;
        }

        // CSS Cascade 5 §6.4.3 and §6.4.4: a statement only names layers, which sets their order; a block holds the rules of
        // one, anonymous without a name.
        private void Layer(CssAtRule rule, CssSelector? parent)
        {
            bool isAnonymous = new ConditionReader(rule.Prelude).AtEnd;
            List<string[]>? names = isAnonymous ? null : CascadeLayer.ReadNames(rule.Prelude);
            if (rule.HasBlock ? !isAnonymous && names is not [_] : names is null)
                return;
            if (!rule.HasBlock)
            {
                foreach (string[] name in names!)
                    LayerOf(name);
                return;
            }
            if (LayerOf(names?[0]) is not { } inner)
                return;
            CascadeLayer outer = _layer;
            _layer = inner;
            Conditional(rule, parent);
            _layer = outer;
        }

        // The layer of a name inside the one being read, or a new one for null; null when it no longer fits.
        private CascadeLayer? LayerOf(string[]? name)
        {
            set._layersMade++;
            if (name is null)
                return Take(LayerBytes) ? _layer.Add(null) : null;
            CascadeLayer at = _layer;
            foreach (string part in name)
            {
                if (at.Find(part) is { } found)
                    at = found;
                else if (Take(LayerBytes))
                    at = at.Add(part);
                else
                    return null;
            }
            return at;
        }

        private void Import(CssAtRule rule)
        {
            set._hasImports = true;
            var reader = new ConditionReader(rule.Prelude);
            string? href = reader.Next() switch
            {
                CssToken { Kind: CssTokenKind.String or CssTokenKind.Url } token => token.Value,
                CssFunction { Name: var name, Arguments: [CssToken { Kind: CssTokenKind.String } address] }
                    when name.Equals("url", StringComparison.OrdinalIgnoreCase) => address.Value,
                _ => null,
            };
            if (href is null)
                return;
            bool isLayered = false;
            string[]? layerName = null;
            if (reader.TryIdent("layer"))
            {
                isLayered = true;
            }
            else if (reader.Peek is CssFunction function && function.Name.Equals("layer", StringComparison.OrdinalIgnoreCase))
            {
                if (CascadeLayer.ReadNames(function.Arguments) is not [var name])
                    return;
                (isLayered, layerName) = (true, name);
                reader.Next();
            }
            if (reader.Peek is CssFunction supports && supports.Name.Equals("supports", StringComparison.OrdinalIgnoreCase))
            {
                var declaration = new CssSimpleBlock(CssTokenKind.OpenParenthesis, supports.Arguments);
                if (SupportsCondition.Evaluate(supports.Arguments) != true && SupportsCondition.Evaluate([declaration]) != true)
                    return;
                reader.Next();
            }
            MediaQueryList importMedia = MediaQueryList.Parse(reader.Rest());
            if (!importMedia.Matches(media))
                return;
            CascadeLayer? target = isLayered ? LayerOf(layerName) : _layer;
            if (target is null)
                return;
            CssLoadedSheet? loaded =
                depth < MaxImportDepth && imports.Count++ < MaxImports ? loadSheet?.Invoke(href, input.Source) : null;
            if (loaded is { HasText: false })
                return;
            if (loaded is null || loading.Contains(loaded.Location))
            {
                Report(CssIssueKind.SheetNotLoaded, href, rule.Position);
                return;
            }
            loading.Add(loaded.Location);
            var imported = new CssSheetInput(imports.Parse(loaded), input.Origin, importMedia, loaded.Location, 0, 0);
            new Walker(set, imported, target, media, loadSheet, issues, depth + 1, loading, imports, budget).Sheet(
                imported.Sheet
            );
            loading.Remove(loaded.Location);
        }

        private void Keyframes(CssAtRule rule)
        {
            var reader = new ConditionReader(rule.Prelude);
            string? name = reader.Next() switch
            {
                CssToken { Kind: CssTokenKind.Ident } ident when !CssKeywordsForbidden(ident.Value) => ident.Value,
                CssToken { Kind: CssTokenKind.String } text => text.Value,
                _ => null,
            };
            if (name is null || !reader.AtEnd || !rule.HasBlock)
                return;
            if (rule.Meaning is ReadKeyframes known && known.IsQuirky == IsQuirky)
            {
                Again(known.Bytes, known.Reports);
                if (Take(CssMemory.Object))
                    set._declaredKeyframes.Add((_layer, known.Keyframes));
                return;
            }
            long before = Begin();
            var frames = new List<(double, DeclarationBlock)>();
            var easings = new List<CssValue?>();
            foreach (CssRule child in rule.Rules)
            {
                if (child is not CssStyleRule frame || KeyframeOffsets(frame.Prelude) is not { } offsets)
                    continue;
                DeclarationBlock block = Block(frame.Declarations, keyframe: true);
                // A frame stands in the track of each longhand its block sets.
                if (!Take((FrameBytes + sizeof(int) * (long)block.ValueCount) * offsets.Count))
                    return;
                CssValue? easing = EasingOf(frame.Declarations);
                foreach (double offset in offsets)
                {
                    frames.Add((offset, block));
                    easings.Add(easing);
                }
            }
            var keyframes = new CssKeyframes(name, frames, easings);
            if (End(before) is { } bytes)
                rule.Meaning = new ReadKeyframes(keyframes, bytes, IsQuirky, _reports ?? []);
            if (Take(CssMemory.Object))
                set._declaredKeyframes.Add((_layer, keyframes));
        }

        private static CssValue? EasingOf(IReadOnlyList<CssDeclaration> declarations)
        {
            CssValue? easing = null;
            foreach (CssDeclaration declaration in declarations)
                if (
                    declaration is { Important: false, Name: "animation-timing-function" or "-webkit-animation-timing-function" }
                    && CssDeclarationParser.Parse(declaration.Name, declaration.Value, null)
                        is { Status: CssDeclarationStatus.Valid, Values: [{ Value: var value }] }
                )
                    easing = value is CssValueList { Separator: CssSeparator.Comma, Items: [var first, ..] } ? first : value;
            return easing;
        }

        private static bool CssKeywordsForbidden(string name) =>
            name.ToLowerInvariant() is "none" or "initial" or "inherit" or "unset" or "default" or "revert" or "revert-layer";

        private static List<double>? KeyframeOffsets(IReadOnlyList<CssComponentValue> prelude)
        {
            var offsets = new List<double>();
            foreach (List<CssComponentValue> part in ConditionReader.SplitCommas(prelude))
            {
                double? offset = part switch
                {
                    [CssToken { Kind: CssTokenKind.Ident } ident] => ident.Value.ToLowerInvariant() switch
                    {
                        "from" => 0,
                        "to" => 1,
                        _ => null,
                    },
                    [CssToken { Kind: CssTokenKind.Percentage, NumericValue: >= 0 and <= 100 } percent] => percent.NumericValue
                        / 100,
                    _ => null,
                };
                if (offset is null)
                    return null;
                offsets.Add(offset.Value);
            }
            return offsets;
        }

        private void FeatureValues(CssAtRule rule)
        {
            string?[] families = [.. ConditionReader.SplitCommas(rule.Prelude).Select(FamilyOf)];
            if (Array.IndexOf(families, null) >= 0)
                return;
            string[] named = [.. families.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
            long names = rule.Rules.OfType<CssAtRule>().Sum(block => 1L + block.Declarations.Count);
            if (!Take(CssMemory.Object * (1 + named.Length * (1 + names))))
                return;
            var read = new CssFeatureRule(rule);
            foreach (string family in named)
                set._featureValues.Add((_layer, family, read));
        }

        private static string? FamilyOf(List<CssComponentValue> part)
        {
            var reader = new CssValueReader(part);
            return CssPropertyGrammars.FontFamily(reader, allowGeneric: false) is { } family && reader.AtEnd
                ? CssFontFace.NameOf(family)
                : null;
        }

        private void FontFace(CssAtRule rule)
        {
            var descriptors = new List<(string, CssValue)>();
            foreach (CssDeclaration declaration in rule.Declarations)
                if (CssDescriptors.Parse(declaration.Name, declaration.Value) is { } value)
                    descriptors.Add((declaration.Name, value));
            if (Take(CssMemory.Object + FrameBytes * descriptors.Count))
                set._declaredFaces.Add((_layer, new CssFontFace(descriptors, input.Source, rule.Declarations)));
        }

        private DeclarationBlock Block(IReadOnlyList<CssDeclaration> declarations, bool keyframe)
        {
            DeclarationBlock block = DeclarationReader.Read(
                declarations,
                keyframe,
                Author ? Report : null,
                Location,
                budget,
                IsQuirky
            );
            Take(CssMemory.Object);
            return block;
        }

        private void Report(CssIssueKind kind, string subject, CssSourcePosition position)
        {
            if (!Author)
                return;
            if (_isReading)
                (_reports ??= []).Add(new RuleReport(kind, subject, position));
            issues.Add(kind, subject, Location(position));
        }

        private CssIssueLocation Location(CssSourcePosition position) =>
            new(
                input.Source,
                input.LineOffset + position.Line,
                position.Line == 1 ? input.ColumnOffset + position.Column : position.Column
            );
    }
}

/// <summary>Reads declarations for the cascade, dropping and reporting what the subset does not apply.</summary>
internal static class DeclarationReader
{
    internal static DeclarationBlock Read(
        IReadOnlyList<CssDeclaration> declarations,
        bool keyframe,
        Action<CssIssueKind, string, CssSourcePosition>? report,
        Func<CssSourcePosition, CssIssueLocation> locate,
        CssBudget? budget = null,
        bool isQuirky = false
    )
    {
        if (declarations.Count == 0)
            return DeclarationBlock.Empty;
        var items = new List<CascadeDeclaration>(declarations.Count);
        HashSet<string>? names = null;
        foreach (CssDeclaration declaration in declarations)
        {
            // Keyframes ignore !important declarations and the animation properties (CSS Animations §4).
            if (keyframe && (declaration.Important || declaration.Name.StartsWith("animation", StringComparison.Ordinal)))
                continue;
            budget?.Step(4 + declaration.Value.Count);
            CssIssueLocation location = locate(declaration.Position);
            CssParsedDeclaration parsed = CssDeclarationParser.Parse(declaration.Name, declaration.Value, location.Source);
            if (
                isQuirky
                && parsed.Status == CssDeclarationStatus.Invalid
                && QuirkyValues.Read(declaration.Name, declaration.Value) is { } quirky
            )
                parsed = CssDeclarationParser.Parse(declaration.Name, quirky, location.Source);
            switch (parsed.Status)
            {
                case CssDeclarationStatus.Unknown:
                    if (report is null)
                        continue;
                    // D4: a prefixed duplicate of a supported property the block also declares changes nothing.
                    bool duplicate =
                        SupportedUnprefixed(declaration.Name) is { } unprefixed
                        && (names ??= [.. declarations.Select(d => d.Name)]).Contains(unprefixed);
                    report(
                        duplicate ? CssIssueKind.VendorPrefixed : CssIssueKind.UnknownProperty,
                        declaration.Name,
                        declaration.Position
                    );
                    continue;
                case CssDeclarationStatus.Invalid:
                    report?.Invoke(
                        CssIssueKind.UnsupportedValue,
                        $"{declaration.Name}: {CssComponentWriter.Write(declaration.Value, 60)}",
                        declaration.Position
                    );
                    continue;
                case CssDeclarationStatus.Ignored:
                    report?.Invoke(CssIssueKind.IgnoredProperty, declaration.Name, declaration.Position);
                    continue;
            }
            if (report is not null)
                ReportUndrawn(parsed.Values, declaration.Position, report);
            if (budget?.Take(CssMemory.Of(parsed)) == false)
                break;
            items.Add(new CascadeDeclaration(declaration.Name, parsed, declaration.Value, declaration.Important, location));
        }
        return new DeclarationBlock(items);
    }

    // The kinds of capitals but small ones and a perspective, which stay in the computed style though nothing is drawn
    // with them.
    private static void ReportUndrawn(
        IReadOnlyList<CssPropertyValue> values,
        CssSourcePosition position,
        Action<CssIssueKind, string, CssSourcePosition> report
    )
    {
        for (int i = 0; i < values.Count; i++)
        {
            (CssProperty property, CssValue value) = values[i];
            if (
                property.Name is "font-variant-caps"
                    && value
                        is not (
                            CssKeyword
                            {
                                Name: "normal" or "small-caps" or "all-small-caps" or "petite-caps" or "all-petite-caps"
                            }
                            or CssKeyword { IsCssWide: true }
                        )
                || property.Name == "perspective" && value is not CssKeyword
            )
                report(
                    CssIssueKind.UnsupportedValue,
                    $"{property.Name}: {CssValueWriter.Write(property, value, null)}",
                    position
                );
        }
    }

    // The property a vendor-prefixed name is a form of, when the subset has it.
    private static string? SupportedUnprefixed(string name)
    {
        foreach (string prefix in (ReadOnlySpan<string>)["-webkit-", "-moz-", "-ms-", "-o-"])
            if (name.StartsWith(prefix, StringComparison.Ordinal))
            {
                string unprefixed = name[prefix.Length..];
                return CssProperties.Find(unprefixed) is not null || CssProperties.Ignored.Contains(unprefixed)
                    ? unprefixed
                    : null;
            }
        return null;
    }
}
