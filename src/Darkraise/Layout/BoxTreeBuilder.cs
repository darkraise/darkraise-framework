using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>Builds the box tree of a styled document (CSS Display 3 §2, CSS 2.1 §9.2).</summary>
internal sealed class BoxTreeBuilder(
    StyleEngine styles,
    IReadOnlyList<HtmlElement>? topLayer = null,
    bool scripting = false,
    LayoutBudget? budget = null,
    LayoutReuse? reuse = null,
    bool readsListItems = false,
    Func<HtmlElement, bool>? isBroken = null,
    Func<CssUrl, HtmlElement?, ImageSize?>? pictureSizes = null
)
{
    // A box built counts as this many steps of the meter.
    private const int StepsPerBox = 8;

    private readonly LayoutBudget _budget = budget ?? new LayoutBudget(meter: null);

    private readonly List<LayoutBox> _top = [];

    private readonly List<LayoutIssue> _issues = [];
    private readonly Dictionary<(LayoutIssueKind, string), LayoutIssue> _reported = [];

    // The numbers of the lists around, innermost last; the first is the document's own.
    private readonly List<ListCounter> _counters = [new ListCounter(1, 1)];

    private GeneratedContent? _generated;

    private GeneratedContent Generated =>
        _generated ??= new GeneratedContent(styles, _budget, name => Report(LayoutIssueKind.ListStyle, name))
        {
            ReadsListItems = readsListItems,
        };

    // The slots the spanning cells of the document's tables cover so far.
    private long _spanArea;
    private ItemScope _around;
    private int _annotationsAround;

    // The root's style and the flow of the page, once a style has one.
    private (ComputedStyle? Style, StyleFlow Flow) _page;

    // The boxes the last layout had for the elements in the one being built; null where there are none to take over.
    private Dictionary<HtmlElement, LayoutBox>? _last;

    // The first letter looked for in the box being built.
    private FirstLetter? _letter;

    // The outermost list whose numbers were asked for.
    private int _countedIn = int.MaxValue;
    private int _reports;

    // Boxes were taken over, or may be by the next layout, that are not what a new tree has: the content did not fit, a counter
    // that the lists built before it were not known to matter to was read, or the boxes have flows.
    internal bool IsMisled { get; private set; }

    // Whether a box may have another flow than from left to right. Such a page is laid out anew each time: what a box was laid out
    // for does not say which way its container runs, nor in which frame its numbers are.
    internal bool HasFlows => styles.HasFlow || styles.UsesVertical;

    // Whether the document writes the numbers of list items by a counter, which every list then counts on.
    internal bool ReadsListItems => _generated?.ReadsListItems ?? readsListItems;

    internal IReadOnlyList<LayoutIssue> Issues => _issues;

    // The boxes of the top layer (the modal dialogs), the lowest first, each after its backdrop: outside the root's tree,
    // whose clips, transforms and stacking do not reach them.
    internal IReadOnlyList<LayoutBox> TopLayer => _top;

    // Whether a box of the page lays its content out vertically, and the boxes have the styles of their frames.
    internal bool IsVertical { get; private set; }

    internal LayoutBox? Build(HtmlDocument document)
    {
        styles.Update();
        if (document.DocumentElement is not { } root || styles.StyleOf(root) is not { } style)
            return null;
        if (style.Keyword(BoxStyles.Display) == "none")
            return null;
        var box = new LayoutBox(BoxKind.Block, style, root);
        if (styles.HasFlow)
            _page = (style, box.Flow = BoxFlows.OfPage(styles, root, style));
        Generated.Count(root, style);
        _last = reuse?.OfRoot(_budget);
        AddChildren(root, style, box, Propagate([], style, box.Kind), depth: 1);
        Fix(box);
        if (_top.Count > 0)
            OrderTopLayer();
        if (styles.HasFlow)
        {
            var flows = new BoxFlows(_budget, Report);
            flows.Assign(box, _top);
            IsVertical = flows.IsVertical;
        }
        if (styles is { AllowsVertical: false, UsesVertical: true })
            Report(LayoutIssueKind.WritingMode, "text of this page");
        IsMisled |= _budget.IsContentCut || ReadsListItems && !readsListItems || HasFlows;
        return box;
    }

    private void Report(LayoutIssueKind kind, string subject)
    {
        _reports++;
        if (_reported.TryGetValue((kind, subject), out LayoutIssue? issue))
            issue.Count++;
        else if (_issues.Count < LayoutLimits.MaxIssues)
            _issues.Add(_reported[(kind, subject)] = new LayoutIssue(kind, subject));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ReportBackgrounds(ComputedStyle style)
    {
        for (int i = CutGradients(style, PaintStyles.BackgroundImage); i > 0; i--)
            Report(LayoutIssueKind.GradientStops, PaintStyles.BackgroundImage.Name);
        for (int i = CutGradients(style, PaintStyles.MaskImage); i > 0; i--)
            Report(LayoutIssueKind.GradientStops, PaintStyles.MaskImage.Name);
        if (style.NamesMaskElement())
            Report(LayoutIssueKind.MaskElement, PaintStyles.MaskImage.Name);
    }

    // Whether two styles of a box have the same issues with their pictures.
    internal static bool ReportsAlike(ComputedStyle a, ComputedStyle b) =>
        CutGradients(a, PaintStyles.BackgroundImage) == CutGradients(b, PaintStyles.BackgroundImage)
        && CutGradients(a, PaintStyles.MaskImage) == CutGradients(b, PaintStyles.MaskImage)
        && a.NamesMaskElement() == b.NamesMaskElement();

    // How many gradients of a box with the style are cut, each of which is an issue.
    private static int CutGradients(ComputedStyle style, CssProperty property) =>
        style.Layers(property).Count(layer => layer is CssGradient { Stops.Count: > LayoutLimits.MaxGradientStops });

    private IReadOnlyList<ComputedStyle> Propagate(IReadOnlyList<ComputedStyle> outer, ComputedStyle style, BoxKind kind) =>
        Propagate(outer, style, kind, _budget);

    // The decorating boxes a box's descendants see: an atomic inline, a float and a box out of the flow start afresh (CSS Text
    // Decoration 3 §2.1).
    internal static IReadOnlyList<ComputedStyle> Propagate(
        IReadOnlyList<ComputedStyle> outer,
        ComputedStyle style,
        BoxKind kind,
        LayoutBudget budget
    )
    {
        bool isApart = kind == BoxKind.Atomic || style.Floats() || style.Keyword(BoxStyles.Position) is "absolute" or "fixed";
        IReadOnlyList<ComputedStyle> start = isApart ? [] : outer;
        return style.HasTextDecoration() && budget.TakeContent(8L * start.Count) ? [.. start, style] : start;
    }

    // Depth: the element's own, the root element's being 1.
    private void AddChildren(
        HtmlElement element,
        ComputedStyle style,
        LayoutBox into,
        IReadOnlyList<ComputedStyle> decorations,
        int depth
    )
    {
        GeneratedContent.Outside outside = Generated.Enter(Containment.ContainsStyle(style));
        if (styles.MayGenerateContent(element, CssPseudoElement.Before))
            AddGenerated(element, "::before", into, decorations);
        for (
            HtmlNode? node = FlatTree.FirstChild(element);
            node is not null && !_budget.IsContentCut;
            node = FlatTree.NextSibling(node)
        )
        {
            _budget.Step(StepsPerBox);
            switch (node)
            {
                case HtmlTextNode text when _budget.TakeText(text.Text) is { Length: > 0 } shown:
                    AddText(
                        new LayoutBox(BoxKind.Text, style, null)
                        {
                            Node = text,
                            Text = shown,
                            Decorations = decorations,
                        },
                        into
                    );
                    break;
                case HtmlElement child when depth >= LayoutLimits.MaxTreeDepth:
                    Report(LayoutIssueKind.TreeDepth, child.LocalName);
                    break;
                case HtmlElement child:
                    AddElement(child, into, decorations, depth + 1);
                    break;
            }
        }
        if (styles.MayGenerateContent(element, CssPseudoElement.After))
            AddGenerated(element, "::after", into, decorations);
        Generated.Leave(outside);
    }

    private void AddText(LayoutBox text, LayoutBox into)
    {
        into.Children.Add(text);
        if (_letter is { IsOver: false } search)
            FindLetter(search, text, into);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void FindLetter(FirstLetter search, LayoutBox text, LayoutBox into)
    {
        LetterKind kind = FirstLetter.Find(text.Text, text.Style, _budget, out int length);
        if (search.Waiting is { } waiting)
        {
            search.IsOver = true;
            if (kind is LetterKind.Letter or LetterKind.Punctuation && !FirstLetter.StartsWithSpace(text.Text))
                Split(search.Element, waiting.Text, waiting.Text.Text.Length, waiting.Parent);
            if (waiting.Parent.HoldsFloats)
            {
                search.HoldFloat();
                into.HoldsFloats = true;
            }
            return;
        }
        if (kind == LetterKind.Punctuation)
            search.Waiting = (into, text);
        search.IsOver = kind is LetterKind.Letter or LetterKind.None;
        if (kind == LetterKind.Letter)
            Split(search.Element, text, length, into);
    }

    // Puts the first characters of a text into a box of their own.
    private void Split(HtmlElement element, LayoutBox text, int length, LayoutBox into)
    {
        int at = into.Children.LastIndexOf(text);
        if (at < 0)
            return;
        _budget.Step(into.Children.Count - at);
        if (!_budget.TakeBox() || !_budget.TakeBox())
            return;
        ComputedStyle style = styles.StyleOfFirstLetter(element, text.Style);
        ReportBackgrounds(style);
        bool floats = IsFloat(style, into);
        BoxKind kind = floats ? BoxKind.Block : BoxKind.Inline;
        var letter = new LayoutBox(kind, style, null)
        {
            IsFloat = floats,
            ChildrenInline = floats,
            StyledBy = element,
            Pseudo = "::first-letter",
        };
        letter.Children.Add(
            new LayoutBox(BoxKind.Text, style, null)
            {
                Node = text.Node,
                Origin = text.Origin,
                IsInFirstLetter = true,
                Text = text.Text[..length],
                Decorations = Propagate(text.Decorations, style, kind),
            }
        );
        into.Children[at] = letter;
        into.HoldsFloats |= floats;
        if (length < text.Text.Length)
            into.Children.Insert(
                at + 1,
                new LayoutBox(BoxKind.Text, text.Style, null)
                {
                    Node = text.Node,
                    NodeStart = length,
                    Origin = text.Origin,
                    Text = text.Text[length..],
                    Decorations = text.Decorations,
                }
            );
    }

    // What is looked for inside a box: its own first letter, that of a box around it, or none.
    private FirstLetter? LetterIn(LayoutBox box, HtmlElement? element)
    {
        bool isContainer =
            box.Kind != BoxKind.Inline
            && box.Replaced == ReplacedKind.None
            && box.Part is TablePart.None or TablePart.Cell or TablePart.Caption
            && !box.Style.IsFlexContainer()
            && !box.Style.IsGridContainer();
        if (isContainer && element is not null && styles.HasFirstLetter(element))
            return new FirstLetter(element);
        bool isInFlow = !box.IsOutOfFlow && !box.IsFloat;
        return isInFlow && (box.Kind == BoxKind.Inline || box.Kind == BoxKind.Block && isContainer) ? _letter : null;
    }

    // Behind a box in flow that is not inline no first letter of a box around it is looked for.
    private static void EndLetter(FirstLetter? search, LayoutBox box)
    {
        if (search is not null && box is { Kind: not BoxKind.Inline, IsOutOfFlow: false, IsFloat: false })
            search.IsOver = true;
        else if (search is { IsOver: false })
            search.Close(box);
    }

    private void AddElement(HtmlElement element, LayoutBox into, IReadOnlyList<ComputedStyle> decorations, int depth)
    {
        if (styles.StyleOf(element) is not { } style)
            return;
        string display = style.Keyword(BoxStyles.Display);
        string name = element.LocalName;
        // Chrome's user agent sheet hides an audio element without controls, !important. Nothing draws an element of
        // another language than HTML and SVG.
        if (display == "none" || name == "audio" && !element.HasAttribute("controls") || element.Foreign is not null)
            return;
        _budget.Step(topLayer?.Count ?? 0);
        if (!_budget.TakeBox())
            return;
        int own = Generated.Count(element, style);
        if (topLayer is not null && topLayer.Contains(element))
        {
            AddTopLayer(element, style, depth);
            Generated.End(own);
            return;
        }
        bool list = name is "ol" or "ul" or "menu" or "dir";
        if (list)
            _counters.Add(ListCounter.For(element));
        if (display == "contents")
            AddChildren(element, style, into, decorations, depth);
        else
            AddBox(element, style, display, into, decorations, depth + WrappersBetween(into.Part, PartOf(display)));
        if (list)
            _counters.RemoveAt(_counters.Count - 1);
        Generated.End(own);
    }

    // How many anonymous table parts come between a box and one in it (CSS 2.1 §17.2.1), which are as deep as elements are.
    private static int WrappersBetween(TablePart outer, TablePart inner)
    {
        return (Within(inner) - Inside(outer) + 4) % 4;

        // Where a part belongs: in a cell or outside a table, in a table, in a row group, in a row.
        static int Within(TablePart part) =>
            part switch
            {
                TablePart.None or TablePart.Table => 0,
                TablePart.Row => 2,
                TablePart.Cell => 3,
                _ => 1,
            };

        static int Inside(TablePart part) =>
            part switch
            {
                TablePart.Table => 1,
                TablePart.RowGroup => 2,
                TablePart.Row => 3,
                _ => 0,
            };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AddTopLayer(HtmlElement element, ComputedStyle style, int depth)
    {
        ComputedStyle backdrop = styles.GetComputedStyle(element, "::backdrop");
        if (backdrop.Keyword(BoxStyles.Display) != "none")
            _top.Add(
                new LayoutBox(BoxKind.Block, backdrop, null)
                {
                    IsOutOfFlow = true,
                    HitElement = element,
                    StyledBy = element,
                    Pseudo = "::backdrop",
                }
            );
        var holder = new LayoutBox(BoxKind.Block, style, null);
        // Blockified (CSS Display 3 §2.7), whatever position the page gives it: a column or a contents has no box of its own.
        string display = style.Keyword(BoxStyles.Display) switch
        {
            "flex" or "inline-flex" => "flex",
            "grid" or "inline-grid" => "grid",
            "table" or "inline-table" => "table",
            _ => "block",
        };
        (ItemScope, Dictionary<HtmlElement, LayoutBox>?, FirstLetter?) around = (_around, _last, _letter);
        (_around, _last, _letter) = (default, null, null);
        AddBox(element, style, display, holder, [], depth);
        (_around, _last, _letter) = around;
        if (holder.Children is not [var box])
            return;
        (box.IsOutOfFlow, box.IsFloat) = (true, false);
        _top.Add(box);
    }

    private void OrderTopLayer()
    {
        var order = new Dictionary<HtmlElement, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < topLayer!.Count; i++)
            order[topLayer[i]] = i;
        LayoutBox[] sorted = [.. _top.OrderBy(box => order[box.Element ?? box.HitElement!])];
        _top.Clear();
        _top.AddRange(sorted);
    }

    private void AddBox(
        HtmlElement element,
        ComputedStyle style,
        string display,
        LayoutBox into,
        IReadOnlyList<ComputedStyle> decorations,
        int depth
    )
    {
        string name = element.LocalName;
        if (name is "br" or "wbr" && _letter is { } ending)
            ending.IsOver = true;
        if (name == "br")
        {
            into.Children.Add(new LayoutBox(BoxKind.LineBreak, style, element));
            return;
        }
        // A word break opportunity has no box of its own (getClientRects() is empty in Chrome).
        if (name == "wbr")
        {
            into.Children.Add(new LayoutBox(BoxKind.Text, style, null) { Text = "\u200B", StyledBy = element });
            return;
        }
        if (display is "table-column" or "table-column-group")
        {
            AddColumn(element, style, PartOf(display), into, decorations, depth);
            return;
        }
        LayoutBox? last = _last?.GetValueOrDefault(element);
        FirstLetter? letter = _letter is { IsOver: false } ? _letter : null;
        // A letter found in a box for one around it is that box's until the next layout.
        bool isSearched = letter is not null && !IsOutOfFlow(style) && !IsFloat(style, into);
        if (last is not null && !isSearched && TakeOver(last, element, style, into, decorations, depth))
            return;
        Mark mark = StartMark();
        ReportBackgrounds(style);
        ReplacedKind replaced = ReplacedLayout.KindOf(element, scripting);
        if (name == "object" && replaced == ReplacedKind.Image && isBroken?.Invoke(element) == true)
            replaced = ReplacedKind.None;
        // One the page draws itself is an ordinary box.
        if (replaced is ReplacedKind.CheckBox or ReplacedKind.Radio && style.Keyword(BoxStyles.Appearance) == "none")
            replaced = ReplacedKind.None;
        string? label = ReplacedLayout.ButtonLabel(element);
        LayoutBox box = NewBox(element, style, display, into, replaced, label is not null);
        box.IsInItem = _around.OfItem(box, into);
        into.Children.Add(box);
        into.HoldsFloats |= box.IsFloat;
        if (display == "list-item")
            AddMarker(element, style, box);
        if (replaced != ReplacedKind.None)
        {
            EndLetter(letter, box);
            Note(box, in mark, decorations, depth);
            return;
        }
        if (label is not null)
        {
            // An empty label still has its line.
            if (_budget.TakeText(label.Length > 0 ? label : "\u200B") is { Length: > 0 } shown)
                box.Children.Add(new LayoutBox(BoxKind.Text, style, null) { Text = shown });
            box.ChildrenInline = box.Children.Count > 0;
            EndLetter(letter, box);
            Note(box, in mark, decorations, depth);
            return;
        }
        ItemScope around = _around;
        Dictionary<HtmlElement, LayoutBox>? beside = _last;
        (_around, _last) = (around.Inside(box), last is null ? null : LayoutReuse.InsideOf(last, _budget));
        _letter = LetterIn(box, element);
        _annotationsAround += box.IsAnnotation ? 1 : 0;
        AddChildren(element, style, box, Propagate(decorations, style, box.Kind), depth);
        _annotationsAround -= box.IsAnnotation ? 1 : 0;
        EndLetter(letter, box);
        (_around, _last, _letter) = (around, beside, letter);
        into.HoldsFloats |= box.HoldsFloats;
        Complete(element, box);
        if (isSearched)
            _countedIn = Math.Min(_countedIn, mark.CountedIn);
        else
            Note(box, in mark, decorations, depth);
    }

    // AddBox's steps around the recursion, out of its frame, which each level of a deep tree holds.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private Mark StartMark()
    {
        var mark = new Mark(
            _budget.ContentTaken,
            _spanArea,
            (_reports, Generated.Quotes, _top.Count),
            Generated.Activity,
            Generated.Now(),
            _counters[^1].State,
            _countedIn
        );
        _countedIn = int.MaxValue;
        return mark;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private LayoutBox NewBox(
        HtmlElement element,
        ComputedStyle style,
        string display,
        LayoutBox into,
        ReplacedKind replaced,
        bool isLabelled
    )
    {
        string name = element.LocalName;
        bool button = name == "button" || isLabelled;
        bool isAnnotation = IsAnnotation(display, into);
        // A legend is a block and a fieldset at least an inline block, whatever their display (HTML §15.3.13).
        BoxKind kind =
            name == "legend"
                ? BoxKind.Block
                : KindOf(display, atomic: button || isAnnotation || name == "fieldset" || replaced != ReplacedKind.None);
        return new LayoutBox(kind, style, element)
        {
            // A button's content is laid out in a box of its own, so a table display gives it no grid.
            Part = replaced == ReplacedKind.None && !button ? PartOf(display) : TablePart.None,
            Replaced = replaced,
            IsButton = button,
            IsAnnotation = isAnnotation,
            IsOutOfFlow = IsOutOfFlow(style),
            IsFloat = IsFloat(style, into),
            IsScrollContainer = replaced == ReplacedKind.None && style.IsScrollContainer() && !GivesOverflowToViewport(element),
        };
    }

    private bool IsAnnotation(string display, LayoutBox into) =>
        display == "ruby-text" && into.IsRuby && _annotationsAround < LayoutLimits.MaxAnnotationDepth;

    // Gives a box its legend, its table parts and what hides its content, once what is in it is there.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Complete(HtmlElement element, LayoutBox box)
    {
        string name = element.LocalName;
        if (
            name == "fieldset"
            && box.Part == TablePart.None
            && box.Children.Find(child =>
                child.Element is { LocalName: "legend" } && child is { IsOutOfFlow: false, IsFloat: false }
            )
                is { } legend
        )
            SeatLegend(box, legend);
        else
        {
            bool isClosed = name == "details" && !element.HasAttribute("open");
            // A table puts what it hides into a cell with the rest.
            if (isClosed && box.Part == TablePart.Table)
                Fix(HideContent(element, box));
            if (box.Kind != BoxKind.Inline)
                Fix(box);
            else
                WrapTableParts(box);
            if (isClosed && box.Part != TablePart.Table)
                HideContent(element, box);
            else if (box.Children.Count > 0 && Containment.HidesContent(box))
                HideContent(null, box);
        }
    }

    // Where the building of a box began: what it took, reported and counted since then tells what it depends on.
    private readonly record struct Mark(
        long Content,
        long SpanArea,
        (int Reports, int Quotes, int Top) Outside,
        int Activity,
        GeneratedContent.State? Counters,
        (int, int) Number,
        int CountedIn
    );

    // Lets the next layout take a finished box over, unless more than its element goes into it. The body gives its overflow away
    // by the style of the root, and the parts of a table are the table's.
    private void Note(LayoutBox box, in Mark mark, IReadOnlyList<ComputedStyle> decorations, int depth)
    {
        // A list's own numbers are its boxes' alone.
        int own = box.Element is { LocalName: "ol" or "ul" or "menu" or "dir" } ? 1 : 0;
        bool isNumbered = _countedIn < _counters.Count - own;
        _countedIn = Math.Min(_countedIn, mark.CountedIn);
        bool counts = Generated.Activity != mark.Activity;
        (GeneratedContent.State, GeneratedContent.State)? counters = null;
        if (
            counts
            && mark.Counters is { } before
            && Generated.Now() is { } after
            && before.Counters.Length == after.Counters.Length
            && _budget.TakeContent(before.Bytes + after.Bytes)
        )
            counters = (before, after);
        if (
            (_reports, Generated.Quotes, _top.Count) == mark.Outside
            && !_budget.IsContentCut
            && counts == counters is not null
            && box.Kind is BoxKind.Block or BoxKind.Atomic
            && box.Part is TablePart.None or TablePart.Table
            && box.Element is not { LocalName: "body" }
        )
            box.Built = new BuiltBox(
                depth,
                _around.InFlow,
                _around.Positioned,
                _annotationsAround,
                decorations,
                _budget.ContentTaken - mark.Content,
                _spanArea - mark.SpanArea
            )
            {
                Counters = counters,
                Number = isNumbered ? (mark.Number, _counters[^1].State.Value) : null,
            };
    }

    // Puts the box an element had in the last layout into this one, with all that is in it, where it would be built the same.
    private bool TakeOver(
        LayoutBox box,
        HtmlElement element,
        ComputedStyle style,
        LayoutBox into,
        IReadOnlyList<ComputedStyle> decorations,
        int depth
    )
    {
        if (
            box.Built is not { } built
            || box.HoldsGivenHeight
            || reuse!.IsTouched(element)
            || !ReferenceEquals(box.Style, style)
            || depth > built.Depth
            || (built.IsInFlowItem, built.IsPositionedItem) != (_around.InFlow, _around.Positioned)
            || built.AnnotationsAround != _annotationsAround
            || box.IsAnnotation != IsAnnotation(style.Keyword(BoxStyles.Display), into)
            || box.IsInItem != _around.OfItem(box, into)
            || box.IsFloat != IsFloat(style, into)
            || !built.HasDecorations(decorations)
            || built.Number is { } number && number.Before != _counters[^1].State
            || built.Counters is { } counters && !Generated.IsAt(counters.Before)
        )
            return false;
        if (built.Counters is { After: var after })
            Generated.GoTo(after);
        if (built.Number is { After: var last })
        {
            _counters[^1].GoTo(last);
            _countedIn = Math.Min(_countedIn, _counters.Count - 1);
        }
        _budget.Step(built.Decorations.Count);
        _spanArea += built.SpanArea;
        IsMisled |= !_budget.TakeContent(built.ContentBytes) || _spanArea > LayoutLimits.MaxTableSpanArea;
        (built.IsTaken, box.IsTakenOver) = (true, true);
        // What the box it was in gave it.
        (box.Justify, box.ItemArea) = (null, null);
        box.SetStaticPosition(default, StaticEdge.Start, StaticEdge.Start, isRightToLeft: false);
        if (!into.Style.IsFlexContainer() && !into.Style.IsGridContainer())
            box.Item = null;
        into.Children.Add(box);
        into.HoldsFloats |= box.IsFloat || box.HoldsFloats;
        return true;
    }

    // A column or a column group counts in a table, a column in a column group too, and nothing else does in a group (CSS 2.1
    // §17.2.1). They carry their widths to the table's grid, which takes their boxes out of the tree.
    private void AddColumn(
        HtmlElement element,
        ComputedStyle style,
        TablePart part,
        LayoutBox into,
        IReadOnlyList<ComputedStyle> decorations,
        int depth
    )
    {
        if (into.Part != TablePart.Table && (into.Part, part) != (TablePart.ColumnGroup, TablePart.Column))
            return;
        var box = new LayoutBox(BoxKind.Block, style, element) { Part = part };
        into.Children.Add(box);
        if (part != TablePart.ColumnGroup)
            return;
        AddChildren(element, style, box, decorations, depth);
        box.Children.RemoveAll(child => child.Part != TablePart.Column);
    }

    // A fieldset's rendered legend is none of its content: what is around it makes one run of inline content, or its items.
    private void SeatLegend(LayoutBox fieldset, LayoutBox legend)
    {
        fieldset.Children.Remove(legend);
        Fix(fieldset);
        if (fieldset.ChildrenInline)
        {
            LayoutBox? run = new(BoxKind.Block, fieldset.Style, null)
            {
                IsAnonymous = true,
                ChildrenInline = true,
                HoldsFloats = fieldset.HoldsFloats,
            };
            run.Children.AddRange(fieldset.Children);
            fieldset.Children.Clear();
            fieldset.ChildrenInline = false;
            Close(fieldset, ref run, IsCollapsibleWhiteSpace);
        }
        fieldset.Children.Insert(0, legend);
        fieldset.Legend = legend;
    }

    // A closed details element shows its first summary child; the rest goes after it into the box of no height that
    // painting skips (Chrome's content slot, which comes after the summary whatever the order of the children).
    // Without a details element, all of it goes there.
    private static LayoutBox HideContent(HtmlElement? details, LayoutBox box)
    {
        HtmlElement? summary = null;
        for (
            HtmlElement? child = details?.FirstElementChild;
            child is not null && summary is null;
            child = child.NextElementSibling
        )
            if (child.LocalName == "summary")
                summary = child;
        LayoutBox? shown = summary is null ? null : box.Children.Find(child => ReferenceEquals(child.Element, summary));
        var content = new LayoutBox(BoxKind.Block, box.Style, null)
        {
            IsAnonymous = true,
            HidesContent = true,
            ChildrenInline = box.ChildrenInline,
            HoldsFloats = box.HoldsFloats,
        };
        foreach (LayoutBox child in box.Children)
            if (!ReferenceEquals(child, shown))
                content.Children.Add(child);
        box.Children.Clear();
        if (shown is not null)
            box.Children.Add(shown);
        box.Children.Add(content);
        box.ChildrenInline = false;
        return content;
    }

    private void Fix(LayoutBox box)
    {
        switch (box.Part)
        {
            case TablePart.Table:
                FixTable(box);
                return;
            case TablePart.RowGroup:
                FixParts(box, TablePart.Row);
                return;
            case TablePart.Row:
                FixParts(box, TablePart.Cell);
                return;
        }
        if (box.Style.IsFlexContainer() || box.Style.IsGridContainer())
            FixItems(box);
        else
        {
            FixChildren(box);
            if (!box.ChildrenInline)
                JustifyChildren(box);
            if (box.HasColumns)
                PartColumns(box);
            else if (box.AsksForVerticalColumns)
                Report(LayoutIssueKind.WritingMode, "columns");
        }
    }

    // Puts what flows through columns into boxes, from one that spans them all to the next.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PartColumns(LayoutBox box)
    {
        List<LayoutBox> children = [.. box.Children];
        box.Children.Clear();
        LayoutBox? flow = null;
        foreach (LayoutBox child in children)
        {
            if (ReferenceEquals(child, box.Legend) || !box.ChildrenInline && ColumnLayout.SpansColumns(child))
            {
                Close();
                box.Children.Add(child);
                continue;
            }
            flow ??= new LayoutBox(BoxKind.Block, box.Style, null)
            {
                IsAnonymous = true,
                IsColumnFlow = true,
                ChildrenInline = box.ChildrenInline,
                HoldsFloats = box.HoldsFloats,
            };
            flow.Children.Add(child);
        }
        Close();
        box.ChildrenInline = false;

        void Close()
        {
            if (flow is null)
                return;
            // Nothing in the flow makes no columns.
            if (_budget.TakeBox() && flow.Children.Exists(child => !child.IsOutOfFlow))
                box.Children.Add(flow);
            else
                box.Children.AddRange(flow.Children);
            flow = null;
        }
    }

    // Blocks take justify-self too, auto taken from the container's justify-items (CSS Box Alignment 3 §6.1), and where neither
    // says anything the edge that center and the align attribute ask for through text-align.
    private static void JustifyChildren(LayoutBox box)
    {
        string items = box.IsAnonymous ? "" : box.Style.Keyword(BoxStyles.JustifyItems);
        StaticEdge? text = box.Style.Keyword(BoxStyles.TextAlign) switch
        {
            "-webkit-center" => StaticEdge.Center,
            "-webkit-right" => StaticEdge.End,
            "-webkit-left" when box.Style.Flow.IsRightToLeft => StaticEdge.Start,
            _ => null,
        };
        foreach (LayoutBox child in box.Children)
        {
            // What leaves the flow starts where it would be in it.
            if (child.IsAnonymous || child.Kind != BoxKind.Block || child.IsFloat)
                continue;
            string value = child.Style.Keyword(BoxStyles.JustifySelf);
            if (value is "auto" or "")
                value = items;
            if (value.StartsWith("legacy", StringComparison.Ordinal))
                value = value.Length > 7 ? value[7..] : "";
            if (value is "" or "normal" or "auto")
                child.Justify = text is { } edge
                    ? new Justification(edge, IsSafe: true, FitsContent: false, Basis: EdgeBasis.Physical)
                    : null;
            else if (value == "stretch")
                child.Justify = new Justification(StaticEdge.Start, IsSafe: true, FitsContent: false, Stretches: true);
            else
            {
                bool safe = value.StartsWith("safe ", StringComparison.Ordinal);
                string position = value[(value.LastIndexOf(' ') + 1)..];
                child.Justify = new Justification(EdgeOf(position), safe, FitsContent: true, Basis: BasisOf(position));
            }
        }
    }

    internal static StaticEdge EdgeOf(string position) =>
        position switch
        {
            "center" => StaticEdge.Center,
            "end" or "self-end" or "flex-end" or "right" => StaticEdge.End,
            _ => StaticEdge.Start,
        };

    internal static EdgeBasis BasisOf(string position) =>
        position switch
        {
            "left" or "right" => EdgeBasis.Physical,
            "self-start" or "self-end" => EdgeBasis.Own,
            _ => EdgeBasis.Container,
        };

    private static TablePart PartOf(string display) =>
        display switch
        {
            "table" or "inline-table" => TablePart.Table,
            "table-caption" => TablePart.Caption,
            "table-row-group" or "table-header-group" or "table-footer-group" => TablePart.RowGroup,
            "table-row" => TablePart.Row,
            "table-cell" => TablePart.Cell,
            "table-column" => TablePart.Column,
            "table-column-group" => TablePart.ColumnGroup,
            _ => TablePart.None,
        };

    // A table holds captions and row groups (CSS 2.1 §17.2.1): every other run of children goes into an anonymous row
    // group, and its grid is built.
    private void FixTable(LayoutBox table)
    {
        List<LayoutBox> columns = table.Children.FindAll(IsColumn);
        if (columns.Count > 0)
            table.Children.RemoveAll(IsColumn);
        FixParts(table, TablePart.RowGroup);
        // Its borders ask for the flow before the walk over the finished tree.
        table.Flow = ReferenceEquals(table.Style, _page.Style) ? _page.Flow : table.Style.Flow;
        table.Table = TableLayout.Build(table, Report, ref _spanArea, _budget, columns);
    }

    // Whether a containing block of the boxes being added is a table cell or a flex or grid container: one of those in flow, and
    // one of those positioned against the nearest positioned box.
    private readonly record struct ItemScope(bool InFlow, bool Positioned)
    {
        internal bool OfItem(LayoutBox box, LayoutBox parent) =>
            box.Style.PositionScheme() switch
            {
                "fixed" => false,
                "absolute" => Positioned,
                // What a table holds beside its parts and captions gets a cell.
                _ => InFlow || parent.Part == TablePart.Table && box.Part != TablePart.Caption,
            };

        internal ItemScope Inside(LayoutBox box)
        {
            bool isInItem =
                box.IsInItem
                || box.Part is TablePart.RowGroup or TablePart.Row or TablePart.Cell
                || box.Part == TablePart.None && (box.Style.IsFlexContainer() || box.Style.IsGridContainer());
            return new(isInItem, box.Style.PositionScheme() == "static" ? Positioned : isInItem);
        }
    }

    // Rows, cells and other table parts outside a table are given an anonymous one, a run of them the same; in an inline box
    // it stands in the line.
    private void WrapTableParts(LayoutBox box)
    {
        if (!box.Children.Exists(IsStray))
            return;
        var children = new List<LayoutBox>(box.Children);
        box.Children.Clear();
        for (int i = 0; i < children.Count; i++)
        {
            if (!IsStray(children[i]))
            {
                box.Children.Add(children[i]);
                continue;
            }
            int end = i;
            for (
                int next = i + 1;
                next < children.Count && (IsStray(children[next]) || IsCollapsibleWhiteSpace(children[next]));
                next++
            )
                if (IsStray(children[next]))
                    end = next;
            bool isInline = box.Kind == BoxKind.Inline;
            var table = new LayoutBox(
                isInline ? BoxKind.Atomic : BoxKind.Block,
                isInline ? styles.Inheriting(box.Style) : box.Style,
                null
            )
            {
                IsAnonymous = true,
                Part = TablePart.Table,
                IsInItem = children[i].IsInItem,
                HoldsFloats = box.HoldsFloats,
            };
            table.Children.AddRange(children[i..(end + 1)]);
            FixTable(table);
            box.Children.Add(table);
            i = end;
        }
    }

    private static bool IsStray(LayoutBox box) =>
        box.Part is not (TablePart.None or TablePart.Table) && box is { IsOutOfFlow: false, IsFloat: false, IsAnonymous: false };

    private static bool IsColumn(LayoutBox box) => box.Part is TablePart.Column or TablePart.ColumnGroup;

    // A table, row group or row holds parts of one kind (and captions, in a table): each run of other
    // children goes into an anonymous part of that kind, unless it is white space alone. One out of flow gets a cell too, as in
    // Chrome, which has no size but makes a column and a row.
    private void FixParts(LayoutBox box, TablePart part)
    {
        var children = new List<LayoutBox>(box.Children);
        box.Children.Clear();
        var run = new List<LayoutBox>();
        foreach (LayoutBox child in children)
        {
            bool isPart = child.Part == part || part == TablePart.RowGroup && child.Part == TablePart.Caption;
            if (isPart && !child.IsOutOfFlow)
            {
                Wrap(box, part, run);
                box.Children.Add(child);
            }
            else
                run.Add(child);
        }
        Wrap(box, part, run);
    }

    private void Wrap(LayoutBox parent, TablePart part, List<LayoutBox> run)
    {
        if (run.Count == 0)
            return;
        if (!run.TrueForAll(IsWhiteSpace))
        {
            var wrapper = new LayoutBox(BoxKind.Block, parent.Style, null)
            {
                IsAnonymous = true,
                Part = part,
                HoldsFloats = parent.HoldsFloats,
            };
            wrapper.Children.AddRange(run);
            if (part == TablePart.Cell)
                FixChildren(wrapper);
            else
                FixParts(wrapper, part == TablePart.RowGroup ? TablePart.Row : TablePart.Cell);
            parent.Children.Add(wrapper);
        }
        run.Clear();
    }

    // The body's overflow goes to the viewport when the root's is visible (the root's always does; Build makes its box).
    private bool GivesOverflowToViewport(HtmlElement element) =>
        element.LocalName == "body"
        && element.OwnerDocument is { DocumentElement: { } root } document
        && ReferenceEquals(element.ParentNode, root)
        && ReferenceEquals(document.Body, element)
        && styles.StyleOf(root) is { } rootStyle
        && rootStyle.Keyword(BoxStyles.OverflowX) == "visible"
        && rootStyle.Keyword(BoxStyles.OverflowY) == "visible";

    private static bool IsOutOfFlow(ComputedStyle style) => style.PositionScheme() is "absolute" or "fixed";

    // Items of a flex or grid container do not float.
    private static bool IsFloat(ComputedStyle style, LayoutBox into) => style.Floats() && !into.Style.BlockifiesChildren;

    // A list item's marker (CSS Lists 3 §3): inside, the first of its inline content; outside, beside its first line.
    private void AddMarker(HtmlElement element, ComputedStyle style, LayoutBox item)
    {
        _countedIn = Math.Min(_countedIn, _counters.Count - 1);
        int ordinal = _counters[^1].Next(element, GeneratedContent.ListItemOf(style));
        ComputedStyle markerStyle = styles.GetComputedStyle(element, "::marker");
        bool inside = style.Keyword(BoxStyles.ListStylePosition) == "inside";
        if (PictureOf(style, markerStyle, element) is { } picture)
        {
            if (_budget.TakeBox())
                Put(
                    new LayoutBox(BoxKind.Atomic, markerStyle, null)
                    {
                        IsMarker = true,
                        StyledBy = element,
                        Pseudo = "::marker",
                        Replaced = ReplacedKind.Image,
                        Picture = picture,
                        Origin = element,
                    }
                );
            return;
        }
        if (
            ListMarkers.Content(
                style,
                markerStyle,
                ordinal,
                content => Generated.TextOf(content, element, markerStyle),
                name => Report(LayoutIssueKind.ListStyle, name)
            )
                is not var (text, symbol)
            || !_budget.TakeBox()
        )
            return;
        LayoutBox marker;
        if (symbol)
            marker = new LayoutBox(BoxKind.Atomic, markerStyle, null)
            {
                IsMarker = true,
                StyledBy = element,
                Pseudo = "::marker",
                Replaced = ReplacedKind.MarkerSymbol,
                Text = text,
            };
        else
        {
            marker = new LayoutBox(inside ? BoxKind.Inline : BoxKind.Atomic, markerStyle, null)
            {
                IsMarker = true,
                StyledBy = element,
                Pseudo = "::marker",
            };
            if (_budget.TakeText(text) is { Length: > 0 } shown)
                marker.Children.Add(new LayoutBox(BoxKind.Text, markerStyle, null) { Text = shown });
            marker.ChildrenInline = !inside && marker.Children.Count > 0;
        }
        Put(marker);

        void Put(LayoutBox box)
        {
            if (inside)
                item.Children.Add(box);
            else
                item.Marker = box;
        }
    }

    // The picture of a marker; null where the list has none or its size is not known, and the list's type shows.
    private CssUrl? PictureOf(ComputedStyle item, ComputedStyle marker, HtmlElement element) =>
        item.Get(BoxStyles.ListStyleImage) is CssUrl url
        && marker.Get(BoxStyles.Content) is CssKeyword { Name: "normal" }
        && pictureSizes?.Invoke(url, element) is { Width: > 0, Height: > 0 }
            ? url
            : null;

    private static BoxKind KindOf(string display, bool atomic) =>
        display switch
        {
            "inline" or "ruby" or "ruby-text" => atomic ? BoxKind.Atomic : BoxKind.Inline,
            "inline-block" or "inline-flex" or "inline-grid" or "inline-table" or "-webkit-inline-box" => BoxKind.Atomic,
            _ => BoxKind.Block,
        };

    private void AddGenerated(HtmlElement element, string pseudo, LayoutBox into, IReadOnlyList<ComputedStyle> decorations)
    {
        ComputedStyle style = styles.GetComputedStyle(element, pseudo);
        string display = style.Keyword(BoxStyles.Display);
        if (display is "none" || GeneratedContent.ItemsOf(style) is not { } content || !_budget.TakeBox())
            return;
        BoxKind kind = KindOf(display == "contents" ? "inline" : display, atomic: false);
        var box = new LayoutBox(kind, style, null)
        {
            Part = PartOf(display),
            IsOutOfFlow = IsOutOfFlow(style),
            IsFloat = IsFloat(style, into),
            StyledBy = element,
            Pseudo = pseudo,
        };
        IReadOnlyList<ComputedStyle> inner = Propagate(decorations, style, kind);
        FirstLetter? letter = _letter;
        _letter = LetterIn(box, null);
        int own = Generated.Count(null, style);
        for (int start = 0; start < content.Items.Count; )
        {
            if (content.Items[start] is CssUrl url)
            {
                if (_letter is not null)
                    _letter.IsOver = true;
                if (_budget.TakeBox())
                    box.Children.Add(
                        new LayoutBox(BoxKind.Atomic, styles.Inheriting(style), null)
                        {
                            Replaced = ReplacedKind.Image,
                            Picture = url,
                            Origin = element,
                        }
                    );
                start++;
                continue;
            }
            int end = start + 1;
            while (end < content.Items.Count && content.Items[end] is not CssUrl)
                end++;
            CssValueList texts =
                end - start == content.Items.Count
                    ? content
                    : new CssValueList([.. content.Items.Skip(start).Take(end - start)], content.Separator);
            start = end;
            if (_budget.TakeText(Generated.TextOf(texts, element, style)) is { Length: > 0 } shown)
                AddText(
                    new LayoutBox(BoxKind.Text, style, null)
                    {
                        Text = shown,
                        Origin = element,
                        Decorations = inner,
                    },
                    box
                );
        }
        EndLetter(letter, box);
        _letter = letter;
        Generated.End(own);
        if (kind != BoxKind.Inline)
            Fix(box);
        into.Children.Add(box);
        into.HoldsFloats |= box.IsFloat || box.HoldsFloats;
    }

    // A block container holds either block-level boxes alone or inline-level boxes alone: runs of inline-level boxes
    // among block-level ones go into anonymous blocks, and runs of collapsible white space among them go away.
    // Out-of-flow boxes and floats count as neither.
    private void FixChildren(LayoutBox box)
    {
        WrapTableParts(box);
        bool anyBlock = false;
        bool anyInline = false;
        foreach (LayoutBox child in box.Children)
        {
            anyBlock |= child.IsBlockLevel;
            anyInline |= child.IsInlineLevel;
        }
        if (!anyBlock)
        {
            box.ChildrenInline = anyInline;
            return;
        }
        if (!anyInline)
            return;
        var children = new List<LayoutBox>(box.Children);
        box.Children.Clear();
        LayoutBox? run = null;
        bool followsBlock = false;
        bool[] startsRun = StartRuns(children);
        for (int i = 0; i < children.Count; i++)
        {
            LayoutBox child = children[i];
            // An out-of-flow box keeps its place: in the inline run it follows or, an inline one, starts, else among the blocks.
            if (child.IsBlockLevel || ((child.IsOutOfFlow || child.IsFloat) && run is null && !startsRun[i]))
            {
                Close(box, ref run, IsCollapsibleWhiteSpace);
                box.Children.Add(child);
                // The rest of an open details is a block of its own in Chrome.
                followsBlock |=
                    child.IsBlockLevel
                    && (box.Element, child.Element) is not ({ LocalName: "details" }, { LocalName: "summary" });
                continue;
            }
            run ??= new LayoutBox(BoxKind.Block, box.Style, null)
            {
                IsAnonymous = true,
                ChildrenInline = true,
                FollowsBlock = followsBlock,
                HoldsFloats = box.HoldsFloats,
            };
            run.Children.Add(child);
        }
        Close(box, ref run, IsCollapsibleWhiteSpace);
    }

    // The out-of-flow boxes that were inline and stand before inline content.
    private static bool[] StartRuns(List<LayoutBox> children)
    {
        var starts = new bool[children.Count];
        bool isBeforeInline = false;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            LayoutBox child = children[i];
            if (child.IsOutOfFlow)
                starts[i] = isBeforeInline && child.Style.OriginallyInline;
            else if (!child.IsFloat && !IsCollapsibleWhiteSpace(child))
                isBeforeInline = child.IsInlineLevel;
        }
        return starts;
    }

    // A flex or grid container's children are its items (CSS Flexbox 1 §4, CSS Grid 2 §6): each run of inline-level
    // children becomes an anonymous item, unless it is white space alone, whatever white-space is, and the items are in
    // order-modified document order.
    private static void FixItems(LayoutBox box)
    {
        var children = new List<LayoutBox>(box.Children);
        box.Children.Clear();
        LayoutBox? run = null;
        foreach (LayoutBox child in children)
        {
            if (!child.IsInlineLevel)
            {
                Close(box, ref run, IsWhiteSpace);
                box.Children.Add(child);
                continue;
            }
            run ??= new LayoutBox(BoxKind.Block, box.Style, null)
            {
                IsAnonymous = true,
                ChildrenInline = true,
                HoldsFloats = box.HoldsFloats,
            };
            run.Children.Add(child);
        }
        Close(box, ref run, IsWhiteSpace);
        // OrderBy is stable, as order-modified document order needs (List.Sort is not).
        if (box.Children.Exists(child => OrderOf(child) != 0))
        {
            LayoutBox[] sorted = [.. box.Children.OrderBy(OrderOf)];
            box.Children.Clear();
            box.Children.AddRange(sorted);
        }
    }

    private static int OrderOf(LayoutBox box) => box.IsAnonymous ? 0 : (int)box.Style.Number(BoxStyles.Order);

    private static void Close(LayoutBox parent, ref LayoutBox? run, Predicate<LayoutBox> dropped)
    {
        if (run is not null && !run.Children.TrueForAll(dropped))
            parent.Children.Add(run);
        run = null;
    }

    internal static bool IsCollapsibleWhiteSpace(LayoutBox box) => IsWhiteSpace(box) && !box.Style.KeepsNewlines();

    private static bool IsWhiteSpace(LayoutBox box) =>
        box.Kind == BoxKind.Text && box.Text.AsSpan().IndexOfAnyExcept(" \t\n\r\f") < 0;
}
