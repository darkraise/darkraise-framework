using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Generated;

// The text of the boxes as Chrome 150 has it (DOMSnapshot.captureSnapshot), in the order of the document, a list item's
// marker first.
[Trait("Category", "Webview")]
public class GeneratedContentTests
{
    private const string Shown = "i::before { content: counters(a, '.') } ";
    private const string Quoted = "i::before { content: open-quote } i::after { content: close-quote } ";
    private const string Numbered = "li::before { content: counters(list-item, '.') } ";

    [Theory]
    [InlineData("i { counter-increment: a }", "<i></i><i></i><div><i></i></div><i></i>", "1|2|3|4")]
    [InlineData("i { counter-increment: a } div { counter-reset: a 5 }", "<div><i></i><i></i></div><i></i>", "6|7|8")]
    [InlineData(
        "i { counter-increment: a } .r { counter-reset: a 5 }",
        "<p><b class=r></b><i></i><b class=r></b><i></i></p><i></i>",
        "6|6|1"
    )]
    [InlineData(
        "div { counter-reset: a } i { counter-increment: a }",
        "<div><i></i><div><i></i><i></i><div><i></i></div></div><i></i></div>",
        "1|1.1|1.2|1.2.1|2"
    )]
    [InlineData("i { counter-set: a 7; counter-increment: a 3; counter-reset: a 1 }", "<i></i><i></i>", "7|7")]
    [InlineData("i { counter-increment: a -2 a -3 }", "<i></i><i></i>", "-5|-10")]
    [InlineData("i { counter-increment: a 2147483647 }", "<i></i><i></i>", "2147483647|2147483647")]
    [InlineData("u { counter-increment: a 3 }", "<b><s><u></u></s></b><b><s><u></u><i></i></s></b><i></i>", "3|0")]
    [InlineData("u { counter-increment: a 3 } s { counter-reset: a 1 }", "<s><s><i></i></s><u></u><i></i></s><i></i>", "1.1|4|4")]
    [InlineData("i, s { counter-increment: a }", "<i></i><s hidden></s><i></i><s style='display: contents'></s><i></i>", "1|2|4")]
    [InlineData(
        "body { counter-reset: a } b::before { content: ''; counter-increment: a }",
        "<b></b><i></i><u><b></b></u><i></i>",
        "1|2"
    )]
    [InlineData("b::before { content: ''; counter-increment: a }", "<u><b></b></u><u><b></b></u><i></i>", "0")]
    [InlineData("body { counter-reset: a } u::before { content: ''; counter-reset: a 4 }", "<u><i></i></u><i></i>", "0|0")]
    [InlineData("u::before { content: ''; counter-reset: a 4 }", "<u><i></i></u><i></i>", "4|0")]
    [InlineData("body { counter-reset: a } u { counter-reset: a 4 }", "<b><u></u><i></i></b>", "0")]
    [InlineData(
        "i::before { content: counters(list-item, '.') }",
        "<ol><li><li></ol><i></i><ul><li></ul><i></i><div><ol><li><i></i></ol><i></i></div>",
        "1. |2. |2|\u2022|1|1. |1.1|1"
    )]
    public void Counters_count_in_their_scopes(string css, string html, string texts) => Check(Shown + css, html, texts);

    [Theory]
    [InlineData(
        "i::before { content: counter(a, lower-alpha) counter(b) 'x' counter(a, none) counter(a, square) }",
        "<i></i>",
        "c0x\u25A0"
    )]
    [InlineData("i::before { content: counters(a, '-', upper-roman) }", "<i></i><i></i>", "III|VI")]
    [InlineData("i::before { content: counter(a) / 'alt' counter(a) }", "<i></i>", "3")]
    [InlineData("i::before { content: counter(a, nope) }", "<i></i>", "3")]
    [InlineData("i::before { content: counter(a, 'x') }", "<i></i>", "")]
    public void A_counter_is_written_in_its_style(string css, string html, string texts) =>
        Check("i { counter-increment: a 3 } " + css, html, texts);

    [Theory]
    [InlineData("", "<ol><li><li><ul><li><li></ul><li></ol>", "1. |1|2. |2|\u25E6|2.1|\u25E6|2.2|3. |3")]
    [InlineData("", "<ol start=5><li><li value=9><li></ol>", "5. |5|9. |6|10. |7")]
    [InlineData("", "<ol reversed start=5><li><li></ol>", "5. |5|4. |4")]
    [InlineData("li { counter-increment: list-item 2 }", "<ol><li><li></ol>", "2. |2|4. |4")]
    [InlineData("li { counter-increment: x }", "<ol><li><li></ol>", "1. |1|2. |2")]
    [InlineData("ol { counter-reset: list-item 5 }", "<ol><li><li></ol>", "1. |6|2. |7")]
    [InlineData("li { counter-set: list-item 5 }", "<ol><li><li></ol>", "5. |5|5. |5")]
    [InlineData("li { counter-reset: list-item 5 }", "<ol><li><li></ol>", "1. |0.5|2. |0.5")]
    [InlineData("li { counter-increment: list-item -1 }", "<ol start=5><li><li value=9><li></ol>", "3. |3|9. |2|8. |1")]
    [InlineData("li { display: block }", "<ol><li><li></ol>", "0|0")]
    [InlineData("li { list-style: none }", "<li></li><li></li><div><li></li></div>", "1|2|3")]
    [InlineData(
        "p { display: list-item; list-style: none } p::before { content: counter(list-item) }",
        "<ol><p></p><p></p></ol>",
        "0|0"
    )]
    [InlineData("li::marker { content: counter(list-item) ') ' attr(title) }", "<ol><li title=T><li></ol>", "1) T|1|2) |2")]
    public void Lists_count_the_list_item_counter(string css, string html, string texts) => Check(Numbered + css, html, texts);

    [Theory]
    [InlineData(
        "attr(title) '-' attr(data-x) '-' attr(DATA-Y) attr(z, 'fb')",
        "<i title=t data-x=1 data-y=2></i><i></i>",
        "t-1-2fb|--fb"
    )]
    [InlineData("attr(title)", "<i></i><i title=''></i><i title=' a  b '></i>", " a  b ")]
    [InlineData("attr(title raw-string, 'x')", "<i title=''></i><i></i>", "x")]
    [InlineData("'a' attr(title,)", "<i title=t></i><i></i>", "at|a")]
    public void An_attribute_is_shown_as_it_is(string content, string html, string texts) =>
        Check($"i::before {{ content: {content} }}", html, texts);

    [Theory]
    [InlineData("", "<i>a<i>b<i>c</i></i></i><i>d</i>", "\u201C|a|\u2018|b|\u2018|c|\u2019|\u2019|\u201D|\u201C|d|\u201D")]
    [InlineData("body { quotes: '<' '>' '[' ']' }", "<i>a<i>b<i>c</i></i></i>", "<|a|[|b|[|c|]|]|>")]
    [InlineData("body { quotes: none }", "<i>a<i>b</i></i>", "a|b")]
    [InlineData(
        "body { quotes: '<' '>' } i::before { content: close-quote } i::after { content: open-quote 'x' no-close-quote }",
        "<i>a</i><i>b</i>",
        "a|<x|b|<x"
    )]
    [InlineData(
        "body { quotes: '<' '>' '[' ']' } i::before { content: no-open-quote 'n' open-quote } i::after { content: none }",
        "<i>a</i><i>b</i>",
        "n[|a|n[|b"
    )]
    [InlineData("b { display: none } i::after { content: none }", "<i>a</i><b><i></i></b><i>b</i>", "\u201C|a|\u2018|b")]
    public void Quotes_go_by_their_depth(string css, string html, string texts) => Check(Quoted + css, html, texts);

    [Theory]
    [InlineData("en", "\u201Ca\u2018b\u2019\u201D")]
    [InlineData("xx", "\u201Ca\u2018b\u2019\u201D")]
    [InlineData("fr", "\u00ABa\u00ABb\u00BB\u00BB")]
    [InlineData("fr-CH", "\u00ABa\u2039b\u203A\u00BB")]
    [InlineData("de-CH", "\u201Ea\u201Ab\u2018\u201C")]
    [InlineData("it", "\u00ABa\u201Cb\u201D\u00BB")]
    [InlineData("ru", "\u00ABa\u201Eb\u201C\u00BB")]
    [InlineData("pl", "\u201Ea\u00ABb\u00BB\u201D")]
    [InlineData("nl", "\u2018a\u2018b\u2019\u2019")]
    [InlineData("sv", "\u201Da\u2019b\u2019\u201D")]
    [InlineData("no", "\u00ABa\u2018b\u2019\u00BB")]
    [InlineData("sr", "\u201Ea\u2019b\u2019\u201D")]
    [InlineData("hr", "\u201Ea\u201Ab\u2018\u201C")]
    [InlineData("pt", "\u201Ca\u2018b\u2019\u201D")]
    [InlineData("pt-PT", "\u00ABa\u201Cb\u201D\u00BB")]
    [InlineData("fr-CA", "\u00ABa\u201Db\u201C\u00BB")]
    [InlineData("am", "\u00ABa\u2039b\u203A\u00BB")]
    [InlineData("zh-Hant", "\u300Ca\u300Eb\u300F\u300D")]
    [InlineData("nb", "\u00ABa\u2018b\u2019\u00BB")]
    [InlineData("hu", "\u201Ea\u00BBb\u00AB\u201D")]
    [InlineData("ar", "\u201Da\u2019b\u2018\u201C")]
    [InlineData("ja", "\u300Ca\u300Eb\u300F\u300D")]
    [InlineData("bg", "\u201Ea\u201Eb\u201C\u201C")]
    public void Automatic_quotes_are_the_language_s(string language, string text) =>
        Assert.Equal(text, string.Concat(Texts("", $"<p lang={language}><q>a<q>b</q></q></p>")));

    [Fact]
    public void An_attribute_shown_is_laid_out_again_when_it_changes()
    {
        HtmlDocument document = HtmlDocument.Parse("<style>i::before { content: attr(data-n) }</style><i data-n=1 data-m=1></i>");
        using var styles = new StyleEngine(document);
        _ = Run(document, styles);
        int before = styles.Versions.Layout;
        HtmlElement shown = document.QuerySelector("i")!;
        shown.SetAttribute("data-m", "2");
        styles.Update();
        Assert.Equal(before, styles.Versions.Layout);
        shown.SetAttribute("data-n", "2");
        styles.Update();
        Assert.NotEqual(before, styles.Versions.Layout);
        Assert.Equal(["2"], TextsOf(Run(document, styles).Root!));
    }

    [Fact]
    public void Generated_text_stays_inside_the_layout_s_budget()
    {
        string separator = new('x', 1_000_000);
        string depth = string.Concat(Enumerable.Repeat("<div>", 200));
        HtmlDocument document = HtmlDocument.Parse(
            $"<style>div {{ counter-reset: a }} i::before {{ content: counters(a, '{separator}') }}</style>{depth}"
                + string.Concat(Enumerable.Repeat("<i></i>", 200))
        );
        using var styles = new StyleEngine(document);
        DocumentLayout layout = Run(document, styles);
        long characters = TextsOf(layout.Root!).Sum(text => (long)text.Length);
        Assert.InRange(characters, 1, LayoutLimits.MaxContentBytes / LayoutLimits.BytesPerCharacter);
        Assert.Contains(layout.Issues, issue => issue.Kind == LayoutIssueKind.ContentSize);
    }

    private static void Check(string css, string html, string texts) => Assert.Equal(texts, string.Join('|', Texts(css, html)));

    private static List<string> Texts(string css, string html)
    {
        HtmlDocument document = HtmlDocument.Parse($"<!DOCTYPE html><style>{css}</style>{html}");
        using var styles = new StyleEngine(document);
        return TextsOf(Run(document, styles).Root!);
    }

    private static DocumentLayout Run(HtmlDocument document, StyleEngine styles) =>
        DocumentLayout.Run(document, styles, WebUnitLayout.Measurer(), SimpleLineBreaker.Instance, 800, 600);

    private static List<string> TextsOf(LayoutBox root)
    {
        var texts = new List<string>();
        var pending = new Stack<LayoutBox>([root]);
        while (pending.TryPop(out LayoutBox? box))
        {
            if (box.Text.Length > 0)
                texts.Add(box.Text);
            for (int i = box.Children.Count - 1; i >= 0; i--)
                pending.Push(box.Children[i]);
            if (box.Marker is { } marker)
                pending.Push(marker);
        }
        return texts;
    }
}
