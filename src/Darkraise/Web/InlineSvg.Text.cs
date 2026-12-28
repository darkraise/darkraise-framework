using System.Numerics;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Imaging.Svg;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// SVG text (SVG 2 §11) as paths of its letters' outlines, since the rasterizer draws none.
internal sealed partial class InlineSvg
{
    // The most letters of one text element that are drawn.
    private const int MostLetters = 20_000;

    // Font sizes a measurer is asked for; a drawing may have letters a tenth of a unit high.
    private const float LeastFontSize = 8;
    private const float MostFontSize = 1000;

    private static readonly CssProperty TextAnchor = CssProperties.Find("text-anchor")!;
    private static readonly CssProperty DominantBaseline = CssProperties.Find("dominant-baseline")!;
    private static readonly CssProperty AlignmentBaseline = CssProperties.Find("alignment-baseline")!;
    private static readonly CssProperty WhiteSpace = CssProperties.Find("white-space")!;

    // The text directly in one element.
    private sealed record TextPart(
        HtmlElement Element,
        ComputedStyle Style,
        FontHandle Font,
        TextSpacing Spacing,
        float Scale,
        float Drop
    );

    // A letter after white space is collapsed, and where the page's x, y, dx and dy lists put it.
    private struct Letter
    {
        internal int Part;
        internal float? X;
        internal float? Y;
        internal float Dx;
        internal float Dy;

        internal readonly bool StartsRun => X is not null || Y is not null || Dx != 0 || Dy != 0;
    }

    private sealed class TextContent
    {
        internal StringBuilder Text { get; } = new();

        internal List<Letter> Letters { get; } = [];

        internal List<TextPart> Parts { get; } = [];

        internal bool EndsInSpace { get; set; } = true;
    }

    private readonly record struct TextRun(TextPart Part, string Text, float X, float Y);

    private void WriteText(HtmlElement text, Vector2 view, string[] handed)
    {
        var content = new TextContent();
        ReadText(content, text, view, depth: 0);
        if (content.EndsInSpace && content.Letters.Count > 0 && !KeepsSpace(content.Parts[content.Letters[^1].Part]))
        {
            content.Letters.RemoveAt(content.Letters.Count - 1);
            content.Text.Length--;
        }
        List<TextRun> runs = Place(content);
        _builder.Append("<g");
        string[] own = WriteAttributes(text, view, handed);
        _builder.Append('>');
        for (int from = 0, to; from < runs.Count && _builder.Length <= SvgDocument.MaxBytes; from = to)
        {
            TextPart part = runs[from].Part;
            var data = new StringBuilder();
            for (to = from; to < runs.Count && runs[to].Part == part; to++)
            {
                TextRun run = runs[to];
                string? path = _text.PathOf(new(part.Font, run.Text, part.Spacing, run.X, run.Y + part.Drop, part.Scale));
                if (path is null)
                    Report("SVG text is not shown.");
                _styles.Meter?.Step(1 + (path?.Length ?? 0) / CharactersPerStep);
                data.Append(path);
            }
            if (data.Length == 0)
                continue;
            Inheritance? has = _has;
            _has = InheritedIn(part.Element, text);
            if (!IsVisible(part.Style))
            {
                _has = has;
                continue;
            }
            _builder.Append("<path");
            Attribute("d", data.ToString());
            foreach (CssProperty property in Paint)
                if (property.Name != "opacity")
                    Attribute(property.Name, PaintText(part.Style, property));
            WriteHanded(part.Element, part.Style, view, own, isText: true);
            _has = has;
            if (!IsVisible(_styles.GetComputedStyle(text)))
                Attribute(Visibility.Name, "visible");
            _builder.Append("/>");
        }
        _builder.Append("</g>");
    }

    // What an element inside a copied text has.
    private Inheritance? InheritedIn(HtmlElement element, HtmlElement text) =>
        _has is null || element == text || element.ParentElement is not { } parent
            ? _has
            : Inherit(_styles.GetComputedStyle(element), InheritedIn(parent, text)!);

    private void ReadText(TextContent content, HtmlElement element, Vector2 view, int depth)
    {
        int first = content.Letters.Count;
        int part = content.Parts.Count;
        content.Parts.Add(PartOf(element));
        bool keeps = KeepsSpace(content.Parts[part]);
        for (HtmlNode? node = element.FirstChild; node is not null; node = node.NextSibling)
        {
            _styles.Meter?.Step(1);
            if (node is HtmlTextNode text)
                AddLetters(content, Transformed(text.Text, content.Parts[part].Style), part, keeps);
            else if (node is HtmlElement { LocalName: "textpath" })
                Report("SVG text on a path is not shown.");
            else if (
                node is HtmlElement { LocalName: "tspan" or "a" } inner
                && depth < WebLimits.MaxTreeDepth
                && _styles.GetComputedStyle(inner).Get(Display) is not CssKeyword { Name: "none" }
            )
                ReadText(content, inner, view, depth + 1);
        }
        if (element.LocalName == "a")
            return;
        // A letter's own element places it before the elements around that one do.
        double fontSize = content.Parts[part].Style.FontSize;
        Span<Letter> letters = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(content.Letters)[first..];
        List<float> At(string name) =>
            SvgReader.Lengths(element.GetAttributeValue(name), SvgGeometry.Basis(name, view), fontSize, MostLetters);
        (List<float> xs, List<float> ys, List<float> dxs, List<float> dys) = (At("x"), At("y"), At("dx"), At("dy"));
        int most = Math.Min(letters.Length, Math.Max(Math.Max(xs.Count, ys.Count), Math.Max(dxs.Count, dys.Count)));
        _styles.Meter?.Step(xs.Count + ys.Count + dxs.Count + dys.Count);
        for (int i = 0; i < most; i++)
        {
            ref Letter letter = ref letters[i];
            if (i < xs.Count)
                letter.X ??= xs[i];
            if (i < ys.Count)
                letter.Y ??= ys[i];
            if (i < dxs.Count && letter.Dx == 0)
                letter.Dx = dxs[i];
            if (i < dys.Count && letter.Dy == 0)
                letter.Dy = dys[i];
        }
    }

    private void AddLetters(TextContent content, string text, int part, bool keeps)
    {
        _styles.Meter?.Step(text.Length / CharactersPerStep);
        foreach (char c in text)
        {
            bool isSpace = c is ' ' or '\t' or '\n' or '\r' or '\f';
            if (isSpace && content.EndsInSpace && !keeps)
                continue;
            if (content.Letters.Count >= MostLetters)
            {
                Report("Some SVG text is not shown: it is too long.");
                return;
            }
            content.Text.Append(isSpace ? ' ' : c);
            content.Letters.Add(new Letter { Part = part });
            content.EndsInSpace = isSpace;
        }
    }

    private static string Transformed(string text, ComputedStyle style) =>
        style.Keyword(BoxStyles.TextTransform) switch
        {
            "uppercase" => TextCase.ToUpper(text, CaseLanguage.None, out _),
            "lowercase" => TextCase.ToLower(text, CaseLanguage.None, out _),
            "capitalize" => TextCase.Capitalize(text, '\0'),
            _ => text,
        };

    private static bool KeepsSpace(TextPart part) =>
        part.Element.GetAttributeValue("xml:space") == "preserve"
        || part.Style.Get(WhiteSpace) is CssKeyword { Name: "pre" or "pre-wrap" or "break-spaces" };

    private TextPart PartOf(HtmlElement element)
    {
        ComputedStyle style = _styles.GetComputedStyle(element);
        FontQuery asked = LayoutContext.QueryOf(style);
        float size = Math.Clamp(asked.Size, LeastFontSize, MostFontSize);
        float scale = asked.Size / size;
        FontHandle font = _text.Measurer.ResolveFont(new FontQuery(asked.Families, size, asked.Weight, asked.Slant));
        FontLineMetrics metrics = _text.Measurer.GetMetrics(font);
        TextSpacing spacing = TextSpacing.Of(style);
        if (scale > 0)
            spacing = new TextSpacing(spacing.Letter / scale, spacing.Word / scale);
        return new TextPart(element, style, font, spacing, scale, BaselineDrop(style, metrics) * scale);
    }

    // How far below the line the page names the letters' own baseline is; as in Chrome, from the element's own font.
    private static float BaselineDrop(ComputedStyle style, FontLineMetrics metrics)
    {
        string line = style.Keyword(AlignmentBaseline);
        if (line is "auto" or "baseline")
            line = style.Keyword(DominantBaseline);
        return line switch
        {
            "middle" => metrics.XHeight / 2,
            "central" => (metrics.Ascent - metrics.Descent) / 2,
            "hanging" => metrics.Ascent * 0.8f,
            "mathematical" => metrics.Ascent / 2,
            "before-edge" or "text-before-edge" => metrics.Ascent,
            "after-edge" or "text-after-edge" or "ideographic" => -metrics.Descent,
            _ => 0,
        };
    }

    // The runs of letters that nothing places apart, each chunk of them that starts at a place of its own set about that
    // place by its text-anchor (SVG 2 §11.10.1).
    private List<TextRun> Place(TextContent content)
    {
        var runs = new List<TextRun>();
        List<Letter> letters = content.Letters;
        string all = content.Text.ToString();
        (float x, float y, float start) = (0, 0, 0);
        int chunk = 0;
        for (int from = 0, to; from < letters.Count; from = to)
        {
            Letter letter = letters[from];
            if (from > 0 && (letter.X is not null || letter.Y is not null))
            {
                Anchor(runs, chunk, x - start);
                chunk = runs.Count;
            }
            x = letter.X ?? x;
            y = letter.Y ?? y;
            x += letter.Dx;
            y += letter.Dy;
            // As in Chrome, dx does not widen the chunk it starts.
            if (chunk == runs.Count)
                start = x;
            to = from + 1;
            while (to < letters.Count && letters[to].Part == letter.Part && (!letters[to].StartsRun || EndsPair(all, to)))
                to++;
            TextPart part = content.Parts[letter.Part];
            string text = all[from..to];
            runs.Add(new TextRun(part, text, x, y));
            foreach (float advance in _text.Advances(part.Font, text, part.Spacing))
                x += advance * part.Scale;
        }
        Anchor(runs, chunk, x - start);
        return runs;
    }

    private static bool EndsPair(string text, int at) => char.IsLowSurrogate(text[at]) && char.IsHighSurrogate(text[at - 1]);

    private static void Anchor(List<TextRun> runs, int first, float width)
    {
        if (first == runs.Count)
            return;
        float shift = runs[first].Part.Style.Keyword(TextAnchor) switch
        {
            "middle" => width / 2,
            "end" => width,
            _ => 0,
        };
        if (shift != 0)
            for (int i = first; i < runs.Count; i++)
                runs[i] = runs[i] with { X = runs[i].X - shift };
    }
}
