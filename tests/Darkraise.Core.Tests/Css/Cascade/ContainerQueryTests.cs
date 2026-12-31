using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// What Chrome 150 computes for the elements of a container.
[Trait("Category", "Webview")]
public sealed class ContainerQueryTests
{
    private sealed class Page : IDisposable
    {
        internal Page(string html, float width = 1000, float height = 800)
        {
            Document = HtmlDocument.Parse(html);
            Styles = new StyleEngine(Document, new CssMedia { ViewportWidth = width, ViewportHeight = height });
            Layout = LayOut();
        }

        internal HtmlDocument Document { get; }

        internal StyleEngine Styles { get; }

        internal DocumentLayout Layout { get; private set; }

        internal DocumentLayout LayOut() =>
            Layout = DocumentLayout.Run(
                Document,
                Styles,
                Tests.Layout.WebUnitLayout.Measurer(),
                SimpleLineBreaker.Instance,
                (float)Styles.Media.ViewportWidth,
                (float)Styles.Media.ViewportHeight
            );

        internal string Value(string id, string property, string? pseudo = null) =>
            Styles.GetComputedStyle(Document.GetElementById(id)!, pseudo).GetPropertyValue(property);

        public void Dispose() => Styles.Dispose();
    }

    [Theory]
    [InlineData("(width)", true)]
    [InlineData("(width:400px)", true)]
    [InlineData("(width: 25em)", true)]
    [InlineData("(min-width:calc(200px + 200px))", true)]
    [InlineData("(400px<=width<401px)", true)]
    [InlineData("(width>=calc(100px*4))", true)]
    [InlineData("(400px = width)", true)]
    [InlineData("(width > 0)", true)]
    [InlineData("(height)", false)]
    [InlineData("(height > 0)", false)]
    [InlineData("not (height>0)", false)]
    [InlineData("not (width<10px)", true)]
    [InlineData("(width>0) or (height>0)", false)]
    [InlineData("(height>0) or (width>0)", false)]
    [InlineData("(orientation:landscape)", false)]
    [InlineData("(aspect-ratio > 1/1)", false)]
    [InlineData("(inline-size:400px)", true)]
    [InlineData("(block-size>0)", false)]
    [InlineData("foo", false)]
    [InlineData("foo (width)", false)]
    [InlineData("none (width)", false)]
    [InlineData("not", false)]
    [InlineData("(foo)", false)]
    [InlineData("not (foo)", false)]
    [InlineData("(foo) or (width)", false)]
    [InlineData("((width) and (width>1px))", true)]
    [InlineData("(width) and (width) or (width)", false)]
    [InlineData("style(--a:1)", false)]
    [InlineData("(width: 40cqw)", true)]
    [InlineData("(width: 40vw)", true)]
    [InlineData("(width:-1px)", false)]
    [InlineData("(width>-1px)", true)]
    [InlineData("(width:400)", false)]
    [InlineData("(width) , (height)", true)]
    [InlineData("(foo:1), (width)", true)]
    [InlineData("(min-width)", false)]
    [InlineData("(width > (200px + 100px))", false)]
    [InlineData("((width))", true)]
    [InlineData("(width) and not (height)", false)]
    [InlineData("(width)and (width)", true)]
    [InlineData("(max-width:400px) and (min-width:400px)", true)]
    [InlineData("(color)", false)]
    [InlineData("not (width) or (width)", false)]
    [InlineData("only (width)", false)]
    [InlineData("(prefers-color-scheme:light)", false)]
    [InlineData("screen", false)]
    [InlineData("(width: var(--w))", false)]
    [InlineData("(width: max(400px,10px))", true)]
    [InlineData("(0<=width)", true)]
    [InlineData("(400px >= width > 0)", true)]
    [InlineData("(400px>width>0)", false)]
    [InlineData("(width == 400px)", false)]
    [InlineData("NOT (width<1px)", true)]
    [InlineData("(WIDTH:400PX)", true)]
    [InlineData("scroll-state(stuck: top)", false)]
    [InlineData("not scroll-state(stuck: top)", false)]
    [InlineData("selector(a)", false)]
    [InlineData("(width) or selector(a)", false)]
    [InlineData("name", false)]
    [InlineData("and (width)", false)]
    [InlineData("normal (width)", false)]
    [InlineData("default (width)", false)]
    [InlineData("inherit (width)", false)]
    [InlineData("(width = 400.015px)", true)]
    [InlineData("(width = 400.016px)", false)]
    [InlineData("(min-width: 400.01px)", true)]
    [InlineData("(max-width: 399.99px)", true)]
    [InlineData("(max-width: 399.98px)", false)]
    [InlineData("(width > 399.99px)", true)]
    [InlineData("(width > 400px)", false)]
    [InlineData("(width < 400px)", false)]
    [InlineData("auto (width)", false)]
    [InlineData("size (width)", false)]
    public void A_condition_holds_as_in_Chrome(string condition, bool holds)
    {
        using var page = new Page(
            $"<style>@container {condition} {{ #x {{ z-index: 1 }} }}</style>"
                + "<div style='container-type: inline-size; width: 400px'><p id=x>x</p></div>"
        );
        Assert.Equal(holds ? "1" : "auto", page.Value("x", "z-index"));
    }

    [Theory]
    [InlineData("style(--a:1)", true)]
    [InlineData("style(--a: 1 )", true)]
    [InlineData("style(--a)", true)]
    [InlineData("style(--z)", false)]
    [InlineData("not style(--z)", true)]
    [InlineData("not style(--a)", false)]
    [InlineData("style(--a:2)", false)]
    [InlineData("style(--e:)", true)]
    [InlineData("style(--e)", true)]
    [InlineData("style(--i)", false)]
    [InlineData("style(--i:initial)", true)]
    [InlineData("style(--z:initial)", true)]
    [InlineData("style(--a:initial)", false)]
    [InlineData("style(not (--a:2))", true)]
    [InlineData("style(--n:5px)", true)]
    [InlineData("style(--n>4px)", true)]
    [InlineData("style(4px<--n)", true)]
    [InlineData("style(--n > 0)", true)]
    [InlineData("style(0 < --n)", true)]
    [InlineData("style(--n < 0)", false)]
    [InlineData("style(--n < 9)", false)]
    [InlineData("style(--n > 0%)", false)]
    [InlineData("style(--a > 0px)", false)]
    [InlineData("style(--c:red)", true)]
    [InlineData("style(color:red)", false)]
    [InlineData("style(--c:RED)", false)]
    [InlineData("style(--a:1 !important)", true)]
    [InlineData("style(display:block)", false)]
    [InlineData("not style(display:block)", false)]
    [InlineData("style((--a:1) or (--z))", true)]
    [InlineData("(style(--a:1))", true)]
    [InlineData("style(--a:unset)", false)]
    [InlineData("style(--a:inherit)", false)]
    [InlineData("style(--b: x y)", true)]
    [InlineData("zz", true)]
    [InlineData("zz style(--a:1)", true)]
    [InlineData("zz (width)", false)]
    [InlineData("zz not style(--z)", true)]
    [InlineData("yy (style(--a:1))", true)]
    [InlineData("xx style(--a:1)", false)]
    [InlineData("ZZ", false)]
    public void A_condition_on_custom_properties_holds_as_in_Chrome(string condition, bool holds)
    {
        using var page = new Page(
            "<style>#p { --a:1; --b: x y; --e:; --n:5px; --c:red; --i:initial; container-name: yy zz }"
                + $"@container {condition} {{ #x {{ z-index: 1 }} }}</style><div id=p><p id=x>x</p></div>"
        );
        Assert.Equal(holds ? "1" : "auto", page.Value("x", "z-index"));
    }

    [Fact]
    public void Each_condition_that_is_asked_is_a_step()
    {
        var meter = new Meter();
        ContainerQuery query = ContainerQuery.Parse(
            CssParser.ParseComponentValues(string.Join(",", Enumerable.Repeat("(foo)", 500)), CssLimits.Default, default),
            null
        );
        Assert.False(query.Matches(null, null, meter));
        Assert.Equal(500, meter.Steps);
    }

    private sealed class Meter : ISelectorMeter
    {
        internal int Steps { get; private set; }

        public void Step(int count) => Steps += count;

        public void Allocate(long bytes) { }
    }

    [Theory]
    [InlineData("container: a", "a", "normal")]
    [InlineData("container: a b / inline-size", "a b", "inline-size")]
    [InlineData("container: none / size", "none", "size")]
    [InlineData("container: A / SIZE", "A", "size")]
    [InlineData("container: a / normal", "a", "normal")]
    [InlineData("container: normal", "normal", "normal")]
    [InlineData("container: / size", "none", "normal")]
    [InlineData("container: a none", "none", "normal")]
    [InlineData("container: NOT", "none", "normal")]
    [InlineData("container: default", "none", "normal")]
    [InlineData("container: a /", "none", "normal")]
    [InlineData("container-type: size inline-size", "none", "normal")]
    [InlineData("container-type: block-size", "none", "normal")]
    [InlineData("container-name: a a", "a a", "normal")]
    [InlineData("container-name: a or", "none", "normal")]
    [InlineData("container-name: --x", "--x", "normal")]
    [InlineData("container-name: a,b", "none", "normal")]
    public void The_properties_compute_as_in_Chrome(string declaration, string name, string type)
    {
        using var page = new Page($"<p id=x style='{declaration}'>x</p>");
        Assert.Equal((name, type), (page.Value("x", "container-name"), page.Value("x", "container-type")));
    }

    private const string Units =
        "<style>#x { width: 10cqw; height: 10cqh; padding: 1cqmin 1cqmax; top: 1cqb; left: 1cqi }</style>";

    [Theory]
    [InlineData(
        "<div style='container-type:size;width:500px;height:200px'><div style='container-type:inline-size;width:300px'><p id=x>a",
        "30px,20px,2px,3px,2px,3px"
    )]
    [InlineData("<p id=x>a", "100px,80px,8px,10px,8px,10px")]
    [InlineData(
        "<div style='container-type:inline-size;width:400px'><div style='container-type:inline-size;display:contents'><p id=x>a",
        "40px,80px,4px,8px,8px,4px"
    )]
    [InlineData(
        "<div style='container-type:inline-size;width:400px'><span style='container-type:inline-size'><b id=x>a",
        "40px,80px,4px,8px,8px,4px"
    )]
    [InlineData(
        "<div style='container-type:inline-size;width:400px'><table><tr><td style='container-type:inline-size'><p id=x>a",
        "40px,80px,4px,8px,8px,4px"
    )]
    public void A_container_unit_is_of_the_nearest_container_with_a_size(string body, string expected)
    {
        using var page = new Page(Units + body);
        string[] properties = ["width", "height", "padding-top", "padding-left", "top", "left"];
        Assert.Equal(expected, string.Join(',', properties.Select(property => page.Value("x", property))));
    }

    [Fact]
    public void The_pseudo_elements_of_a_container_ask_it_and_the_container_itself_does_not()
    {
        using var page = new Page(
            "<style>#c { container-type: inline-size; width: 300px; font-size: 10cqw }"
                + "#c::before { content: 'a'; font-size: 10cqw } @container (width > 200px) { #c, #c::before { z-index: 2 } }"
                + "@container (width > 200px) { #c::after { content: 'b' } }</style><div id=c></div>"
        );
        Assert.Equal(("100px", "auto"), (page.Value("c", "font-size"), page.Value("c", "z-index")));
        Assert.Equal(("30px", "2"), (page.Value("c", "font-size", "::before"), page.Value("c", "z-index", "::before")));
        Assert.True(
            page.Styles.MayGenerateContent(page.Document.GetElementById("c")!, Darkraise.Css.Selectors.CssPseudoElement.After)
        );
    }

    [Fact]
    public void Nested_queries_ask_a_container_each()
    {
        using var page = new Page(
            "<style>#o { container: o / inline-size; width: 500px } #c { container: c d / inline-size; width: 300px }"
                + "@container o (width: 500px) { #x { top: 3px } } @container d (width: 300px) { #x { bottom: 1px } }"
                + "@layer a { @media all { @supports (width: 1cqw) { @container (width: 300px) { @container o (width: 500px) { #x { left: 2px } } } } } }"
                + "#x { @container o (width: 500px) { right: 4px } } @container (width: 500px) { #x { z-index: 1 } }</style>"
                + "<div id=o><div id=c><p id=x>a</p></div></div>"
        );
        string[] properties = ["top", "right", "bottom", "left", "z-index"];
        Assert.Equal("3px,4px,1px,2px,auto", string.Join(',', properties.Select(property => page.Value("x", property))));
    }

    // Each level's answer changes the size of the next one.
    [Fact]
    public void Containers_in_one_another_settle_from_the_outside_in()
    {
        const int Depth = 12;
        string open = string.Concat(Enumerable.Range(0, Depth).Select(i => $"<div class=c id=c{i}>"));
        using var page = new Page(
            $"<style>.c {{ container-type: inline-size }} @container (width >= 100px) {{ .c {{ margin-right: 10px }} }}</style>{open}"
        );
        Assert.Equal(
            1000 - 16 - 10 * (Depth - 1),
            page.Layout.BorderBox(page.Document.GetElementById($"c{Depth - 1}")!)!.Value.Width
        );
        Assert.Empty(page.Layout.Issues);
    }

    [Fact]
    public void More_levels_than_the_passes_are_cut_and_told_of()
    {
        const int Depth = LayoutLimits.MaxContainerPasses + 8;
        string open = string.Concat(Enumerable.Range(0, Depth).Select(i => $"<div class=c id=c{i}>"));
        using var page = new Page(
            $"<style>.c {{ container-type: inline-size; padding-left: 0 }} @container (width >= 50000px) {{ .c {{ padding-left: 1px }} }}"
                + "@container (width < 50000px) { .c { width: calc(100cqw - 2px) } }</style>"
                + open
        );
        Assert.Contains(page.Layout.Issues, issue => issue.Kind == LayoutIssueKind.ContainerPasses);
        for (int i = 0; i < 4 && page.LayOut().Issues.Count > 0; i++) { }
        Assert.Empty(page.Layout.Issues);
        Assert.Equal(984 - 2 * (Depth - 1), page.Layout.BorderBox(page.Document.GetElementById($"c{Depth - 1}")!)!.Value.Width);
    }

    [Fact]
    public void A_page_that_asks_for_no_container_is_laid_out_and_styled_once()
    {
        using var page = new Page(
            "<style>p { width: 10vw }</style><div style='container-type: inline-size'><p id=x>x</p></div><p>y</p>"
        );
        StyleVersions made = page.Styles.Versions;
        int restyled = page.Styles.RestyledCount;
        page.LayOut();
        Assert.Equal((made, restyled), (page.Styles.Versions, page.Styles.RestyledCount));
        Assert.Equal(1, made.Layout);
    }

    [Fact]
    public void Only_the_styles_below_a_container_that_answers_otherwise_are_made_again()
    {
        using var page = new Page(
            "<style>.c { container-type: inline-size } @container (width > 300px) { p { color: red } }</style>"
                + "<div class=c id=a style='width: 200px'><p>x</p><p>y</p></div><div class=c id=b style='width: 200px'><p>z</p></div>"
        );
        page.Document.GetElementById("a")!.SetAttribute("style", "width: 250px");
        page.LayOut();
        Assert.Equal(3, page.Styles.RestyledCount);
        StyleVersions before = page.Styles.Versions;
        page.Document.GetElementById("b")!.SetAttribute("style", "width: 350px");
        page.LayOut();
        Assert.Equal(2, page.Styles.RestyledCount);
        Assert.Equal(before.Layout + 1, page.Styles.Versions.Layout);
    }

    [Fact]
    public void A_query_that_is_not_known_is_reported()
    {
        using var page = new Page(
            "<style>@container scroll-state(stuck: top) { p { color: red } } @container (width) { p { color: red } }</style><p>x"
        );
        CssIssue issue = Assert.Single(page.Styles.Issues);
        Assert.Equal((CssIssueKind.UnsupportedAtRule, "@container scroll-state(stuck: top)"), (issue.Kind, issue.Subject));
    }
}
