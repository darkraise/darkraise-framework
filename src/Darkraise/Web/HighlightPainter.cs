using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>A highlight that a script registered, with its ranges; the ends of one need not be in order.</summary>
internal readonly record struct RegisteredHighlight(string Name, IEnumerable<(TextAnchor Start, TextAnchor End)> Ranges);

/// <summary>
/// Draws the registered highlights over the text of a frame (CSS Custom Highlight API 1 §4.2): each is a layer with its
/// background, its lines and its shadows, and the text has the colour of the topmost that sets one.
/// </summary>
internal sealed class HighlightPainter(HtmlDocument document, StyleEngine styles, TextSelection texts, LayoutContext? context)
{
    private readonly Dictionary<(HtmlElement, string), HighlightStyle?> _styles = [];
    private readonly Dictionary<HtmlTextNode, int> _order = texts.Order();
    private readonly ISelectorMeter? _meter = styles.Meter;

    // The shadows or lines of highlights that lie over one text.
    private const int MostLayers = 64;

    // What a frame has room for: parts of runs, their lines and their shadows. Text behind that is drawn as it is.
    private int _room = 250_000;

    // And for ranges and styles: one set of ranges can be registered under many names.
    private const int MostStyles = 250_000;
    private int _roomForSpans = 250_000;

    // A place in the text of the page: the number of its text and the offset in it.
    private readonly record struct Spot(int Text, int Offset) : IComparable<Spot>
    {
        public int CompareTo(Spot other) => Text != other.Text ? Text.CompareTo(other.Text) : Offset.CompareTo(other.Offset);
    }

    // The ranges in order, those that touch put together.
    private readonly record struct Layer(string Name, List<(Spot Start, Spot End)> Spans);

    // What lies over a unit, the topmost first.
    private sealed class Over(ComputedStyle style, Over? below)
    {
        public IEnumerable<ComputedStyle> Styles
        {
            get
            {
                for (Over? at = this; at is not null; at = at._below)
                    yield return at._style;
            }
        }

        private readonly ComputedStyle _style = style;
        private readonly Over? _below = below;
    }

    private record struct Unit(DisplayColor Background, DisplayColor Color, Over? Shadows, Over? Lines, bool IsLit);

    /// <param name="frame">The frame.</param>
    /// <param name="highlights">The highlights, the lowest first.</param>
    internal DisplayList Paint(DisplayList frame, IEnumerable<RegisteredHighlight> highlights)
    {
        var layers = new List<Layer>();
        foreach (RegisteredHighlight highlight in highlights)
            if (SpansOf(highlight.Ranges) is { Count: > 0 } spans)
                layers.Add(new Layer(ComplexSelector.NameOfHighlight(highlight.Name), spans));
        return layers.Count == 0 ? frame : frame.Rewrite(item => Draw(item, layers));
    }

    private List<(Spot Start, Spot End)> SpansOf(IEnumerable<(TextAnchor Start, TextAnchor End)> ranges)
    {
        var spans = new List<(Spot Start, Spot End)>();
        foreach ((TextAnchor from, TextAnchor to) in ranges)
        {
            _meter?.Step(1);
            if (_roomForSpans <= 0)
                break;
            if (SpotOf(from) is { } start && SpotOf(to) is { } end && start.CompareTo(end) < 0)
            {
                spans.Add((start, end));
                _roomForSpans--;
            }
        }
        _meter?.Step(spans.Count);
        spans.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        int count = 0;
        for (int i = 0; i < spans.Count; i++)
        {
            (Spot start, Spot end) = spans[i];
            if (count > 0 && spans[count - 1] is var last && start.CompareTo(last.End) <= 0)
                spans[count - 1] = (last.Start, end.CompareTo(last.End) > 0 ? end : last.End);
            else
                spans[count++] = (start, end);
        }
        spans.RemoveRange(count, spans.Count - count);
        return spans;
    }

    private Spot? SpotOf(TextAnchor end) =>
        ReferenceEquals(end.Node as HtmlDocument ?? end.Node.OwnerDocument, document) && texts.Resolve(end, _meter) is { } point
            ? new Spot(_order[point.Node], point.Offset)
            : null;

    private IReadOnlyList<DisplayItem>? Draw(DisplayItem item, List<Layer> layers)
    {
        if (
            _room <= 0
            || item is not TextRunItem { Node: { } node, Offsets: { Length: > 0 } offsets, Element: { } element } run
            || !_order.TryGetValue(node, out int text)
        )
            return null;
        _meter?.Step(1 + layers.Count);
        Unit[]? units = null;
        foreach (Layer layer in layers)
        {
            List<(Spot Start, Spot End)> spans = layer.Spans;
            var first = new Spot(text, offsets[0]);
            var last = new Spot(text, offsets[^1]);
            int at = FirstBehind(spans, first);
            if (at == spans.Count || spans[at].Start.CompareTo(last) > 0)
                continue;
            if (_styles.Count > MostStyles || styles.HighlightOf(element, layer.Name, _styles) is not { } style)
                continue;
            if (units is null)
            {
                units = new Unit[run.Text.Length];
                Array.Fill(units, new Unit(default, run.Color, null, null, false));
            }
            Cover(units, offsets, text, spans, at, style);
        }
        if (units is null)
            return null;
        var parts = new List<HighlightPart>();
        for (int from = 0; from < units.Length && _room > 0; )
        {
            int to = from + 1;
            while (to < units.Length && units[to] == units[from])
                to++;
            if (units[from].IsLit)
                parts.Add(PartOf(run, element, from, to, units[from]));
            from = to;
        }
        if (parts.Count == 0)
            return null;
        ComputedStyle? lined = parts.Exists(static part => part.Lines is not null) ? styles.StyleOf(element) : null;
        return TextHighlight.Draw(
            run,
            element,
            parts,
            lined is null ? null : context?.FontOf(lined),
            lined is { Flow.IsVertical: true } && context is not null ? TurnedText.SideOf(lined, element, context) : null
        );
    }

    private void Cover(Unit[] units, int[] offsets, int text, List<(Spot Start, Spot End)> spans, int at, HighlightStyle style)
    {
        (Over? Made, Over? On) shadows = default;
        (Over? Made, Over? On) lines = default;
        DisplayColor background = style.Background?.Color(PaintStyles.BackgroundColor) ?? default;
        DisplayColor? color = style.Fill?.TextColor() ?? (style.Color is { } coloured ? DisplayColor.Of(coloured.Color) : null);
        _meter?.Step(units.Length);
        for (int i = 0; i < units.Length; i++)
        {
            var spot = new Spot(text, offsets[i]);
            while (at < spans.Count && spans[at].End.CompareTo(spot) <= 0)
                at++;
            if (at == spans.Count)
                return;
            if (spans[at].Start.CompareTo(spot) > 0)
                continue;
            ref Unit unit = ref units[i];
            unit = new Unit(
                background.IsTransparent ? unit.Background : background.Over(unit.Background),
                color ?? unit.Color,
                On(style.Shadow, unit.Shadows, ref shadows),
                On(style.Decoration, unit.Lines, ref lines),
                true
            );
        }
    }

    // One for all neighbours over the same, so that they are drawn as one part.
    private static Over? On(ComputedStyle? style, Over? below, ref (Over? Made, Over? On) last)
    {
        if (style is null)
            return below;
        if (last.Made is null || !ReferenceEquals(last.On, below))
            last = (new Over(style, below), below);
        return last.Made;
    }

    private HighlightPart PartOf(TextRunItem run, HtmlElement element, int from, int to, Unit unit)
    {
        List<TextShadow>? shadows = null;
        bool isTurned = unit.Shadows is not null && styles.StyleOf(element) is { Flow.IsVertical: true };
        foreach (ComputedStyle style in unit.Shadows?.Styles ?? [])
        {
            _meter?.Step(1);
            (shadows ??= []).AddRange(isTurned ? TurnedText.FromPage(style.TextShadows()) : style.TextShadows());
            if (shadows.Count > MostLayers)
                break;
        }
        shadows?.AddRange(run.Shadows);
        ComputedStyle[]? lines = unit.Lines is { } over ? [.. over.Styles.Take(MostLayers).Reverse()] : null;
        _meter?.Step(lines?.Length ?? 0);
        _room -= 1 + (shadows?.Count ?? 0) * (1 + (lines?.Length ?? 0)) + (lines?.Length ?? 0);
        // A part of a long run holds a copy of what stands around it.
        if (run.Text.Length > TextHighlight.LongRun)
            _room -= 4 * (1 + (lines?.Length ?? 0));
        return new HighlightPart(from, to, unit.Background, unit.Color) { Shadows = shadows, Lines = lines };
    }

    // The first span that ends behind a spot.
    private static int FirstBehind(List<(Spot Start, Spot End)> spans, Spot spot)
    {
        (int low, int high) = (0, spans.Count);
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (spans[middle].End.CompareTo(spot) <= 0)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }
}
