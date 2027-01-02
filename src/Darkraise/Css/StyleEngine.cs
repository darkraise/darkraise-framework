using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Css.Cascade;
using Darkraise.Css.Motion;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

/// <summary>
/// Computes the style of a document's elements: the user agent sheet and the document's <c>style</c> elements and
/// <c>style</c> attributes, cascaded by origin, importance, specificity and order, with inheritance, <c>var()</c>,
/// <c>@media</c>, <c>@supports</c> and the end state of finite animations. It follows changes to the document and
/// restyles only the elements a change can reach. Not thread-safe: use it on the thread that changes the document.
/// </summary>
public sealed partial class StyleEngine : IDisposable
{
    private static readonly Lazy<StyleSheet> UserAgentSheet = new(() => StyleSheet.Parse(UserAgentStyles.Sheet));
    private static readonly Lazy<StyleSheet> QuirksSheet = new(() => StyleSheet.Parse(UserAgentStyles.Quirks));

    private static readonly CssProperty Display = CssProperties.Find("display")!;
    private static readonly CssProperty Content = CssProperties.Find("content")!;
    private static readonly CssProperty AnimationName = CssProperties.Find("animation-name")!;
    private static readonly CssProperty AnimationIterationCount = CssProperties.Find("animation-iteration-count")!;
    private static readonly CssProperty AnimationDirection = CssProperties.Find("animation-direction")!;
    private static readonly CssProperty AnimationFillMode = CssProperties.Find("animation-fill-mode")!;

    // Attributes that pseudo-classes, the sheets and text-transform read, whatever the selectors name.
    private static readonly HashSet<string> StateAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "href",
        "checked",
        "selected",
        "disabled",
        "open",
        "type",
        "media",
        "rel",
        "multiple",
        "size",
        "label",
        "lang",
    };

    // Attributes that change a page through the style alone, or not at all.
    private static readonly HashSet<string> StyledAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "id",
        "class",
        "style",
        "title",
        "name",
        "role",
        "for",
        "tabindex",
        "href",
        "hidden",
        "slot",
        "part",
        "exportparts",
    };

    // SVG 2 §6.6: the presentation attributes of SVG elements that inline svg's serialization (D13) and its hit test read.
    private static readonly string[] SvgPaintAttributes =
    [
        "fill",
        "stroke",
        "stroke-width",
        "fill-opacity",
        "stroke-opacity",
        "fill-rule",
        "clip-rule",
        "clip-path",
        "stroke-linecap",
        "stroke-linejoin",
        "stroke-miterlimit",
        "stroke-dasharray",
        "stroke-dashoffset",
        "marker-start",
        "marker-mid",
        "marker-end",
        "stop-color",
        "stop-opacity",
        "font-size",
        "font-family",
        "font-weight",
        "font-style",
        "letter-spacing",
        "word-spacing",
        "text-anchor",
        "dominant-baseline",
        "alignment-baseline",
        "opacity",
        "color",
        "display",
        "visibility",
        "pointer-events",
        "cursor",
    ];

    private static readonly HashSet<string> SvgPaintNames = new(SvgPaintAttributes, StringComparer.OrdinalIgnoreCase);

    // The style attribute and the presentational hints, which are the element's own style alone.
    private static readonly HashSet<string> HintAttributes = new(
        [.. SvgPaintAttributes, .. LegacyHints.OwnAttributes, "style", "hidden", "width", "height", "align", "clear", "dir"],
        StringComparer.OrdinalIgnoreCase
    );

    private readonly HtmlDocument _document;
    private readonly Observer? _observer;
    private readonly Func<string, string?, CssLoadedSheet?>? _loadSheet;
    private readonly Dictionary<HtmlElement, ParsedSheet> _styleElementSheets = new(ReferenceEqualityComparer.Instance);

    // The parsed style attributes and presentational hints by their text, dropped together past either cap: a script
    // can write a new text for every restyle.
    private const int MaxAttributeBlocks = 4096;
    private const long MaxAttributeBytes = 16 * 1024 * 1024;

    // The style elements a script disabled, and what became of each link's sheet.
    private readonly HashSet<HtmlElement> _disabledStyles = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<HtmlElement, LinkState> _links = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, DeclarationBlock> _attributeBlocks = new(StringComparer.Ordinal);
    private long _attributeBytes;

    // What the sheets take, as parsed and as rules.
    private long _sheetBytes;

    // What the styles of a restyle may take, and what those of the last one took; past it the elements left share one style
    // that shows nothing.
    internal long MaxStyleBytes { get; init; } = 384L * 1024 * 1024;
    private long _styleBytes;
    private ComputedStyle? _hidden;

    // The issues each cached style attribute's declarations raise, and the elements whose style attribute has been
    // counted: an issue counts once per element carrying it, however often a restyle reads the cached block.
    private readonly Dictionary<string, List<(CssIssueKind Kind, string Subject)>> _attributeIssues = new(StringComparer.Ordinal);
    private readonly HashSet<HtmlElement> _countedStyles = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ShareKey, ComputedStyle> _shared = [];
    private readonly HashSet<HtmlElement> _dirty = new(ReferenceEqualityComparer.Instance);
    private readonly List<CascadeRule> _candidates = [];
    private readonly List<CascadeRule> _matched = [];

    // The names around the element whose rules are matched, while a restyle knows them.
    private AncestorNames? _around;
    private readonly Dictionary<(ComputedStyle Before, ComputedStyle After), StyleImpact?> _compared = [];

    // What the sheets of the document had to report, and what the elements and shadow trees had.
    private readonly CssIssueLog _issues = new();
    private readonly CssIssueLog _linkIssues = new();
    private readonly CssIssueLog _styleIssues = new();
    private ((int Links, int Sheets, int Styles) Versions, IReadOnlyList<CssIssue> Items) _allIssues;

    private readonly VarBudget _varBudget = new();
    private Dictionary<HtmlElement, ElementStyle> _styles = new(ReferenceEqualityComparer.Instance);
    private CascadeRuleSet? _rules;
    private CssMedia _media;
    private bool _sheetsDirty = true;
    private bool _allDirty = true;
    private double _rootFontSize = StyleComputer.MediumFontSize;
    private double _exRatio = 0.5;
    private double _chRatio = 0.5;
    private double _normalLineRatio = 1.2;
    private FontUnits? _fontUnits;
    private double _rootLineHeight = StyleComputer.MediumFontSize * 1.2;
    private bool _halted;
    private bool _hasNewLinks;
    private bool _disposed;

    // An element styled counts as this many steps of the meter, besides those of matching its rules.
    private const int StepsPerElement = 16;

    /// <summary>Creates an engine for a document and starts following its changes.</summary>
    /// <param name="document">The document.</param>
    /// <param name="media">The environment media queries read; null takes <see cref="CssMedia.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    /// <remarks>
    /// <c>link</c> elements and <c>@import</c> rules are not loaded: they are named among the report's items. The page
    /// runtime loads them from local files.
    /// </remarks>
    public StyleEngine(HtmlDocument document, CssMedia? media = null)
        : this(document, media ?? CssMedia.Default, loadSheet: null, observe: true) { }

    // The page runtime's engine: it loads linked and imported sheets and may forward mutations itself.
    internal StyleEngine(HtmlDocument document, CssMedia media, Func<string, string?, CssLoadedSheet?>? loadSheet, bool observe)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _media = media;
        _loadSheet = loadSheet;
        if (observe)
        {
            _observer = new Observer(this, document.MutationObserver);
            document.MutationObserver = _observer;
        }
    }

    /// <summary>Gets or sets the environment; setting it restyles the document.</summary>
    /// <exception cref="ArgumentNullException">When set to null.</exception>
    public CssMedia Media
    {
        get => _media;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _media = value;
            _sheetsDirty = _allDirty = true;
            _userAgentRules = null;
            ForgetScopes();
        }
    }

    // Grow with the restyles, and with the changes of the document layout reads: what was made at earlier ones is out of date,
    // whoever asked for the restyle.
    internal StyleVersions Versions { get; private set; }

    // The attributes attr() has shown: a change of one asks for a layout, whatever it is otherwise.
    private readonly HashSet<string> _shownAttributes = new(StringComparer.OrdinalIgnoreCase);

    internal void ReadsAttribute(string name) => _shownAttributes.Add(name);

    private StyleMotion? _motion;

    // The elements whose animations moved since the last update.
    private readonly HashSet<HtmlElement> _moved = new(ReferenceEqualityComparer.Instance);

    // The properties a rule makes an element inherit that it would not by itself.
    private readonly bool[] _inheritedByRule = new bool[CssProperties.Longhands.Length];

    // The animations and transitions while they run on a clock; null shows the end of each at once.
    internal StyleMotion? Motion
    {
        get => _motion;
        set
        {
            if (_motion is { HasScripted: true } before)
                (value ??= new StyleMotion { RunsClock = false }).TakeScripted(before);
            _motion = value;
            _moved.Clear();
            _allDirty = true;
        }
    }

    // Whether the animations and transitions run on a clock.
    internal bool RunsMotion => _motion is { RunsClock: true };

    // A script's animation of an element begins to set its style; false when the page has too many.
    internal bool Animate(HtmlElement element, CssPseudoElement pseudo, RunningAnimation animation)
    {
        if (!(_motion ??= new StyleMotion { RunsClock = false }).Add(element, pseudo, animation))
            return false;
        _forced.Add(element);
        return true;
    }

    // Another time, timing or frames of a script's animation, or its end.
    internal void AnimationChanged(HtmlElement element, CssPseudoElement pseudo, RunningAnimation animation, bool ends)
    {
        animation.FrameStyles.Clear();
        if (_motion?.Find(element, pseudo) is not { } moving)
            return;
        if (ends)
            _motion.Remove(element, pseudo, animation);
        if (moving.Basis is null)
            _motion.Settle(moving);
        else
            _moved.Add(element);
    }

    // Moves the clock of the animations: their styles follow at the next update.
    internal void MoveTo(double now)
    {
        if (_halted)
            return;
        Settled();
        _motion?.Tick(now, _moved);
    }

    // What the changes since the last update ask for whatever the styles become.
    private StyleImpact _pending = StyleImpact.Layout;

    // Whether the next Update restyles anything: the environment, the sheets, a state or the document changed.
    internal bool IsDirty
    {
        get
        {
            Adopting?.Invoke();
            return !_halted
                && (
                    _sheetsDirty
                    || _staleTrees.Count > 0
                    || _allDirty
                    || _appended.Count > 0
                    || HasChanges
                    || _moved.Count > 0
                    || _formsChanged
                    || _pending != StyleImpact.None
                );
        }
    }

    // A link changed or its sheet arrived since the rules were last built: building them asks for the sheet or settles the
    // link.
    internal bool HasNewLinks => _hasNewLinks && !_halted;

    // How often the rules were built: each time, the sheet loader is asked for every link and import.
    internal int Builds { get; private set; }

    // Answers whether the file of a link that preloads another kind of file can be read, null while it is not known.
    internal Func<HtmlElement, string, string?, string, bool?>? IsReadable { get; init; }

    // Says which style elements and attributes count; null where all do.
    internal IStyleRules? StyleRules { get; init; }

    // Told of each link that asks for a module before anything needs it, with its address, whenever the rules are built.
    internal Action<HtmlElement, string>? ModuleNamed { get; init; }

    // Loads a link's sheet, by its address and what that starts from, where the loader of imported sheets is not to be asked.
    internal Func<HtmlElement, string, string?, CssLoadedSheet?>? LoadLink { get; init; }

    // What the addresses of the document start from now. A link keeps what it was when its address was given: a script may
    // move the document since.
    internal Func<string?>? DocumentBase { get; init; }

    // Told, while the rules are built, whether a link's sheet was read or not.
    internal Action<HtmlElement, bool>? LinkSettled { get; set; }

    // The links whose sheets were read, or could not be.
    internal IEnumerable<(HtmlElement Link, bool Loaded)> SettledLinks =>
        _links.Where(link => link.Value.IsSettled).Select(link => (link.Key, link.Value.IsLoaded));

    // Counts the steps of styling, which can be more than the square of the document's size; it ends a pass by throwing.
    // The styles of the pass before then stand, and the next Update starts again.
    internal ISelectorMeter? Meter
    {
        get => Context.Meter;
        set => Context.Meter = _varBudget.Meter = value;
    }

    // Lets go of the sibling positions a pass its meter ended may have left half counted.
    internal void Interrupted()
    {
        Context.Siblings!.Clear();
        _differing.Clear();
        _around = null;
        // What the styles it did replace were is gone: whether they passed on something new is not known any more.
        _forced.UnionWith(_dirty);
        _pending = StyleImpact.Layout;
    }

    // Restyles nothing any more: the styles stay as they are.
    internal void Halt()
    {
        _halted = true;
        // The document may change from now on without being followed.
        Context.HasAnswers = null;
    }

    // Styles again after a halt, from the rules on: a part of the document may have been styled by other rules.
    internal void Resume()
    {
        _halted = false;
        _sheetsDirty = _allDirty = true;
        _pending = StyleImpact.Layout;
    }

    // Whether a halted engine still computes the styles of pseudo-elements, for a last layout to show their content.
    internal bool StylesPseudoElements { get; set; }

    // After the first restyle was ended early: styles what its meter lets it of a document that has no style yet, by the
    // user agent's rules when those of the page's sheets were not read in time.
    internal void StylePart()
    {
        if (_styles.Count > 0 || _document.DocumentElement is not { } root)
            return;
        if (_rules is null)
        {
            var sheet = new CssSheetInput(UserAgentSheet.Value, CssOrigin.UserAgent, MediaQueryList.All, null, 0, 0);
            _rules = CascadeRuleSet.Build([sheet], _media, null, _issues);
        }
        try
        {
            StyleTree(root, _styles);
        }
        catch (PassEndedException)
        {
            Interrupted();
        }
    }

    // The hovered, active, focused and targeted elements the selectors read; change them through the setters below.
    internal SelectorContext Context { get; } = new();

    internal IReadOnlyList<CssIssue> Issues
    {
        get
        {
            Update();
            return KnownIssues;
        }
    }

    // The different issues found so far, without restyling for them.
    internal int IssueCount => KnownIssues.Count;

    // The issues and the rules as the last update left them.
    internal IReadOnlyList<CssIssue> KnownIssues
    {
        get
        {
            var versions = (_linkIssues.Version, _issues.Version, _styleIssues.Version);
            if (_allIssues.Items is null || _allIssues.Versions != versions)
                _allIssues = (versions, CssIssueLog.Join(_linkIssues, _issues, _styleIssues));
            return _allIssues.Items;
        }
    }

    internal CascadeRuleSet? KnownRules => _rules;

    internal CascadeRuleSet Rules
    {
        get
        {
            Update();
            return _rules!;
        }
    }

    // Elements whose style the last update computed, shared styles included.
    internal int RestyledCount { get; private set; }

    // The x-height, the "0" advance and the normal line height as fractions of the font size, which ex, ch and lh read; layout
    // sets them from its measurer. Half an em each of the first two until then, as CSS Values allows when the font is unknown.
    internal (double Ex, double Ch, double NormalLine) FontRatios
    {
        get => (_exRatio, _chRatio, _normalLineRatio);
        set
        {
            (_exRatio, _chRatio, _normalLineRatio) = value;
            _allDirty = true;
            _pending = StyleImpact.Layout;
        }
    }

    internal bool MeasuresFontsWith(object measurer) => ReferenceEquals(_fontUnits?.Measurer, measurer);

    internal void MeasureFonts(object measurer, Func<ElementFont, (double Ex, double Ch)> measure)
    {
        _allDirty |= Fonts.IsRead;
        Fonts.Use(measurer, measure);
    }

    // Lengths that are parts of a font are made anew after fonts came or went.
    internal void FontsMoved()
    {
        _allDirty |= Fonts.IsRead;
        Fonts.Moved();
    }

    private FontUnits Fonts => _fontUnits ??= new FontUnits(Context.Meter);

    /// <summary>Gets an element's computed style, or that of one of its pseudo-elements.</summary>
    /// <param name="element">An element of the document, connected to it.</param>
    /// <param name="pseudoElement">
    /// Null for the element, or <c>::before</c>, <c>::after</c>, <c>::marker</c>, <c>::placeholder</c>,
    /// <c>::selection</c>, <c>::backdrop</c>, <c>::file-selector-button</c>, <c>::first-letter</c> or
    /// <c>::highlight(name)</c>.
    /// </param>
    /// <returns>The style.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The element is not connected to this engine's document, or the pseudo-element is not one of those listed.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The engine was disposed.</exception>
    public ComputedStyle GetComputedStyle(HtmlElement element, string? pseudoElement = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        ObjectDisposedException.ThrowIf(_disposed, this);
        CssPseudoElement pseudo = pseudoElement is null ? CssPseudoElement.None : ParsePseudo(pseudoElement);
        if (!IsConnected(element))
            throw new ArgumentException("The element is not connected to this engine's document.", nameof(element));
        Update();
        // Only a halted engine has elements it never styled, and what no slot shows.
        if (!_styles.TryGetValue(element, out ElementStyle? data))
            return HasShadowTrees && !_halted && pseudo == CssPseudoElement.None
                ? StyleOfUnshown(element)
                : Finish(new CascadedValues(default, MatchedRules.None), null, isRoot: false, pseudo);
        if (pseudo == CssPseudoElement.None)
            return data.Style;
        if (pseudo == CssPseudoElement.Highlight)
            return HighlightOf(element, ComplexSelector.NameOfHighlight(NameIn(pseudoElement!)!), data, out _);
        if (pseudo == CssPseudoElement.FileSelectorButton && data.Style.FileButton is { } button)
            return button;
        data.Pseudo ??= [];
        if (!data.Pseudo.TryGetValue(pseudo, out ComputedStyle? style))
            data.Pseudo[pseudo] = style =
                _halted && !StylesPseudoElements
                    ? Finish(new CascadedValues(data.Style.Flow, MatchedRules.None), data.Style, isRoot: false, pseudo)
                    : ComputePseudo(element, pseudo, data, before: null);
        return style;
    }

    // The styles of elements drawn by an svg use element, by the style of what is around the copy.
    private readonly Dictionary<(HtmlElement Element, ComputedStyle Parent), ComputedStyle> _copies = [];

    // An entry of the table, beside its style.
    private const int CopyBytes = 64;
    private const long ContainerBytes = 256;

    // The style of an element inside a copy of it: the rules of its own place, what it inherits from the copy's (SVG 2
    // §5.6.2). Kept until the next restyle.
    internal ComputedStyle StyleOfCopy(HtmlElement element, ComputedStyle parent)
    {
        Update();
        if (_rules is null)
            return parent;
        Context.Meter?.Step(1);
        if (!_copies.TryGetValue((element, parent), out ComputedStyle? style))
            _copies[(element, parent)] = style = ComputeElement(element, parent, isRoot: false, out _);
        return style;
    }

    // Of an engine whose document does not change, and so is not restyled.
    internal void ForgetCopies() => _copies.Clear();

    // The style of an element after Update(), for layout; null for one outside the document.
    internal ComputedStyle? StyleOf(HtmlElement element) =>
        _styles.TryGetValue(element, out ElementStyle? data) ? data.Style : null;

    // Whether the element's ::before or ::after can generate a box. Their content's initial normal computes to none and
    // is not inherited, so one needs a matching rule that sets content, or a keyframe that may.
    internal bool MayGenerateContent(HtmlElement element, CssPseudoElement pseudo)
    {
        Update();
        if (_rules!.Keyframes.Count > 0)
            return true;
        if (
            !_rules.HasPseudoContent(pseudo)
            && !_treeRules.Any(rules => rules.HasPseudoContent(pseudo) || rules.Keyframes.Count > 0)
        )
            return false;
        if (!_styles.TryGetValue(element, out ElementStyle? data))
            return MatchesContent(element, pseudo, null);
        // It stands as long as the element's style does, as the styles of its pseudo-elements.
        ref bool? kept = ref pseudo == CssPseudoElement.Before ? ref data.HasBefore : ref data.HasAfter;
        return kept ??= MatchesContent(element, pseudo, data.Style);
    }

    private bool AsksForFirstLetters => _rules!.HasFirstLetter || _treeRules.Any(rules => rules.HasFirstLetter);

    // Whether a rule gives the element's first letter a style of its own.
    internal bool HasFirstLetter(HtmlElement element)
    {
        Update();
        if (!AsksForFirstLetters)
            return false;
        return _styles.TryGetValue(element, out ElementStyle? data)
            && (data.HasFirstLetter ??= MatchesContent(element, CssPseudoElement.FirstLetter, data.Style));
    }

    // The style of the first letter of an element in a text of another style, which it inherits from.
    internal ComputedStyle StyleOfFirstLetter(HtmlElement element, ComputedStyle parent)
    {
        // Asked for in any case: a restyle compares it.
        ComputedStyle own = GetComputedStyle(element, "::first-letter");
        return _halted || !_styles.TryGetValue(element, out ElementStyle? data) || ReferenceEquals(data.Style, parent)
            ? own
            : PseudoStyle(element, CssPseudoElement.FirstLetter, parent, out _);
    }

    // For ::first-letter, which needs none, whether any rule matches.
    private bool MatchesContent(HtmlElement element, CssPseudoElement pseudo, ComputedStyle? style)
    {
        if (ScopesAround(element, out _) is not { } scopes)
            return MatchesContent(_rules!, element, pseudo, RuleReach.Tree, style);
        if (pseudo != CssPseudoElement.FirstLetter && KeyframesFor(element).Count > 0)
            return true;
        foreach ((CascadeRuleSet rules, HtmlElement? host, RuleReach reach) in scopes)
        {
            Context.ShadowHost = host;
            try
            {
                if (MatchesContent(rules, element, pseudo, reach, style))
                    return true;
            }
            finally
            {
                Context.ShadowHost = null;
            }
        }
        return false;
    }

    private bool MatchesContent(
        CascadeRuleSet rules,
        HtmlElement element,
        CssPseudoElement pseudo,
        RuleReach reach,
        ComputedStyle? style
    )
    {
        _candidates.Clear();
        rules.CollectCandidates(element, pseudo, withContent: pseudo != CssPseudoElement.FirstLetter, reach, _candidates);
        SelectorMatcher.Enter();
        try
        {
            foreach (CascadeRule rule in _candidates)
                if (HoldsIn(rule, element, style) && SelectorMatcher.Matches(rule.Selector, element, Context))
                    return true;
        }
        finally
        {
            SelectorMatcher.Exit();
        }
        return false;
    }

    /// <summary>Stops following the document's changes.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_observer is not null && ReferenceEquals(_document.MutationObserver, _observer))
            _document.MutationObserver = _observer.Next;
        _styles.Clear();
        _shared.Clear();
        _copies.Clear();
        _hasAnswers.Clear();
        ForgetChanges();
    }

    // The controls are those of the labels the element is in.
    internal void SetHovered(HtmlElement? element, params HtmlElement[] controls)
    {
        ChangeState(Context.Hovered, element, PointerStates.Hover);
        MarkChanged(Context.HoveredControls, controls, PointerStates.Hover);
        (Context.Hovered, Context.HoveredControls) = (element, controls);
    }

    internal void SetActive(HtmlElement? element, params HtmlElement[] controls)
    {
        ChangeState(Context.Active, element, PointerStates.Active);
        MarkChanged(Context.ActiveControls, controls, PointerStates.Active);
        (Context.Active, Context.ActiveControls) = (element, controls);
    }

    private void MarkChanged(HtmlElement[] old, HtmlElement[] now, PointerStates state)
    {
        if (old.AsSpan().SequenceEqual(now))
            return;
        foreach (HtmlElement control in old)
            MarkIfRead(control, state);
        foreach (HtmlElement control in now)
            MarkIfRead(control, state);
    }

    internal void SetFocused(HtmlElement? element, bool visible)
    {
        HtmlElement? old = Context.Focused;
        bool moved = old != element;
        PointerStates changed =
            (moved ? PointerStates.Focus : PointerStates.None)
            | (moved || Context.FocusVisible != visible ? PointerStates.FocusVisible : PointerStates.None);
        // :focus matches the element, with the hosts that take it for their trees, and :focus-within its ancestors too.
        if (old is not null)
            MarkIfRead(old, changed);
        if (element is not null)
            MarkIfRead(element, changed);
        if (moved && HasShadowTrees)
            MarkDelegating(old, element);
        ChangeState(old, element, PointerStates.FocusWithin);
        (Context.Focused, Context.FocusVisible) = (element, visible);
    }

    private void MarkDelegating(params ReadOnlySpan<HtmlElement?> focused)
    {
        foreach (HtmlElement? element in focused)
            for (HtmlNode? node = element; node is not null; node = FlatTree.ComposedParent(node))
                if (node is HtmlShadowRoot { DelegatesFocus: true, Host: var host })
                    MarkIfRead(host, PointerStates.Focus);
    }

    internal void SetTarget(HtmlElement? element)
    {
        if (Context.Target == element)
            return;
        if (Context.Target is { } old)
            MarkIfRead(old, PointerStates.Target);
        if (element is not null)
            MarkIfRead(element, PointerStates.Target);
        Context.Target = element;
    }

    // HTML §4.2.6: a style element is disabled through its sheet, so only once it has one, and until it gets another.
    internal bool IsDisabled(HtmlElement style) => _disabledStyles.Contains(style);

    internal void SetDisabled(HtmlElement style, bool disabled)
    {
        if (!(disabled ? IsConnected(style) && _disabledStyles.Add(style) : _disabledStyles.Remove(style)))
            return;
        if (_scripted.TryGetValue(style, out ScriptedSheet? sheet))
            sheet.IsDisabled = disabled;
        TreeSheetsChanged(TreeOf(style) ?? (HtmlNode)_document);
    }

    // Asks for the sheets again, the ones read meanwhile among them, at the next Update.
    internal void SheetsRead() => _sheetsDirty = _hasNewLinks = true;

    // A field's checkedness changed outside its attributes (a click or a script).
    internal void CheckedStateChanged(HtmlElement element) => MarkStates(element);

    // A class took a custom element over, or says that it is in another state.
    internal void DefinedChanged(HtmlElement element) => MarkIfRead(element, PointerStates.Own);

    // A script gave the slots of a host's shadow tree other nodes.
    internal void SlotsAssigned(HtmlElement host)
    {
        if (host.ShadowRoot is { } root && IsConnected(host))
            MarkReslotted(root);
    }

    internal void PopoverStateChanged(HtmlElement element)
    {
        if (!IsAllDirty)
            _dirty.Add(element);
        MarkIfRead(element, PointerStates.Own);
        Touch(element);
    }

    // Whether a selector tells the states of a form control that its value decides.
    internal bool ReadsFieldStates =>
        _rules?.Features.Reads(PointerStates.Field) != false
        || HasShadowTrees
            && (
                _nearOutside.Reads(PointerStates.Field)
                || _farOutside.Reads(PointerStates.Field)
                || _treeRules.Any(rules => rules.Features.Reads(PointerStates.Field))
            );

    // Such a state of a control, or of a form or fieldset around it, changed.
    internal void FieldStateChanged(HtmlElement element) => MarkIfRead(element, PointerStates.Field);

    // A control tied to a form elsewhere by its form attribute came, went or was tied to another.
    private bool _formsChanged;

    private void MarkForms()
    {
        _formsChanged = false;
        if (IsAllDirty || !ReadsFieldStates || _document.DocumentElement is not { } root)
            return;
        foreach (HtmlNode node in FlatTree.ComposedDescendants(root))
        {
            Context.Meter?.Step(1);
            if (node is not HtmlElement element)
                continue;
            if (element.LocalName is "form" or "button" || element.LocalName == "input" && element.HasAttribute("form"))
                MarkIfRead(element, PointerStates.Field);
        }
    }

    private bool NamesForm(HtmlNode node) =>
        ReadsFieldStates
        && node is HtmlElement element
        && (element.HasAttribute("form") || element.DescendantElements().Any(inside => inside.HasAttribute("form")));

    // What a form or fieldset holds decides whether it is valid.
    private void MarkFieldContainers(HtmlNode parent)
    {
        if (!ReadsFieldStates)
            return;
        for (HtmlElement? e = parent as HtmlElement; e is not null; e = e.ParentElement)
            if (e.LocalName is "form" or "fieldset")
                MarkIfRead(e, PointerStates.Field);
    }

    // Builds the rules again now, asking the sheet loader for every link and import once more: the page runtime calls
    // it after reading the sheets the last build missed. Element styles follow at the next Update, and so do the rules
    // when the meter ends this.
    internal void ReloadSheets()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _sheetsDirty = true;
        try
        {
            FollowSheets();
        }
        catch (PassEndedException) { }
    }

    internal void Update()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_halted)
            return;
        Adopting?.Invoke();
        Context.HasAnswers = _hasAnswers;
        // What trees that went left behind is let go of with the others'.
        if (_scopeBytes - _scopeBytesInUse > CssBudget.MaxBytes / 4)
        {
            ForgetScopes();
            _allDirty = true;
        }
        if (_formsChanged)
            MarkForms();
        if (HasShadowTrees)
        {
            TouchSlots();
            FollowStates();
        }
        if (_appended.Count > 0 && !_sheetsDirty)
            Append();
        if (_sheetsDirty || _staleTrees.Count > 0)
            FollowSheets();
        if (_allDirty || HasChanges || _moved.Count > 0)
            Restyle();
        Versions = Versions.After(_pending);
        _pending = StyleImpact.None;
    }

    private void Restyle()
    {
        RestyledCount = 0;
        _styleBytes = 0;
        _hidden = null;
        _shared.Clear();
        _copies.Clear();
        _nearest = default;
        _aroundUnshown = null;
        _varBudget.Reset();
        Context.Siblings!.Clear();
        // The ones kept may be of before the changes.
        Context.HasAnswers = null;
        if (!_allDirty)
            FindChanged();
        if (_allDirty)
            _hasAnswers.Clear();
        Context.HasAnswers = _hasAnswers;
        Dictionary<HtmlElement, ElementStyle> styles = _allDirty
            ? new(_styles.Count, ReferenceEqualityComparer.Instance)
            : _styles;
        // What a first restyle got to stands when its meter ends it.
        if (_styles.Count == 0)
            _styles = styles;
        if (_document.DocumentElement is { } root)
            StyleTree(root, styles);
        if (_allDirty)
            _scopeBytesInUse = _scopeBytes;
        _styles = styles;
        ForgetChanges();
        _moved.Clear();
        _allDirty = false;
        _compared.Clear();
        _differing.Clear();
    }

    // Raises what is pending by the difference between an element's old and new style, and those of its pseudo-elements that
    // something was made with.
    private void Compare(HtmlElement element, ElementStyle old, ElementStyle now)
    {
        if (_pending == StyleImpact.Layout)
            return;
        Raise(ImpactOf(old.Style, now.Style));
        if (
            old.HasBefore == false && BeginsToGenerate(element, CssPseudoElement.Before, now.Style, ref now.HasBefore)
            || old.HasAfter == false && BeginsToGenerate(element, CssPseudoElement.After, now.Style, ref now.HasAfter)
            || ChangesFirstLetter(element, old, now)
        )
            Raise(StyleImpact.Layout);
        if (old.Pseudo is null || _motion is not null)
            return;
        foreach ((CssPseudoElement pseudo, ComputedStyle before) in old.Pseudo)
        {
            if (_pending == StyleImpact.Layout)
                return;
            if (now.Pseudo?.TryGetValue(pseudo, out ComputedStyle? after) != true)
                (now.Pseudo ??= [])[pseudo] = after = ComputePseudo(element, pseudo, now, before: null);
            Raise(ImpactOf(before, after!));
        }
    }

    // A transition starts from the style a pseudo-element showed, so all of them are styled again while there may be any.
    private void MovePseudos(HtmlElement element, ElementStyle old, ElementStyle? shown, ElementStyle now)
    {
        if (old.Pseudo is null)
            return;
        foreach ((CssPseudoElement pseudo, ComputedStyle before) in old.Pseudo)
        {
            ComputedStyle after = ComputePseudo(element, pseudo, now, shown?.Pseudo?.GetValueOrDefault(pseudo));
            (now.Pseudo ??= [])[pseudo] = after;
            if (_pending != StyleImpact.Layout)
                Raise(ImpactOf(before, after));
        }
    }

    // Moves an element's animations on, and those of its pseudo-elements, without matching its rules again. Whether its
    // children have to be styled again.
    private bool Move(HtmlElement element, ElementStyle old, bool isRoot, Dictionary<HtmlElement, ElementStyle> styles)
    {
        ComputedStyle style = old.Style;
        if (_motion!.Find(element, CssPseudoElement.None) is { Basis: { } basis } moving)
            style = Moved(element, CssPseudoElement.None, moving.Input, basis, null, old.IsShown, isRoot);
        var now = new ElementStyle(style)
        {
            HasBefore = old.HasBefore,
            HasAfter = old.HasAfter,
            HasFirstLetter = old.HasFirstLetter,
            IsShown = old.IsShown,
        };
        bool passesOn = !ReferenceEquals(style, old.Style) && PassesOn(old.Style, style);
        Touch(element);
        now.IsShown = old.IsShown || passesOn && !Is(style, Display, "none");
        styles[element] = now;
        RestyledCount++;
        if (_pending != StyleImpact.Layout)
            Raise(ImpactOf(old.Style, style));
        if (old.Pseudo is null)
            return passesOn;
        foreach ((CssPseudoElement pseudo, ComputedStyle before) in old.Pseudo)
        {
            ComputedStyle after = before;
            if (passesOn)
                after = ComputePseudo(element, pseudo, now, before);
            else if (_motion.Find(element, pseudo) is { Basis: { } pseudoBasis } part)
                after = Moved(element, pseudo, part.Input, pseudoBasis, null, now.IsShown, isRoot: false);
            (now.Pseudo ??= [])[pseudo] = after;
            if (_pending != StyleImpact.Layout)
                Raise(ImpactOf(before, after));
        }
        return passesOn;
    }

    private static bool Is(ComputedStyle style, CssProperty property, string keyword) =>
        style.Get(property) is CssKeyword { Name: var name } && name == keyword;

    // An element's style with its animations and transitions as they are at the last frame. Before is the style it had when
    // this is a change of its own, which may start transitions, and null when only the clock moved.
    private ComputedStyle Moved(
        HtmlElement element,
        CssPseudoElement pseudo,
        in CascadeInput input,
        ComputedStyle basis,
        ComputedStyle? before,
        bool isShown,
        bool isRoot
    )
    {
        _units = UnitsAt(pseudo == CssPseudoElement.None ? Around(element) : element);
        StyleMotion motion = _motion!;
        MovingElement? moving = motion.Find(element, pseudo);
        bool isTick = moving is not null && ReferenceEquals(moving.Basis, basis);
        bool generates =
            pseudo is not (CssPseudoElement.Before or CssPseudoElement.After)
            || !(Is(basis, Content, "none") || Is(basis, Content, "normal"));
        bool animates =
            !isTick
            && motion.RunsClock
            && isShown
            && generates
            && !Is(basis, Display, "none")
            && !Is(basis, AnimationName, "none")
            && KeyframesFor(element).Count > 0;
        bool transits =
            before is not null
            && motion.StartsTransitions
            && motion.RunsClock
            && isShown
            && generates
            && StyleMotion.HasTransition(basis);
        if (moving is null && !animates && !transits)
            return basis;
        moving ??= motion.Moving(element, pseudo);
        CascadeInput made = input;
        if (!isTick)
        {
            foreach (RunningAnimation animation in moving.Animations.Concat(moving.Scripted))
                animation.FrameStyles.Clear();
            moving.Basis = basis;
            moving.Input = input;
            if (animates)
                motion.SetAnimations(moving, basis, KeyframesFor(element), Context.Meter);
            else
                motion.CancelAnimations(moving);
        }
        Dictionary<CssProperty, MotionValue>? animated = motion.AnimatedValues(
            moving,
            basis,
            frame => Finish(Cascade(basis.Flow, made, frame, null, null), made.Parent, isRoot, pseudo),
            Context.Meter
        );
        ComputedStyle style = animated is null
            ? basis
            : Finish(Cascade(basis.Flow, input, null, animated, null), input.Parent, isRoot, pseudo);
        if (before is not null && (transits || moving.Transitions.Count > 0))
            motion.SetTransitions(moving, before, style, animated, Context.Meter);
        if (motion.TransitionValues(moving, style, Context.Meter) is { } passing)
            style = Finish(Cascade(basis.Flow, input, null, animated, passing), input.Parent, isRoot, pseudo);
        motion.Settle(moving);
        // What the button of a file input inherits moves as well.
        if (basis.FileButton is not null && !ReferenceEquals(style, basis))
            style.FileButton = PseudoStyle(element, CssPseudoElement.FileSelectorButton, style, out _);
        return style;
    }

    private CascadedValues Cascade(
        StyleFlow flow,
        in CascadeInput input,
        DeclarationBlock? frame,
        Dictionary<CssProperty, MotionValue>? animated,
        Dictionary<CssProperty, MotionValue>? passing
    )
    {
        Context.Meter?.Step(StepsPerElement);
        var cascaded = new CascadedValues(flow, input.Matched, input.Hints, input.Inline, Context.Meter);
        cascaded.ApplyNormal();
        if (frame is not null)
            cascaded.ApplyAnimation(frame);
        if (animated is not null)
            cascaded.ApplyValues(animated);
        cascaded.ApplyImportant();
        if (passing is not null)
            cascaded.ApplyValues(passing);
        return cascaded;
    }

    private bool BeginsToGenerate(HtmlElement element, CssPseudoElement pseudo, ComputedStyle style, ref bool? generates)
    {
        generates = MatchesContent(element, pseudo, style);
        return generates.Value;
    }

    private bool ChangesFirstLetter(HtmlElement element, ElementStyle old, ElementStyle now) =>
        // No layout asks for it while no rule does.
        (old.HasFirstLetter ?? false)
        != (now.HasFirstLetter ??= AsksForFirstLetters && MatchesContent(element, CssPseudoElement.FirstLetter, now.Style));

    // Elements that share a style before and after a restyle share the difference.
    private StyleImpact ImpactOf(ComputedStyle before, ComputedStyle after)
    {
        ref StyleImpact? impact = ref CollectionsMarshal.GetValueRefOrAddDefault(_compared, (before, after), out _);
        return impact ??= StyleDifference.Of(before, after, Context.Meter);
    }

    private void Raise(StyleImpact impact) => _pending = StyleDifference.Max(_pending, impact);

    private void StyleTree(HtmlElement root, Dictionary<HtmlElement, ElementStyle> styles)
    {
        HashSet<HtmlElement>? around = _allDirty ? null : AroundChanged();
        var stack = new Stack<(HtmlElement Element, ComputedStyle? Parent, Descent Descent, bool IsShown, AncestorNames Names)>();
        stack.Push((root, null, _allDirty ? Descent.All : Descent.None, true, default));
        while (stack.Count > 0)
        {
            (HtmlElement element, ComputedStyle? parent, Descent descent, bool isShown, AncestorNames names) = stack.Pop();
            Context.Meter?.Step(1);
            if (_forced.Contains(element))
                descent = Descent.All;
            ComputedStyle style;
            if (descent != Descent.None || _dirty.Contains(element) || !styles.TryGetValue(element, out ElementStyle? known))
            {
                bool isRoot = parent is null;
                _styles.TryGetValue(element, out ElementStyle? old);
                ElementStyle? shown = _motion is null ? null : ShownBefore(element, old);
                _around = names;
                style = ComputeElement(element, parent, isRoot, out CascadeInput input);
                _around = null;
                if (_motion is not null)
                {
                    if (!isShown)
                        _motion.Cancel(element);
                    ComputedStyle? before = shown is { IsShown: true } ? shown.Style : null;
                    style = Moved(element, CssPseudoElement.None, input, style, before, isShown, isRoot);
                    isShown &= !Is(style, Display, "none");
                    if (!isShown)
                        _motion.Cancel(element);
                }
                if (old is null || old.IsShown != isShown || isRoot && !_rootFontSize.Equals(style.FontSize))
                    descent = Descent.All;
                else
                {
                    bool passesOn = PassesOn(old.Style, style);
                    if (descent != Descent.All)
                        descent = passesOn ? Descent.Children : Descent.None;
                    if (!passesOn && _motion?.Find(element, CssPseudoElement.None) is null && IsSame(old.Style, style))
                        style = old.Style;
                }
                if (isRoot)
                {
                    if (!_rootLineHeight.Equals(style.Lengths.LineHeight))
                        descent = Descent.All;
                    (_rootFontSize, _rootLineHeight) = (style.FontSize, style.Lengths.LineHeight);
                }
                // What asks for a container may be anywhere inside it.
                if (!KeepContainer(element, style) || descent == Descent.Children && _containers.ContainsKey(element))
                    descent = Descent.All;
                var data = new ElementStyle(style) { IsShown = isShown };
                if (
                    _touched is not null
                    && (old is null || !ReferenceEquals(old.Style, style) || MovesPseudos(element, old, data))
                )
                    Touch(element);
                if (old is null)
                    _pending = StyleImpact.Layout;
                else
                {
                    Compare(element, old, data);
                    if (_motion is not null)
                        MovePseudos(element, old, shown, data);
                }
                styles[element] = data;
                RestyledCount++;
            }
            else if (_moved.Contains(element))
            {
                bool passesOn = Move(element, known, parent is null, styles);
                style = styles[element].Style;
                isShown = styles[element].IsShown;
                if (passesOn)
                {
                    descent = parent is null || ContainerState.IsContainer(style) ? Descent.All : Descent.Children;
                    KeepContainer(element, style);
                }
                if (parent is null)
                    (_rootFontSize, _rootLineHeight) = (style.FontSize, style.Lengths.LineHeight);
            }
            else
            {
                style = known.Style;
                isShown = known.IsShown;
            }
            if (descent == Descent.None && around?.Contains(element) == false)
                continue;
            if (HasShadowTrees)
            {
                if (element.ShadowRoot is not null || HtmlShadowRoot.IsSlot(element))
                    ForgetHidden(element, styles);
                _shownChildren.Clear();
                for (HtmlNode? node = FlatTree.FirstChild(element); node is not null; node = FlatTree.NextSibling(node))
                    if (node is HtmlElement shownChild)
                        _shownChildren.Add(shownChild);
                AncestorNames among = _shownChildren.Count == 0 ? default : names.With(element);
                for (int i = _shownChildren.Count - 1; i >= 0; i--)
                    stack.Push((_shownChildren[i], style, descent, isShown, among));
                continue;
            }
            // Children pushed last to first, so they are styled in document order.
            HtmlElement? last = null;
            for (HtmlElement? child = element.FirstElementChild; child is not null; child = child.NextElementSibling)
                last = child;
            AncestorNames inside = last is null ? default : names.With(element);
            for (HtmlElement? child = last; child is not null; child = child.PreviousElementSibling)
                stack.Push((child, style, descent, isShown, inside));
        }
    }

    private readonly List<HtmlElement> _shownChildren = [];

    // What is styled again inside an element: what changed by itself, its children, or everything.
    private enum Descent : byte
    {
        None,
        Children,
        All,
    }

    // The element's style by its rules, with the end of its animations while none run.
    private ComputedStyle ComputeElement(HtmlElement element, ComputedStyle? parent, bool isRoot, out CascadeInput input)
    {
        input = new CascadeInput(MatchedRules.None, null, null, parent);
        _units = UnitsAt(Around(element));
        if (_styleBytes > MaxStyleBytes)
            return Hidden(isRoot);
        Context.Meter?.Step(StepsPerElement);
        ReadAttribute(element, "class");
        MatchedRules matched = Match(element, CssPseudoElement.None, Around(element), parent);
        DeclarationBlock? hints = PresentationalHints(element, parent?.Flow ?? default);
        DeclarationBlock? inline = InlineStyle(element);
        input = new CascadeInput(matched, hints, inline, parent);

        // A file input holds the style of its button, which other rules match than the input.
        bool hasButton = IsInput(element, "file");
        ShareKey? key =
            parent is not null && inline is null && !hasButton
                ? new ShareKey(parent, matched, CssPseudoElement.None, _units, hints)
                : null;
        if (key is { } k && _shared.TryGetValue(k, out ComputedStyle? shared))
            return shared;

        CascadedValues cascaded = Cascade(element, matched, hints, inline, parent);
        ComputedStyle style = Finish(cascaded, parent, isRoot, CssPseudoElement.None);
        if (key is { } newKey)
            _shared[newKey] = style;
        if (hasButton)
            style.FileButton = PseudoStyle(element, CssPseudoElement.FileSelectorButton, style, out _);
        return style;
    }

    private ComputedStyle ComputePseudo(HtmlElement element, CssPseudoElement pseudo, ElementStyle data, ComputedStyle? before)
    {
        ComputedStyle style = PseudoStyle(element, pseudo, data.Style, out CascadeInput input);
        return _motion is null ? style : Moved(element, pseudo, input, style, before, data.IsShown, isRoot: false);
    }

    private ComputedStyle PseudoStyle(
        HtmlElement element,
        CssPseudoElement pseudo,
        ComputedStyle elementStyle,
        out CascadeInput input
    )
    {
        input = new CascadeInput(MatchedRules.None, null, null, elementStyle);
        _units = UnitsAt(element);
        if (_styleBytes > MaxStyleBytes)
            return Hidden(isRoot: false);
        MatchedRules matched = Match(element, pseudo, element, elementStyle);
        input = input with { Matched = matched };
        var key = new ShareKey(elementStyle, matched, pseudo, _units);
        if (!_shared.TryGetValue(key, out ComputedStyle? style))
            _shared[key] = style = Finish(
                Cascade(element, matched, hints: null, inline: null, elementStyle, pseudo),
                elementStyle,
                isRoot: false,
                pseudo
            );
        return style;
    }

    private ComputedStyle Hidden(bool isRoot)
    {
        if (_hidden is not null)
            return _hidden;
        _styleIssues.AddOnce(CssIssueKind.StyleSize, "", default);
        var cascaded = new CascadedValues(default, MatchedRules.None);
        cascaded.Slots[Display.Id] = new CascadeSlot { Value = CssKeyword.Of("none") };
        return _hidden = Finish(cascaded, null, isRoot, CssPseudoElement.None);
    }

    // Those of the rules of one tree, alone and in order, or added to those of the others with their context.
    private CascadeRule[] MatchIn(
        CascadeRuleSet rules,
        HtmlElement element,
        CssPseudoElement pseudo,
        RuleReach reach,
        HtmlElement? container,
        ComputedStyle? around,
        int context,
        List<(CascadeRule Rule, int Context)>? into
    )
    {
        _candidates.Clear();
        rules.CollectCandidates(element, pseudo, withContent: false, reach, _candidates);
        List<CascadeRule> matched = _matched;
        matched.Clear();
        SelectorMatcher.Enter();
        try
        {
            foreach (CascadeRule rule in _candidates)
                if (
                    (pseudo != CssPseudoElement.Highlight || rule.Selector.PseudoElementName == _highlight)
                    && _around?.MayHold(rule.Selector.Around) != false
                    && SelectorMatcher.Matches(rule.Selector, element, Context)
                    && HoldsIn(rule, container, around)
                )
                {
                    Context.Meter?.Step(1 + rule.Block.ValueCount);
                    matched.Add(rule);
                }
        }
        finally
        {
            SelectorMatcher.Exit();
        }
        if (into is not null)
        {
            foreach (CascadeRule rule in matched)
                into.Add((rule, context));
            return [];
        }
        matched.Sort(Compare);
        return [.. matched];
    }

    private static int Compare(CascadeRule a, CascadeRule b) =>
        a.Origin != b.Origin ? a.Origin.CompareTo(b.Origin)
        : a.Layer != b.Layer ? a.Layer.Rank.CompareTo(b.Layer.Rank)
        : a.Specificity != b.Specificity ? a.Specificity.CompareTo(b.Specificity)
        : a.Order.CompareTo(b.Order);

    private CascadedValues Cascade(
        HtmlElement element,
        MatchedRules matched,
        DeclarationBlock? hints,
        DeclarationBlock? inline,
        ComputedStyle? parent,
        CssPseudoElement pseudo = CssPseudoElement.None
    )
    {
        StyleFlow flow = parent?.Flow ?? default;
        CascadedValues cascaded = CascadeIn(flow);
        // A first letter runs as the text it is in, whatever its rules say.
        if (pseudo == CssPseudoElement.FirstLetter)
            return cascaded;
        // In a vertical flow the display says it too: what keeps its content horizontal leaves that flow.
        if (
            !flow.IsVertical
            && hints is not { SetsFlow: true }
            && inline is not { SetsFlow: true }
            && !Array.Exists(matched.Rules, static rule => rule.Block.SetsFlow)
        )
            return cascaded;
        StyleFlow own = FlowOf(cascaded, parent);
        if (own == flow)
            return cascaded;
        cascaded.Release();
        Context.Meter?.Step(StepsPerElement + (hints?.ValueCount ?? 0) + (inline?.ValueCount ?? 0));
        foreach (CascadeRule rule in matched.Rules)
            Context.Meter?.Step(1 + rule.Block.ValueCount);
        return CascadeIn(own);

        CascadedValues CascadeIn(StyleFlow flow)
        {
            var cascaded = new CascadedValues(flow, matched, hints, inline, Context.Meter);
            cascaded.ApplyNormal();
            ApplyAnimations(element, cascaded, parent);
            cascaded.ApplyImportant();
            return cascaded;
        }
    }

    // The flow an element's own declarations give it (CSS Logical 1 §4), whichever flow they were applied in: what sets it is
    // no logical property.
    private StyleFlow FlowOf(CascadedValues cascaded, ComputedStyle? parent)
    {
        Dictionary<CascadeDeclaration, CssParsedDeclaration?>? substituted = null;
        VarResolver variables = Variables(cascaded, parent);
        StyleFlow around = parent?.Flow ?? default;
        CssValue? direction = Cascaded(FlowProperties.Direction);
        CssValue? mode = Cascaded(FlowProperties.WritingMode);
        bool isRightToLeft = IsInherited(direction) ? around.IsRightToLeft : direction is CssKeyword { Name: "rtl" };
        WritingMode used = IsInherited(mode) ? around.Mode : FlowProperties.ModeOf(mode);
        if (used != WritingMode.Horizontal)
        {
            UsesVertical = true;
            if (!_allowsVertical || FlowProperties.KeepsHorizontal(Cascaded(FlowProperties.Display)))
                used = WritingMode.Horizontal;
        }
        return new StyleFlow(isRightToLeft, used);

        CssValue? Cascaded(CssProperty property) => cascaded.Resolve(property.Id, variables, ref substituted, _styleIssues);
        static bool IsInherited(CssValue? value) => value is null or CssKeyword { Name: "inherit" or "unset" };
    }

    // D3: a finite animation that fills forwards shows its last keyframe's declarations; any other shows the base style.
    private void ApplyAnimations(HtmlElement element, CascadedValues cascaded, ComputedStyle? parent)
    {
        if (RunsMotion || KeyframesFor(element) is not { Count: > 0 } known)
            return;
        VarResolver? variables = null;
        Dictionary<CascadeDeclaration, CssParsedDeclaration?>? substituted = null;
        IReadOnlyList<CssValue> Longhand(CssProperty property)
        {
            CssValue? value = cascaded.Slots[property.Id].Value;
            if (value is null or CssKeyword { IsCssWide: true })
                value = cascaded.Resolve(property.Id, variables ??= Variables(cascaded, parent), ref substituted, _styleIssues);
            return Items(
                value switch
                {
                    CssKeyword { Name: "inherit" } => parent?.Get(property) ?? property.Initial,
                    null or CssKeyword { IsCssWide: true } => property.Initial,
                    _ => value,
                }
            );
        }

        IReadOnlyList<CssValue> names = Longhand(AnimationName);
        IReadOnlyList<CssValue> counts = Longhand(AnimationIterationCount);
        IReadOnlyList<CssValue> directions = Longhand(AnimationDirection);
        IReadOnlyList<CssValue> fills = Longhand(AnimationFillMode);
        for (int i = 0; i < names.Count; i++)
        {
            Context.Meter?.Step(1);
            if (names[i] is not CssCustomIdent { Name: var name } || !known.TryGetValue(name, out CssKeyframes? keyframes))
                continue;
            if (fills[i % fills.Count] is not CssKeyword { Name: "forwards" or "both" })
                continue;
            if (counts[i % counts.Count] is not CssNumericLiteral { Value: var count })
                continue;
            string direction = directions[i % directions.Count] is CssKeyword d ? d.Name : "normal";
            double offset = EndOffset(count, direction);
            Context.Meter?.Step(keyframes.Frames.Count);
            foreach ((double frameOffset, DeclarationBlock block) in keyframes.Frames)
                if (Math.Abs(frameOffset - offset) < 1e-9)
                {
                    Context.Meter?.Step(block.ValueCount);
                    cascaded.ApplyAnimation(block);
                }
        }
    }

    private static double EndOffset(double count, string direction)
    {
        double whole = Math.Floor(count);
        double progress = count - whole;
        double iteration = whole;
        if (progress == 0 && count > 0)
        {
            progress = 1;
            iteration = whole - 1;
        }
        bool odd = iteration % 2 == 1;
        bool reversed = direction switch
        {
            "reverse" => true,
            "alternate" => odd,
            "alternate-reverse" => !odd,
            _ => false,
        };
        return reversed ? 1 - progress : progress;
    }

    private static IReadOnlyList<CssValue> Items(CssValue? value) =>
        value switch
        {
            CssValueList { Separator: CssSeparator.Comma } list => list.Items,
            null => [],
            _ => [value],
        };

    // Whether any style made so far has another flow than from left to right: without one no box needs to know its flow.
    internal bool HasFlow { get; private set; }

    // Whether a style so far asked for a vertical flow, also one that was given a horizontal one.
    internal bool UsesVertical { get; private set; }

    private bool _allowsVertical = true;

    // False for a host that cannot set text vertically: every writing-mode is then computed to horizontal-tb, so that the
    // logical properties agree with what is laid out.
    internal bool AllowsVertical
    {
        get => _allowsVertical;
        set
        {
            if (_allowsVertical == value)
                return;
            _allowsVertical = value;
            if (!UsesVertical)
                return;
            _allDirty = true;
            _pending = StyleImpact.Layout;
        }
    }

    private ComputedStyle Finish(CascadedValues cascaded, ComputedStyle? parent, bool isRoot, CssPseudoElement pseudo)
    {
        VarResolver resolver = Variables(cascaded, parent);
        IReadOnlyDictionary<string, CustomValue> custom = resolver.ResolveAll();
        if (resolver.FailureSubject is { } subject && cascaded.Custom is { Count: > 0 } declared)
            _styleIssues.AddOnce(CssIssueKind.InvalidVariable, subject, declared.Values.First().Location);
        var environment = new StyleEnvironment(
            _media,
            _rootFontSize,
            _exRatio,
            _chRatio,
            _normalLineRatio,
            _rootLineHeight,
            Context.Meter,
            _units,
            _inheritedByRule,
            Fonts,
            cascaded.Flow.IsVertical
        );
        ComputedStyle style = StyleComputer.Compute(
            cascaded,
            resolver,
            custom,
            parent,
            isRoot,
            pseudo,
            environment,
            _styleIssues
        );
        HasFlow |= !style.Flow.IsDefault;
        cascaded.Release();
        long bytes = style.Bytes + resolver.LargeBytes + style.LargeValues.Sum(value => CssMemory.Of(value));
        _styleBytes += bytes;
        Kept?.Invoke(bytes);
        return style;
    }

    // The style of a box inside another that has no element: what is inherited, and the initial values.
    internal ComputedStyle Inheriting(ComputedStyle parent) =>
        _inheriting.GetValue(
            parent.Physical,
            physical =>
                Finish(new CascadedValues(physical.Flow, MatchedRules.None), physical, isRoot: false, CssPseudoElement.None)
        );

    private readonly ConditionalWeakTable<ComputedStyle, ComputedStyle> _inheriting = [];

    private VarResolver Variables(CascadedValues cascaded, ComputedStyle? parent) =>
        new(cascaded.Custom ?? EmptyDeclared, parent, _rules!.Registered, _varBudget);

    private static readonly IReadOnlyDictionary<string, CascadeDeclaration> EmptyDeclared =
        new Dictionary<string, CascadeDeclaration>();

    private DeclarationBlock? InlineStyle(HtmlElement element)
    {
        if (element.GetAttributeValue("style") is not { Length: > 0 } text)
            return null;
        if (StyleRules is { IsActive: true } rules && !rules.Allows(element, text, isAttribute: true))
            return null;
        HtmlSourcePosition at = element.SourcePosition;
        string key = "s:" + Context.Read(text);
        var location = new CssIssueLocation(null, at.Line, at.Column);
        DeclarationBlock block = AttributeBlock(
            key,
            () => CssParser.ParseDeclarationList(text, CssLimits.Default, CancellationToken.None),
            location
        );
        if (_countedStyles.Add(element) && _attributeIssues.TryGetValue(key, out var issues))
        {
            foreach ((CssIssueKind kind, string subject) in issues)
                _styleIssues.Add(kind, subject, location);
        }
        return block;
    }

    // HTML §15.4.3: width and height on images, media, tables and cells map to the dimension properties, and an
    // image's pair to its aspect ratio.
    private DeclarationBlock? PresentationalHints(HtmlElement element, StyleFlow around)
    {
        string css =
            DimensionHints(element)
            + FloatHints(element)
            + SvgPaintHints(element)
            + LegacyHints.Of(element, ReadAttribute)
            + DirectionHint(element, around);
        if (css.Length == 0)
            return null;
        return AttributeBlock(
            "h:" + css,
            () => CssParser.ParseDeclarationList(css, CssLimits.Default, CancellationToken.None),
            default
        );
    }

    // The source of a picture whose width and height an img has; null for one that has its own.
    internal Func<HtmlElement, HtmlElement?>? SourceShown { get; init; }

    private static readonly SearchValues<char> DeclarationMarks = SearchValues.Create(";{}!\\\"'");

    // A side of an svg is a CSS length, or a number of pixels.
    private static string SvgSide(string property, string? value)
    {
        if (value is null)
            return "";
        value = value.Trim(' ', '\t', '\n', '\f', '\r');
        // Nothing in it may reach the declarations behind it.
        if (value.AsSpan().ContainsAny(DeclarationMarks) || value.Count(c => c == '(') > value.Count(c => c == ')'))
            return $"{property}: 100%;";
        if (value.LastIndexOf("/*", StringComparison.Ordinal) > value.LastIndexOf("*/", StringComparison.Ordinal))
            value += "*/";
        bool isNumber = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number);
        // What is no length is as if it were not there: then a side is the whole of the room (SVG 2 §8.2, as Chrome has it).
        return !isNumber ? $"{property}: 100%; {property}: {value};"
            : double.IsFinite(number) ? $"{property}: {Math.Max(0, number).ToString("R", CultureInfo.InvariantCulture)}px;"
            : "";
    }

    private string DimensionHints(HtmlElement element)
    {
        string name = element.LocalName;
        bool replaced = name is "img" or "video" or "svg" or "iframe" or "object" || IsInput(element, "image");
        if (!replaced && name is not ("table" or "td" or "th" or "col" or "colgroup" or "tr"))
            return "";
        if (name == "svg")
            return SvgSide("width", ReadAttribute(element, "width")) + SvgSide("height", ReadAttribute(element, "height"));
        // An img in a picture has the sides of the source it shows, where that names any (HTML §4.8.2).
        HtmlElement sides = name == "img" ? SourceShown?.Invoke(element) ?? element : element;
        string? width = Dimension(ReadAttribute(sides, "width"), allowZero: replaced);
        string? height =
            name is "td" or "th" or "tr" or "table" || replaced
                ? Dimension(ReadAttribute(sides, "height"), allowZero: replaced)
                : null;
        if (name == "tr")
            width = null;
        if (width is null && height is null)
            return "";
        string css = "";
        if (width is not null)
            css += $"width: {width};";
        if (height is not null)
            css += $"height: {height};";
        if (name is "img" or "video" && width is not null && height is not null && !width.EndsWith('%') && !height.EndsWith('%'))
            css += $"aspect-ratio: auto {width[..^2]} / {height[..^2]};";
        return css;
    }

    // HTML §15.3.4, §15.4.3: align floats an image, a frame or a table, clear puts what follows a br below the floats.
    private string FloatHints(HtmlElement element)
    {
        string name = element.LocalName;
        if (name == "br")
            return ReadAttribute(element, "clear")?.ToLowerInvariant() switch
            {
                "left" => "clear: left;",
                "right" => "clear: right;",
                "all" or "both" => "clear: both;",
                _ => "",
            };
        if (name is not ("img" or "iframe" or "table") && !IsInput(element, "image"))
            return "";
        return ReadAttribute(element, "align")?.ToLowerInvariant() switch
        {
            "left" => "float: left;",
            "right" => "float: right;",
            _ => "",
        };
    }

    // HTML §15.3.6. A hint and not a rule of the sheet, which would be tried on every element.
    private string DirectionHint(HtmlElement element, StyleFlow around)
    {
        DirectionState state = ElementDirection.StateOf(element);
        if (state == DirectionState.None)
            return "";
        bool isRightToLeft = state == DirectionState.RightToLeft;
        if (state == DirectionState.Auto)
        {
            _hasAutoDirection = true;
            isRightToLeft = ElementDirection.IsRightToLeft(element, Context.Meter);
        }
        // What it inherits anyway needs no hint, which would keep it from sharing a style.
        return isRightToLeft == around.IsRightToLeft ? ""
            : isRightToLeft ? "direction: rtl;"
            : "direction: ltr;";
    }

    // Whether an element took its direction from its text, so that a change of the text may change it.
    private bool _hasAutoDirection;

    // The element that takes its direction from what a node holds, for a change in it (HTML §3.2.6.4). The meter can end the
    // script here, so this comes after everything else a change marks.
    private void MarkAutoDirection(HtmlNode? changed)
    {
        if (IsAllDirty || changed is null || !_hasAutoDirection && !TellsDirections(changed))
            return;
        int steps = 0;
        for (HtmlNode? at = changed; at is HtmlElement element; at = element.ParentNode)
        {
            steps++;
            if (ElementDirection.StateOf(element) == DirectionState.Auto)
                MarkDirection(element);
            if (ElementDirection.IsSkipped(element))
                break;
        }
        Context.Meter?.Step(steps);
    }

    // :dir() may tell what is in the element by its direction, and what is around it or beside it.
    private void MarkDirection(HtmlElement element)
    {
        if (TellsDirections(element))
            MarkStates(element);
        else
            _dirty.Add(element);
    }

    private bool TellsDirections(HtmlNode node)
    {
        foreach (SelectorFeatures features in FeaturesFor(node))
            if (features.IsState("dir"))
                return true;
        return false;
    }

    // SVG lengths in user units are CSS pixels: stroke-width="2" is 2px.
    private static string SvgLength(string attribute, string value) =>
        attribute is "stroke-width" or "font-size" or "letter-spacing" or "word-spacing"
        && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
        && double.IsFinite(number)
            ? number.ToString("R", CultureInfo.InvariantCulture) + "px"
            : value;

    // A value that could close its declaration or block is dropped, so an attribute sets its own property only.
    private string SvgPaintHints(HtmlElement element)
    {
        bool isSet = false;
        for (int i = 0; i < element.AttributeCount && !isSet; i++)
            isSet = SvgPaintNames.Contains(element.AttributeAt(i).Name);
        if (!isSet)
            return "";
        string css = "";
        foreach (string attribute in SvgPaintAttributes)
            if (ReadAttribute(element, attribute) is { } value && value.AsSpan().IndexOfAny(";{}!\\") < 0)
                css += $"{attribute}: {SvgLength(attribute, value)};";
        if (css.Length == 0)
            return "";
        for (HtmlElement? at = element; at is not null; at = at.ParentElement)
            if (at.LocalName == "svg")
                return css;
        return "";
    }

    private string? ReadAttribute(HtmlElement element, string name) =>
        element.GetAttributeValue(name) is { } text ? Context.Read(text) : null;

    private static bool IsInput(HtmlElement element, string type) =>
        element.LocalName == "input" && type.Equals(element.GetAttributeValue("type"), StringComparison.OrdinalIgnoreCase);

    // HTML §2.3.4.4, the rules for parsing dimension values: digits, a fraction, then % or nothing.
    private static string? Dimension(string? attribute, bool allowZero)
    {
        if (attribute is null)
            return null;
        ReadOnlySpan<char> text = attribute.AsSpan().TrimStart(" \t\n\f\r");
        int end = 0;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
            end++;
        if (end == 0)
            return null;
        if (end < text.Length && text[end] == '.')
        {
            int fraction = end + 1;
            while (fraction < text.Length && char.IsAsciiDigit(text[fraction]))
                fraction++;
            end = fraction == end + 1 ? end : fraction;
        }
        if (!double.TryParse(text[..end], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value))
            return null;
        if (value == 0 && !allowZero)
            return null;
        bool percent = end < text.Length && text[end] == '%';
        return value.ToString("R", CultureInfo.InvariantCulture) + (percent ? "%" : "px");
    }

    private DeclarationBlock AttributeBlock(string key, Func<List<CssDeclaration>> parse, CssIssueLocation location)
    {
        if (_attributeBlocks.TryGetValue(key, out DeclarationBlock? block))
        {
            Context.Meter?.Step(block.ValueCount);
            return block;
        }
        Context.Meter?.Step(key.Length);
        List<(CssIssueKind, string)>? issues = key.StartsWith('s') ? [] : null;
        block = DeclarationReader.Read(
            parse(),
            keyframe: false,
            issues is null ? null : (kind, subject, _) => issues.Add((kind, subject)),
            _ => location,
            isQuirky: issues is not null && _document.IsQuirksMode
        );
        long bytes = CssMemory.Entry + CssMemory.Of(key) + CssMemory.Of(block);
        if (issues is not null)
            bytes += issues.Sum(issue => CssMemory.Entry + CssMemory.Of(issue.Item2));
        if (_attributeBlocks.Count >= MaxAttributeBlocks || _attributeBytes + bytes > MaxAttributeBytes)
            ClearAttributeBlocks();
        if (issues is { Count: > 0 })
            _attributeIssues[key] = issues;
        _attributeBlocks[key] = block;
        _attributeBytes += bytes;
        return block;
    }

    private void ClearAttributeBlocks()
    {
        _attributeBlocks.Clear();
        _attributeIssues.Clear();
        _attributeBytes = 0;
    }

    // Hears about how many bytes each new style and sheet takes, so that a caller that reads HeldBytes knows when to.
    internal Action<long>? Kept { get; set; }

    // The memory of what the document's sheets, style attributes and elements make the engine keep, or some size past the
    // cap once it is passed: a page's scripts are held to it with their own.
    internal long HeldBytes(long cap)
    {
        long bytes =
            _attributeBytes
            + _sheetBytes
            + _scopeBytes
            + ContainerBytes * _containers.Count
            + HasAnswers.Bytes * _hasAnswers.Count;
        foreach (ScriptedSheet scripted in _scripted.Values)
            bytes += scripted.AddedBytes;
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Count(ComputedStyle style)
        {
            if (!seen.Add(style))
                return;
            bytes += style.Bytes - style.CustomBytes + CustomTable.Held(style.CustomProperties, seen);
            if (!ReferenceEquals(style.PassedCustomProperties, style.CustomProperties))
                bytes += CustomTable.Held(style.PassedCustomProperties, seen);
            foreach (CssValue value in style.LargeValues)
                if (seen.Add(value))
                    bytes += CssMemory.Of(value);
            if (style.FileButton is { } button)
                Count(button);
        }
        void CountValue(CssValue? value)
        {
            if (value is not null && seen.Add(value))
                bytes += CssMemory.Of(value);
        }
        foreach (ElementStyle style in _styles.Values)
        {
            Count(style.Style);
            if (style.Pseudo is { } pseudo)
                foreach (ComputedStyle part in pseudo.Values)
                    Count(part);
            if (bytes > cap)
                return bytes;
        }
        foreach (MovingElement moving in _motion?.Elements ?? [])
        {
            bytes += CopyBytes * (2L + 4 * (moving.Animations.Count + moving.Transitions.Count + moving.Scripted.Count));
            if (moving.Basis is { } basis)
                Count(basis);
            if (moving.Input.Parent is { } parent)
                Count(parent);
            foreach (RunningTransition transition in moving.Transitions)
            {
                CountValue(transition.From);
                CountValue(transition.To);
                CountValue(transition.Target);
                CountValue(transition.ReversingStart);
                CountValue(transition.Easing);
                if (bytes > cap)
                    return bytes;
            }
            foreach (RunningAnimation animation in moving.Animations)
            {
                CountValue(animation.Easing);
                foreach (ComputedStyle frame in animation.FrameStyles.Values)
                    Count(frame);
                if (bytes > cap)
                    return bytes;
            }
            if (bytes > cap)
                return bytes;
        }
        foreach (ComputedStyle copy in _copies.Values)
        {
            bytes += CopyBytes;
            Count(copy);
            if (bytes > cap)
                break;
        }
        return bytes;
    }

    private void RebuildRules()
    {
        Builds++;
        _linkIssues.Clear();
        var parsing = new CssBudget(CssBudget.MaxBytes, Context.Meter);
        List<CssSheetInput> sheets = UserAgentSheets();
        var seen = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        _appended.Clear();
        CollectSheets(_document, sheets, seen, parsing);
        foreach (ScriptedSheet adopted in Adopted)
            AddScripted(adopted, sheets);
        foreach (HtmlElement gone in _styleElementSheets.Keys.Where(e => !seen.Contains(e)).ToList())
            _styleElementSheets.Remove(gone);
        foreach (HtmlElement gone in _links.Keys.Where(e => !seen.Contains(e) && (!HasShadowTrees || TreeOf(e) is null)).ToList())
            _links.Remove(gone);
        foreach ((HtmlShadowRoot tree, ShadowScope scope) in _scopes)
            if (scope.LoadsFiles)
                _staleTrees.Add(tree);
        CascadeRuleSet? before = _rules;
        // Ended on the way, they are read again and all is styled.
        (bool wasAllDirty, _allDirty) = (_allDirty, true);
        RuleChanges? added = before?.Extend(sheets, _media, _loadSheet, _issues, parsing, _document.IsQuirksMode);
        if (added is null)
        {
            _issues.Clear();
            var reading = new CssBudget(CssBudget.MaxBytes, Context.Meter);
            _rules = CascadeRuleSet.Build(sheets, _media, _loadSheet, _issues, parsing, reading, _document.IsQuirksMode);
        }
        _allDirty = wasAllDirty || before?.IsTorn == true;
        _keyframesIn.Clear();
        FollowOutside();
        _hasNewLinks = false;
        long bytes = parsing.Taken + _rules!.Bytes;
        Kept?.Invoke(Math.Max(0, bytes - _sheetBytes));
        _sheetBytes = bytes;
        if (added is null)
            FollowRules(before, _rules, null);
        else if (!_allDirty)
        {
            _allDirty = true;
            MarkChanged(added, null, null);
            _allDirty = false;
        }
        if (HasShadowTrees)
            BuildLinkedScopes();
    }

    private CssSheetInput? StyleSheetInput(HtmlElement element, CssBudget budget)
    {
        string? type = element.GetAttributeValue("type");
        if (type is { Length: > 0 } && !IsCss(type))
            return null;
        if (_scripted.TryGetValue(element, out ScriptedSheet? scripted))
            return new CssSheetInput(scripted.Sheet, CssOrigin.Author, scripted.Media ?? MediaOf(element), null, 0, 0)
            {
                Scripted = scripted,
            };
        // One past the budget is left out, its text not even gathered.
        string text = budget.IsSpent ? "" : string.Concat(ChildTexts(element));
        if (!budget.IsSpent && !Counts(element, text))
            return null;
        ParsedSheet? sheet;
        if (HasShadowTrees && TreeOf(element) is not null)
        {
            // The trees of one component write the same text.
            if (_sheetsByText.Count >= MaxSharedSets)
                _sheetsByText.Clear();
            if (!_sheetsByText.TryGetValue(text, out sheet))
                _sheetsByText[text] = sheet = new ParsedSheet(text);
        }
        else if (!_styleElementSheets.TryGetValue(element, out sheet) || sheet.Text != text)
            _styleElementSheets[element] = sheet = new ParsedSheet(text, sheet);
        HtmlSourcePosition at = element.SourcePosition;
        return new CssSheetInput(
            sheet.Read(budget),
            CssOrigin.Author,
            MediaOf(element),
            null,
            at.IsKnown ? at.Line - 1 : 0,
            at.IsKnown ? at.Column + "<style>".Length - 1 : 0
        );
    }

    private bool Counts(HtmlElement style, string? text = null) =>
        StyleRules is not { IsActive: true } rules
        || rules.Allows(style, text ?? string.Concat(ChildTexts(style)), isAttribute: false);

    internal static IEnumerable<string> ChildTexts(HtmlElement element)
    {
        for (HtmlNode? child = element.FirstChild; child is not null; child = child.NextSibling)
            if (child is HtmlTextNode text)
                yield return text.Text;
    }

    private CssSheetInput? LinkInput(HtmlElement element, HashSet<HtmlElement> seen, CssBudget budget)
    {
        if (element.GetAttributeValue("rel") is not { } rel || element.GetAttributeValue("href") is not { Length: > 0 } href)
            return null;
        string[] relations = rel.ToLowerInvariant().Split([' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (!relations.Contains("stylesheet"))
        {
            if (relations.Contains("preload"))
                Preload(element, href, seen);
            else if (ModuleNamed is { } named && relations.Contains("modulepreload") && MediaOf(element).Matches(_media))
                named(element, href);
            return null;
        }
        if (relations.Contains("alternate") || element.HasAttribute("disabled"))
            return null;
        LinkState state = StateOf(element, seen, preloads: false);
        MediaQueryList media = MediaOf(element);
        if (!media.Matches(_media))
        {
            Settle(element, state, loaded: true);
            return null;
        }
        CssLoadedSheet? loaded = Load(element, href, state);
        if (!ReferenceEquals(loaded, CssLoadedSheet.Pending))
        {
            if (loaded is null)
                AddNotLoaded(element, href);
            state.Sheet = loaded is { HasText: true } ? loaded : null;
            Settle(element, state, loaded: state.Sheet is not null);
        }
        if (state.Sheet is not null && _scripted.TryGetValue(element, out ScriptedSheet? scripted))
            return new CssSheetInput(scripted.Sheet, CssOrigin.Author, scripted.Media ?? media, scripted.Source, 0, 0);
        return state.Sheet is { } sheet
            ? new CssSheetInput(sheet.Read(budget), CssOrigin.Author, media, sheet.Location, 0, 0)
            : null;
    }

    // A preload link shows nothing: its file is read so that the link can tell of it, and a sheet is then there when a
    // link names it. One of a kind browsers do not know is left alone.
    private void Preload(HtmlElement element, string href, HashSet<HtmlElement> seen)
    {
        string kind = PreloadKind(element);
        if (kind.Length == 0)
            return;
        if (kind == "style" && element.GetAttributeValue("type") is { Length: > 0 } type && !IsCss(type))
            return;
        if (!MediaOf(element).Matches(_media))
            return;
        LinkState state = StateOf(element, seen, preloads: true);
        if (kind != "style")
        {
            if (!state.IsSettled && IsReadable?.Invoke(element, href, state.From, kind) is { } isReadable)
                Settle(element, state, isReadable);
            return;
        }
        CssLoadedSheet? loaded = Load(element, href, state);
        if (ReferenceEquals(loaded, CssLoadedSheet.Pending))
            return;
        if (loaded is null)
            AddNotLoaded(element, href);
        Settle(element, state, loaded: loaded is { HasText: true });
    }

    private CssLoadedSheet? Load(HtmlElement link, string href, LinkState state) =>
        LoadLink is { } load ? load(link, href, state.From) : _loadSheet?.Invoke(href, null);

    // The kind of file a link's `as` names, or "" for none that is preloaded.
    internal static string PreloadKind(HtmlElement link) =>
        link.GetAttributeValue("as")?.ToLowerInvariant()
            is ("style" or "script" or "image" or "font" or "fetch" or "track")
                and var kind
            ? kind
            : "";

    // What became of a link's file; a link that turns from a preload into a sheet starts anew.
    private LinkState StateOf(HtmlElement element, HashSet<HtmlElement> seen, bool preloads)
    {
        seen.Add(element);
        if (!_links.TryGetValue(element, out LinkState? state) || state.Preloads != preloads)
            _links[element] = state = new LinkState { Preloads = preloads, From = DocumentBase?.Invoke() };
        return state;
    }

    private void AddNotLoaded(HtmlElement element, string href)
    {
        HtmlSourcePosition at = element.SourcePosition;
        _linkIssues.Add(CssIssueKind.SheetNotLoaded, href, new CssIssueLocation(null, at.Line, at.Column));
    }

    private static bool IsCss(string type) => type.Equals("text/css", StringComparison.OrdinalIgnoreCase);

    private void Settle(HtmlElement link, LinkState state, bool loaded)
    {
        if (state.IsSettled)
            return;
        (state.IsSettled, state.IsLoaded) = (true, loaded);
        LinkSettled?.Invoke(link, loaded);
    }

    private static MediaQueryList MediaOf(HtmlElement element) =>
        element.GetAttributeValue("media") is { Length: > 0 } media ? ParseMedia(media) : MediaQueryList.All;

    internal static MediaQueryList ParseMedia(string text) => MediaQueryList.Parse(CssDeclarationParser.Components(text));

    private static CssPseudoElement ParsePseudo(string name) =>
        name.ToLowerInvariant() switch
        {
            "::before" or ":before" => CssPseudoElement.Before,
            "::after" or ":after" => CssPseudoElement.After,
            "::marker" => CssPseudoElement.Marker,
            "::placeholder" => CssPseudoElement.Placeholder,
            "::selection" => CssPseudoElement.Selection,
            "::backdrop" => CssPseudoElement.Backdrop,
            "::file-selector-button" => CssPseudoElement.FileSelectorButton,
            "::first-letter" or ":first-letter" => CssPseudoElement.FirstLetter,
            _ when NameIn(name) is not null => CssPseudoElement.Highlight,
            _ => throw new ArgumentException($"'{name}' is not a supported pseudo-element.", nameof(name)),
        };

    private bool IsConnected(HtmlNode node) => FlatTree.IsIn(_document, node);

    // :hover, :active and :focus-within match ancestors too: the elements whose state changed are those around one of the two
    // and not around both.
    private void ChangeState(HtmlElement? old, HtmlElement? now, PointerStates state)
    {
        if (old == now)
            return;
        var around = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        for (HtmlElement? e = now; e is not null; e = Around(e))
            around.Add(e);
        HtmlElement? common = old;
        for (; common is not null && !around.Contains(common); common = Around(common))
            MarkIfRead(common, state);
        for (HtmlElement? e = now; e is not null && e != common; e = Around(e))
            MarkIfRead(e, state);
    }

    private void OnChildInserted(HtmlNode parent, HtmlNode child)
    {
        if (!IsConnected(parent))
            return;
        if (TouchesSheets(parent, child))
        {
            SheetsChanged(parent);
            _hasNewLinks |= child.LocalNameIs("link") || child.DescendantElements().Any(e => e.LocalName == "link");
        }
        // The links in the shadow trees of what came are asked for when the rules are built.
        if (
            HasShadowTrees
            && child is HtmlElement
            && FlatTree.ComposedDescendants(child).Any(e => e.LocalNameIs("link") && TreeOf(e) is not null)
        )
            _sheetsDirty = _hasNewLinks = true;
        Raise(StyleImpact.Layout);
        MarkFieldContainers(parent);
        Touch(parent as HtmlElement ?? (parent as HtmlShadowRoot)?.Host);
        _formsChanged |= NamesForm(child);
        if (parent is HtmlElement or HtmlShadowRoot)
            MarkRegrouped(parent, child, came: true);
        else
            _allDirty = true;
        MarkSlots(child, parent);
        MarkAutoDirection(parent);
    }

    // A slot that came or went shows other children of its host.
    private void MarkSlots(HtmlNode child, HtmlNode parent)
    {
        if (
            HasShadowTrees
            && child is HtmlElement element
            && (HtmlShadowRoot.IsSlot(element) || element.DescendantElements().Any(HtmlShadowRoot.IsSlot))
            && TreeOf(parent) is { } root
        )
            MarkReslotted(root);
    }

    private void OnShadowAttached(HtmlElement host)
    {
        if (!IsConnected(host))
            return;
        Raise(StyleImpact.Layout);
        Touch(host);
        if (!IsAllDirty)
            Force(host);
    }

    private void SheetsChanged(HtmlNode changed)
    {
        if (changed is HtmlElement { LocalName: "style" } style)
        {
            _disabledStyles.Remove(style);
            _scripted.Remove(style);
        }
        TreeSheetsChanged(HasShadowTrees && TreeOf(changed) is { } root ? root : _document);
    }

    private void OnChildRemoved(HtmlNode parent, HtmlNode child)
    {
        if (!IsConnected(parent))
            return;
        if (child is HtmlElement removed)
        {
            foreach (HtmlNode node in FlatTree.ComposedDescendants(removed))
                if (node is HtmlElement gone)
                    Forget(gone);
            DropStates(parent as HtmlElement ?? (parent as HtmlShadowRoot)?.Host);
        }
        if (TouchesSheets(parent, child))
            SheetsChanged(parent);
        Raise(StyleImpact.Layout);
        MarkFieldContainers(parent);
        Touch(parent as HtmlElement ?? (parent as HtmlShadowRoot)?.Host);
        _formsChanged |= NamesForm(child);
        if (parent is HtmlElement or HtmlShadowRoot)
            MarkRegrouped(parent, child, came: false);
        else
            _allDirty = true;
        MarkSlots(child, parent);
        MarkAutoDirection(parent);
    }

    // An element taken out of the document is no longer hovered, active, focused or targeted. The element it was taken out of
    // stays hovered and active, with its ancestors, as it was through it.
    private void DropStates(HtmlElement? parent)
    {
        bool IsGone(HtmlElement? element) => element is not null && !IsConnected(element);
        if (!IsGone(Context.Hovered) && !IsGone(Context.Active) && !IsGone(Context.Focused) && !IsGone(Context.Target))
            return;
        if (IsGone(Context.Hovered))
            Context.Hovered = parent;
        if (IsGone(Context.Active))
            Context.Active = parent;
        if (IsGone(Context.Focused))
            Context.Focused = null;
        if (IsGone(Context.Target))
            Context.Target = null;
        _allDirty = true;
    }

    private void Forget(HtmlElement element)
    {
        _motion?.Cancel(element);
        _styles.Remove(element);
        _shown.Remove(element);
        ForgetContainer(element);
        _dirty.Remove(element);
        _forced.Remove(element);
        _searched.Remove(element);
        _searchedNear.Remove(element);
        _restated.Remove(element);
        _regrouped.Remove(element);
        _hasAnswers.Forget(element);
        _countedStyles.Remove(element);
        _disabledStyles.Remove(element);
        _links.Remove(element);
        _scripted.Remove(element);
        if (element.ShadowRoot is { } root)
        {
            _searched.Remove(root);
            _searchedNear.Remove(root);
            _restated.Remove(root);
            _regrouped.Remove(root);
            ForgetScope(root);
        }
    }

    private void OnAttributeChanged(HtmlElement element, string name, string? oldValue)
    {
        if (!IsConnected(element))
            return;
        if (element.LocalName is "style" or "link")
        {
            // Another file or type is another sheet; other media are the same one.
            if (
                name.Equals("href", StringComparison.OrdinalIgnoreCase) || name.Equals("type", StringComparison.OrdinalIgnoreCase)
            )
                _scripted.Remove(element);
            else if (
                name.Equals("media", StringComparison.OrdinalIgnoreCase) && _scripted.TryGetValue(element, out ScriptedSheet? its)
            )
                its.MediaText = null;
            if (HasShadowTrees && TreeOf(element) is { } root)
                TreeSheetsChanged(root);
            _sheetsDirty = true;
        }
        if (element.LocalName == "link")
        {
            _hasNewLinks = true;
            // Naming a sheet, the same one too, asks for it again.
            if (name.Equals("href", StringComparison.OrdinalIgnoreCase) && _links.TryGetValue(element, out LinkState? link))
                (link.IsSettled, link.From) = (false, DocumentBase?.Invoke());
        }
        string? value = element.GetAttributeValue(name);
        if (value == oldValue)
            return;
        _formsChanged |= name.Equals("form", StringComparison.OrdinalIgnoreCase);
        StyleImpact impact = ImpactOf(element, name);
        Raise(impact);
        if (impact == StyleImpact.Layout)
            Touch(element);
        // The letters of all that is in the element follow its language (text-transform).
        _touchesAll |= name.EndsWith("lang", StringComparison.OrdinalIgnoreCase);
        if (HasShadowTrees && Reslots(element, name) is { } tree)
            MarkReslotted(tree);
        MarkAttribute(element, name, oldValue, value);
        if (
            !IsAllDirty
            && element.LocalName == "input"
            && name.Equals("value", StringComparison.OrdinalIgnoreCase)
            && ElementDirection.StateOf(element) == DirectionState.Auto
        )
            MarkDirection(element);
        if (name.Equals("dir", StringComparison.OrdinalIgnoreCase))
            MarkAutoDirection(element.ParentNode);
    }

    // The shadow tree in which an attribute says which slot shows an element, or what a slot shows.
    private static HtmlShadowRoot? Reslots(HtmlElement element, string name)
    {
        if (name.Equals("slot", StringComparison.OrdinalIgnoreCase))
            return element.ParentElement?.ShadowRoot;
        return name.Equals("name", StringComparison.OrdinalIgnoreCase) && HtmlShadowRoot.IsSlot(element) ? TreeOf(element) : null;
    }

    // What a changed attribute asks for besides the style: a layout, unless layout is known not to read it.
    private StyleImpact ImpactOf(HtmlElement element, string name)
    {
        if (_shownAttributes.Contains(name))
            return StyleImpact.Layout;
        // The parts of an inline svg have no boxes: its shapes are read as they are painted.
        for (HtmlElement? e = element.ParentElement; e is not null; e = e.ParentElement)
            if (e.LocalName == "svg")
                return StyleImpact.Paint;
        if (name.Equals("disabled", StringComparison.OrdinalIgnoreCase))
            return StyleImpact.Paint;
        return
            StyledAttributes.Contains(name)
            || name.StartsWith("data-", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("aria-", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("on", StringComparison.OrdinalIgnoreCase)
            ? StyleImpact.None
            : StyleImpact.Layout;
    }

    private void OnCharacterDataChanged(HtmlNode node)
    {
        if (!IsConnected(node) || node.ParentNode is not { } holder)
            return;
        if (holder is not HtmlElement parent)
        {
            Raise(StyleImpact.Layout);
            if (holder is HtmlShadowRoot { Host: var host })
            {
                Touch(host);
                MarkText(holder);
            }
            return;
        }
        if (parent.LocalName == "style")
            SheetsChanged(parent);
        else
            MarkText(parent);
        Raise(StyleImpact.Layout);
        Touch(parent.ShadowRoot?.SlotOf(node) ?? parent);
        MarkAutoDirection(parent);
    }

    private static bool TouchesSheets(HtmlNode parent, HtmlNode child) =>
        parent is HtmlElement { LocalName: "style" }
        || (
            child is HtmlElement element
            && (element.LocalName is "style" or "link" || element.DescendantElements().Any(e => e.LocalName is "style" or "link"))
        );

    // A link's sheet, which stands until the one it names now is read, and whether that was read or could not be.
    private sealed class LinkState
    {
        internal CssLoadedSheet? Sheet { get; set; }

        // Whether the link only reads its file ahead.
        internal bool Preloads { get; init; }

        internal bool IsSettled { get; set; }

        internal bool IsLoaded { get; set; }

        internal string? From { get; set; }
    }

    private sealed class ElementStyle(ComputedStyle style)
    {
        internal ComputedStyle Style { get; } = style;

        // Whether a rule may give the element a ::before or an ::after box; null until a layout asks.
        internal bool? HasBefore;

        // Neither it nor what it is in has display: none.
        internal bool IsShown { get; set; } = true;

        internal bool? HasAfter;

        // Whether a rule gives the element a ::first-letter; null until a layout asks.
        internal bool? HasFirstLetter;

        internal Dictionary<CssPseudoElement, ComputedStyle>? Pseudo { get; set; }
    }

    // Style sharing: elements under the same parent style that match the same rules, with no style attribute and the same
    // presentational hints, get one computed style, and so do the pseudo-elements of elements that share one.
    internal readonly struct ShareKey(
        ComputedStyle parent,
        MatchedRules matched,
        CssPseudoElement pseudo,
        ContainerUnits? units,
        DeclarationBlock? hints = null
    ) : IEquatable<ShareKey>
    {
        private readonly DeclarationBlock? _hints = hints;
        private readonly ComputedStyle _parent = parent;
        private readonly CascadeRule[] _rules = matched.Rules;
        private readonly int[]? _contexts = matched.Contexts;
        private readonly CssPseudoElement _pseudo = pseudo;
        private readonly ContainerUnits? _units = units;

        public bool Equals(ShareKey other) =>
            ReferenceEquals(_parent, other._parent)
            && _pseudo == other._pseudo
            && ReferenceEquals(_hints, other._hints)
            && Equals(_units, other._units)
            && _rules.AsSpan().SequenceEqual(other._rules, ReferenceEqualityComparer.Instance)
            && _contexts.AsSpan().SequenceEqual(other._contexts);

        public override bool Equals(object? obj) => obj is ShareKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(RuntimeHelpers.GetHashCode(_parent));
            hash.Add((int)_pseudo);
            hash.Add(_hints is null ? 0 : RuntimeHelpers.GetHashCode(_hints));
            foreach (CascadeRule rule in _rules)
                hash.Add(RuntimeHelpers.GetHashCode(rule));
            return hash.ToHashCode();
        }
    }

    private sealed class Observer(StyleEngine engine, IHtmlMutationObserver? next) : IHtmlMutationObserver
    {
        internal IHtmlMutationObserver? Next { get; } = next;

        public void ShadowAttached(HtmlElement host)
        {
            Next?.ShadowAttached(host);
            engine.OnShadowAttached(host);
        }

        public void ChildInserted(HtmlNode parent, HtmlNode child)
        {
            Next?.ChildInserted(parent, child);
            engine.OnChildInserted(parent, child);
        }

        public void ChildRemoved(HtmlNode parent, HtmlNode child, HtmlNode? previous)
        {
            Next?.ChildRemoved(parent, child, previous);
            engine.OnChildRemoved(parent, child);
        }

        public void AttributeChanged(HtmlElement element, string name, string? oldValue)
        {
            Next?.AttributeChanged(element, name, oldValue);
            engine.OnAttributeChanged(element, name, oldValue);
        }

        public void CharacterDataChanged(HtmlNode node, string? oldValue)
        {
            Next?.CharacterDataChanged(node, oldValue);
            engine.OnCharacterDataChanged(node);
        }
    }
}
