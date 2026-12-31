using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// The text of <c>content</c> (CSS Content 3), and what it counts on the way through the document: the counters in scope
/// (CSS Lists 3 §4) and how deep its quotes are.
/// </summary>
internal sealed class GeneratedContent(StyleEngine styles, LayoutBudget budget, Action<string> unsupportedStyle)
{
    private const string ListItem = "list-item";
    private const int BytesPerCounter = 128;

    // How many counters in scope a state holds at most.
    private const int MaxKept = 32;

    // How often a counter was asked for or changed. The counter of list items counts only once something reads it: the markers
    // have numbers of their own (ListCounter).
    internal int Activity { get; private set; }

    // How often a quote was written, whose marks follow the language around it.
    internal int Quotes { get; private set; }

    /// <summary>The counters in scope as they were at one place, those of list items only once something reads them.</summary>
    internal sealed class State(State.Kept[] counters)
    {
        // Outer is the place of the counter it is nested in, or -1.
        internal readonly record struct Kept(string Name, int Value, int Outer, bool IsInnermost, bool IsContained);

        internal Kept[] Counters { get; } = counters;

        internal long Bytes => 64 + 32L * Counters.Length;
    }

    // Grows with each counter that comes, goes or changes.
    private int _version;
    private State? _state;
    private (int Version, int Contained, bool ReadsListItems) _stateAt;

    // The counters in scope; null when they are too many to be kept.
    internal State? Now()
    {
        if (_state is not null && _stateAt == (_version, _contained, ReadsListItems))
            return _state;
        if (_open.Count > MaxKept)
            return null;
        budget.Step(_open.Count);
        List<Counter> counters = ReadsListItems ? _open : _open.FindAll(counter => counter.Name != ListItem);
        var kept = new State.Kept[counters.Count];
        for (int i = 0; i < kept.Length; i++)
        {
            Counter counter = counters[i];
            bool isInnermost = ReferenceEquals(_innermost.GetValueOrDefault(counter.Name), counter);
            int outer = counter.Outer is null ? -1 : counters.IndexOf(counter.Outer);
            kept[i] = new State.Kept(counter.Name, counter.Value, outer, isInnermost, counter.Index >= _contained);
        }
        _stateAt = (_version, _contained, ReadsListItems);
        return _state = new State(kept);
    }

    internal bool IsAt(State state) => Now() is { } now && now.Counters.AsSpan().SequenceEqual(state.Counters);

    // Goes on as after a box that found the counters as they are now and left them so.
    internal void GoTo(State after)
    {
        budget.Step(1 + _open.Count);
        Activity++;
        _version++;
        int i = 0;
        foreach (Counter counter in _open)
            if (ReadsListItems || counter.Name != ListItem)
                counter.Value = after.Counters[i++].Value;
    }

    internal bool ReadsListItems { get; set; }

    private sealed class Counter(string name, int value, int index, Counter? outer)
    {
        internal string Name { get; } = name;

        internal int Value { get; set; } = value;

        // Its place among the counters in scope.
        internal int Index { get; set; } = index;

        // The counter of the name it is nested in.
        internal Counter? Outer { get; } = outer;
    }

    // The counters in scope in the order they were made, and the innermost of each name.
    private readonly List<Counter> _open = [];
    private readonly Dictionary<string, Counter> _innermost = new(StringComparer.Ordinal);

    // Where in it those made by the element at hand and its siblings before it start: one of them starts anew where another
    // element's would be nested.
    private int _siblings;

    // Where in it those made inside the innermost box with style containment start: what is in it counts on from none before.
    private int _contained;

    private int _quoteDepth;

    internal readonly record struct Outside(int Siblings, int Contained, int? QuoteDepth);

    // Goes to the children of an element; Leave takes what this returns. What the children of a container do to counters and
    // quotes ends with it (CSS Containment 3 §3.3).
    internal Outside Enter(bool isContainer)
    {
        var outer = new Outside(_siblings, _contained, isContainer ? _quoteDepth : null);
        _siblings = _open.Count;
        if (isContainer)
            _contained = _open.Count;
        return outer;
    }

    // The counters the children made end with the last of them.
    internal void Leave(Outside outer)
    {
        for (int i = _open.Count - 1; i >= _siblings; i--)
        {
            Counter counter = _open[i];
            Note(counter.Name);
            if (counter.Outer is { } next)
                _innermost[counter.Name] = next;
            else
                _innermost.Remove(counter.Name);
            _open.RemoveAt(i);
        }
        (_siblings, _contained) = (outer.Siblings, outer.Contained);
        _quoteDepth = outer.QuoteDepth ?? _quoteDepth;
    }

    // An element ends; own is what Count returned for it. Of the counters it made, those nested in another end with it, as in
    // Chrome, and the rest, with those nested in one outside their container, are there for the siblings after it.
    internal void End(int own)
    {
        int kept = own;
        for (int i = own; i < _open.Count; i++)
        {
            Counter counter = _open[i];
            Note(counter.Name);
            if (counter.Outer is { } outer && outer.Index >= _contained)
                _innermost[counter.Name] = outer;
            else
            {
                counter.Index = kept;
                _open[kept++] = counter;
            }
        }
        _open.RemoveRange(kept, _open.Count - kept);
    }

    // What a box's counter properties do, first resets, then increments, then sets: element is null for a pseudo-element.
    // Returns where the counters it makes start.
    internal int Count(HtmlElement? element, ComputedStyle style)
    {
        CssValueList? resets = style.Get(BoxStyles.CounterReset) as CssValueList;
        CssValueList? increments = style.Get(BoxStyles.CounterIncrement) as CssValueList;
        CssValueList? sets = style.Get(BoxStyles.CounterSet) as CssValueList;
        bool isList = element is { LocalName: "ol" or "ul" or "menu" or "dir" };
        bool isItem = element is { LocalName: "li" } && style.Keyword(BoxStyles.Display) == "list-item";
        if (resets is null && increments is null && sets is null && !isList && !isItem)
            return _open.Count;
        int own = _open.Count;
        if (isList && !Names(resets, ListItem))
            Reset(ListItem, ListCounter.BeforeFirst(element!));
        Each(resets, Reset);
        if (isItem && !Names(resets, ListItem) && !Names(increments, ListItem))
            Change(ListItem, value => Sum(value, IsReversed(element!) ? -1 : 1));
        Each(increments, (name, by) => Change(name, value => Sum(value, by)));
        Each(sets, (name, to) => Change(name, _ => to));
        return own;
    }

    private static bool IsReversed(HtmlElement item) =>
        item.ParentElement is { LocalName: "ol" } list && list.HasAttribute("reversed");

    // What a list item's style itself does to its number: how far it goes on, and what it is set to; null where it leaves that
    // to the list.
    internal static (int? Increment, int? Set) ListItemOf(ComputedStyle style)
    {
        int? increment = null;
        int? set = null;
        Each(
            style.Get(BoxStyles.CounterIncrement) as CssValueList,
            (name, by) => increment = name == ListItem ? Sum(increment ?? 0, by) : increment
        );
        Each(style.Get(BoxStyles.CounterSet) as CssValueList, (name, to) => set = name == ListItem ? to : set);
        return (increment, set);
    }

    private static int Sum(int a, int b) => (int)Math.Clamp((long)a + b, int.MinValue, int.MaxValue);

    // The grammar writes an integer after every name.
    private static void Each(CssValueList? counters, Action<string, int> action)
    {
        for (int i = 0; counters is not null && i + 1 < counters.Items.Count; i += 2)
            action(((CssCustomIdent)counters.Items[i]).Name, (int)((CssNumericLiteral)counters.Items[i + 1]).Value);
    }

    private static bool Names(CssValueList? counters, string name) =>
        counters?.Items.Any(item => item is CssCustomIdent ident && ident.Name == name) ?? false;

    private void Note(string name)
    {
        if (ReadsListItems || name != ListItem)
            _version++;
    }

    private void Reset(string name, int value)
    {
        budget.Step(1);
        Note(name);
        if (ReadsListItems || name != ListItem)
            Activity++;
        if (_innermost.TryGetValue(name, out Counter? outer) && outer.Index >= _siblings)
        {
            outer.Value = value;
            return;
        }
        if (!budget.TakeContent(BytesPerCounter))
            return;
        var counter = new Counter(name, value, _open.Count, outer);
        _open.Add(counter);
        _innermost[name] = counter;
    }

    // A counter that is not in scope, or not in the container, is made at 0 first.
    private void Change(string name, Func<int, int> change)
    {
        Note(name);
        if (ReadsListItems || name != ListItem)
            Activity++;
        if (!_innermost.TryGetValue(name, out Counter? known) || known.Index < _contained)
            Reset(name, 0);
        else
            budget.Step(1);
        if (_innermost.TryGetValue(name, out Counter? counter))
            counter.Value = change(counter.Value);
    }

    // The items of a content value; null where it makes no box.
    internal static CssValueList? ItemsOf(ComputedStyle style) =>
        style.Get(BoxStyles.Content) is CssValueList list
            ? list.Separator == CssSeparator.Slash
                ? (CssValueList)list.Items[0]
                : list
            : null;

    // The text of a content value on one of an element's pseudo-elements, as much of it as a layout has room for.
    internal string TextOf(CssValueList content, HtmlElement element, ComputedStyle style)
    {
        // The text of one string is that string, which every element of the rule shares.
        if (content.Items is [CssString only])
            return only.Text;
        var text = new StringBuilder();
        int room = budget.TextRoom;
        foreach (CssValue item in content.Items)
        {
            budget.Step(1);
            if (item is CssString literal)
                Append(literal.Text);
            else if (item is CssKeyword quote)
                Append(Quote(quote.Name, element, style));
            else if (item is CssFunctionValue { Name: "attr" } attribute)
                Append(Attribute(attribute, element));
            else if (item is CssFunctionValue function)
                AppendCounters(function);
        }
        return text.ToString();

        void Append(string part)
        {
            // One character past what fits has the budget report the cut.
            int left = room - text.Length;
            text.Append(part, 0, part.Length <= left ? part.Length : left + 1);
            if (part.Length > left)
                room = text.Length;
        }

        void AppendCounters(CssFunctionValue function)
        {
            string name = ((CssCustomIdent)function.Arguments[0]).Name;
            Activity++;
            ReadsListItems |= name == ListItem;
            bool isNested = function.Name == "counters";
            CssValue? format = function.Arguments.Count > (isNested ? 2 : 1) ? function.Arguments[^1] : null;
            _innermost.TryGetValue(name, out Counter? innermost);
            if (!isNested || innermost?.Outer is null)
            {
                Append(Written(innermost?.Value ?? 0, format));
                return;
            }
            string separator = ((CssString)function.Arguments[1]).Text;
            var values = new List<int>();
            for (Counter? counter = innermost; counter is not null; counter = counter.Outer)
                values.Add(counter.Value);
            budget.Step(values.Count);
            for (int i = values.Count - 1; i >= 0 && text.Length < room; i--)
            {
                Append(Written(values[i], format));
                if (i > 0)
                    Append(separator);
            }
        }
    }

    private string Written(int value, CssValue? format)
    {
        switch (format)
        {
            case null:
                return ListMarkers.Format(value, "decimal");
            case CssKeyword { Name: var known }:
                return known switch
                {
                    "none" => "",
                    "disc" => "\u2022",
                    "circle" => "\u25E6",
                    "square" => "\u25A0",
                    _ => ListMarkers.Format(value, known),
                };
            default:
                unsupportedStyle(((CssCustomIdent)format).Name);
                return ListMarkers.Format(value, "decimal");
        }
    }

    private string Attribute(CssFunctionValue function, HtmlElement element)
    {
        string name = ((CssCustomIdent)function.Arguments[0]).Name;
        styles.ReadsAttribute(name);
        return element.GetAttributeValue(name) ?? (function.Arguments.Count > 1 ? ((CssString)function.Arguments[1]).Text : "");
    }

    // A quote's depth is that of the quotes open before it in the document, shown or not.
    private string Quote(string keyword, HtmlElement element, ComputedStyle style)
    {
        Quotes++;
        bool opens = keyword is "open-quote" or "no-open-quote";
        if (!opens && _quoteDepth == 0)
            return "";
        int depth = opens ? _quoteDepth++ : --_quoteDepth;
        if (keyword is "no-open-quote" or "no-close-quote")
            return "";
        switch (style.Get(BoxStyles.Quotes))
        {
            case CssValueList pairs:
                int pair = Math.Min(depth, pairs.Items.Count / 2 - 1);
                return ((CssString)pairs.Items[2 * pair + (opens ? 0 : 1)]).Text;
            case CssKeyword { Name: "none" }:
                return "";
            default:
                string marks = QuotesOf(LanguageOf(element));
                return marks.Substring((depth == 0 ? 0 : 2) + (opens ? 0 : 1), 1);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string LanguageOf(HtmlElement element)
    {
        int steps = 0;
        string? language = null;
        for (HtmlElement? e = element; e is not null && language is null; e = FlatTree.Parent(e), steps++)
            language = e.GetAttributeValue("lang");
        budget.Step(steps);
        return language ?? "";
    }

    // The outer pair and the inner one, as Chrome 150 writes them for quotes: auto; English ones for a language not here.
    private static string QuotesOf(string language)
    {
        int region = language.IndexOf('-');
        string main = (region < 0 ? language : language[..region]).ToLowerInvariant();
        return main switch
        {
            "fr" => language.Equals("fr-CH", StringComparison.OrdinalIgnoreCase) ? "\u00AB\u00BB\u2039\u203A"
            : language.Equals("fr-CA", StringComparison.OrdinalIgnoreCase) ? "\u00AB\u00BB\u201D\u201C"
            : "\u00AB\u00BB\u00AB\u00BB",
            "sr" => "\u201E\u201D\u2019\u2019",
            "pt" when language.Equals("pt-PT", StringComparison.OrdinalIgnoreCase) => "\u00AB\u00BB\u201C\u201D",
            "de" or "cs" or "hr" or "sl" or "sk" or "et" => "\u201E\u201C\u201A\u2018",
            "it" or "el" or "ca" => "\u00AB\u00BB\u201C\u201D",
            "ru" or "uk" => "\u00AB\u00BB\u201E\u201C",
            "pl" or "ro" => "\u201E\u201D\u00AB\u00BB",
            "nl" => "\u2018\u2019\u2018\u2019",
            "sv" or "fi" or "he" => "\u201D\u201D\u2019\u2019",
            "nb" or "no" or "nn" => "\u00AB\u00BB\u2018\u2019",
            "hu" => "\u201E\u201D\u00BB\u00AB",
            "ar" or "ur" => "\u201D\u201C\u2019\u2018",
            "fa" or "am" => "\u00AB\u00BB\u2039\u203A",
            "zh" when language.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase) => "\u300C\u300D\u300E\u300F",
            "ja" => "\u300C\u300D\u300E\u300F",
            "bg" or "lt" => "\u201E\u201C\u201E\u201C",
            _ => "\u201C\u201D\u2018\u2019",
        };
    }
}
