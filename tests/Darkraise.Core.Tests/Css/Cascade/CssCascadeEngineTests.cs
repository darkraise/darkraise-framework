using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

[Trait("Category", "Webview")]
public sealed class CssCascadeEngineTests
{
    private static (HtmlDocument Document, StyleEngine Engine) Load(string html, CssMedia? media = null)
    {
        HtmlDocument document = HtmlDocument.Parse(html);
        return (document, new StyleEngine(document, media));
    }

    private static string Value(StyleEngine engine, HtmlDocument document, string id, string property) =>
        engine.GetComputedStyle(document.GetElementById(id)!).GetPropertyValue(property);

    // Every longhand of every element, as text: what a fresh engine and an updated one must agree on.
    private static List<string> Snapshot(StyleEngine engine, HtmlDocument document) =>
        [
            .. document
                .DescendantElements()
                .SelectMany(e =>
                {
                    ComputedStyle style = engine.GetComputedStyle(e);
                    string before = engine.GetComputedStyle(e, "::before").GetPropertyValue("width");
                    return CssProperties
                        .Longhands.Select(p => $"{e.LocalName}#{e.Id} {p.Name}={style.GetPropertyValue(p.Name)}")
                        .Append($"{e.LocalName}#{e.Id}::before width={before}");
                }),
        ];

    [Fact]
    public void A_class_written_many_times_adds_its_rules_once()
    {
        // 200,000 class names: a scan of the earlier names per name would be quadratic in them.
        string classes = string.Join(" ", Enumerable.Repeat("a b\tc", 100_000));
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>.a {{ margin-top: 1px }} .b {{ margin-left: 2px }} .a.b {{ margin-right: 3px }}</style><div id=x class='{classes}'></div>"
        );
        var candidates = new List<CascadeRule>();
        engine.Rules.CollectCandidates(
            document.GetElementById("x")!,
            CssPseudoElement.None,
            withContent: false,
            RuleReach.Tree,
            candidates
        );
        Assert.Equal(3, candidates.Count(r => r.Origin == CssOrigin.Author));
        Assert.Equal("3px", Value(engine, document, "x", "margin-right"));
    }

    // As Chrome 150 computes them.
    [Theory]
    [InlineData("all: unset", "inline|0px|none|none|right|rgb(9, 9, 9)|1px|help")]
    [InlineData("all: initial", "inline|0px|none|none|start|rgb(0, 0, 0)|1px|auto")]
    [InlineData("all: inherit", "block|5px|solid|none|right|rgb(9, 9, 9)|1px|help")]
    [InlineData("all: revert", "inline-block|1px|outset|auto|center|rgb(0, 0, 0)|1px|default")]
    [InlineData("all: var(--unset); color: red", "inline|0px|none|none|right|rgb(255, 0, 0)|1px|help")]
    [InlineData("color: red; all: unset", "inline|0px|none|none|right|rgb(9, 9, 9)|1px|help")]
    [InlineData("all: 3px", "inline-block|7px|outset|auto|center|rgb(0, 128, 0)|1px|default")]
    public void All_sets_every_property_but_the_custom_ones(string declarations, string expected)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>div { color: rgb(9, 9, 9); padding: 5px; border: 2px solid; text-align: right; cursor: help; --unset: unset; --kept: 1px }"
                + $"button {{ padding: 7px; color: green }}</style><div><button id=x style='{declarations}'>"
        );
        string[] names = ["display", "padding-top", "border-top-style", "appearance", "text-align", "color", "--kept", "cursor"];
        Assert.Equal(expected, string.Join('|', names.Select(name => Value(engine, document, "x", name).Trim())));
    }

    [Theory]
    [InlineData("overflow-x: auto", "auto auto")]
    [InlineData("overflow-y: hidden", "auto hidden")]
    [InlineData("overflow-x: clip; overflow-y: scroll", "hidden scroll")]
    [InlineData("overflow-x: hidden; overflow-y: clip", "hidden hidden")]
    [InlineData("overflow-x: clip", "clip visible")]
    [InlineData("display: table; overflow: hidden", "hidden hidden")]
    [InlineData("display: inline-table; overflow: clip", "clip clip")]
    [InlineData("display: table; overflow: auto", "visible visible")]
    [InlineData("display: table; overflow-x: hidden", "visible visible")]
    [InlineData("display: table; overflow-x: clip", "clip visible")]
    [InlineData("display: table; overflow: hidden clip", "visible visible")]
    [InlineData("overflow: clip", "clip clip")]
    public void An_axis_beside_one_that_scrolls_can_scroll(string declarations, string expected)
    {
        (HtmlDocument document, StyleEngine engine) = Load($"<div id=x style='{declarations}'></div>");
        Assert.Equal(expected, Value(engine, document, "x", "overflow-x") + " " + Value(engine, document, "x", "overflow-y"));
    }

    private sealed class Counter : ISelectorMeter
    {
        public long Steps { get; private set; }

        public void Step(int count) => Steps += count;

        public void Allocate(long bytes) { }
    }

    // Each element has a few changes of the root's table, which is another one after the change.
    [Fact]
    public void Elements_compare_the_custom_properties_of_the_root_once()
    {
        string root = string.Concat(Enumerable.Range(0, 400).Select(i => $"--v{i}: {i}px;"));
        string elements = string.Concat(Enumerable.Range(0, 300).Select(i => $"<i id=i{i} style='--own: {i}; --v1: {i}px'></i>"));
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>:root {{ {root} }} .x {{ --v399: 7px }} .y {{ --new: 1 }} i {{ margin: var(--v1) var(--v399) var(--own) }}"
                + $" i {{ top: var(--v1); left: var(--v399); right: var(--new, 5px) }} #i5 {{ --v399: 3px }}</style>{elements}"
        );
        var counter = new Counter();
        engine.Meter = counter;
        string Shown(string id) =>
            string.Join(' ', from name in new[] { "top", "left", "--own", "--v3" } select Value(engine, document, id, name));
        Assert.Equal(("9px 399px 9 3px", "5px 3px 5 3px"), (Shown("i9"), Shown("i5")));
        long first = counter.Steps;
        document.DocumentElement!.SetAttribute("class", "x");
        Assert.Equal(("9px 7px 9 3px", "5px 3px 5 3px"), (Shown("i9"), Shown("i5")));
        Assert.InRange(counter.Steps - first, 1, 300 * 200);
        document.DocumentElement!.SetAttribute("class", "y");
        Assert.Equal(("9px 399px 9 3px", "5px 3px 5 3px"), (Shown("i9"), Shown("i5")));
        Assert.Equal("1", Value(engine, document, "i5", "--new"));
    }

    // The rules of ::before are found by the element's id, class or type, and what they answer is kept with its style.
    [Fact]
    public void Rules_of_pseudo_elements_cost_the_elements_they_may_match()
    {
        string rules = string.Concat(Enumerable.Range(0, 2000).Select(i => $".i{i}::before {{ content: '{i}' }}"));
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>{rules} #x.i3::before {{ content: 'x' }} b::after {{ content: 'b' }}</style><i id=x class='i3 i4'></i><b id=y></b>"
        );
        var counter = new Counter();
        engine.Meter = counter;
        (HtmlElement x, HtmlElement y) = (document.GetElementById("x")!, document.GetElementById("y")!);
        Assert.Equal("\"x\"", engine.GetComputedStyle(x, "::before").GetPropertyValue("content"));
        long before = counter.Steps;
        foreach (int _ in Enumerable.Range(0, 100))
            Assert.Equal(
                (true, false, false, true),
                (
                    engine.MayGenerateContent(x, CssPseudoElement.Before),
                    engine.MayGenerateContent(x, CssPseudoElement.After),
                    engine.MayGenerateContent(y, CssPseudoElement.Before),
                    engine.MayGenerateContent(y, CssPseudoElement.After)
                )
            );
        Assert.InRange(counter.Steps - before, 1, 100);
        x.SetAttribute("class", "");
        Assert.False(engine.MayGenerateContent(x, CssPseudoElement.Before));
    }

    // A control of a large disabled fieldset is disabled without a look at the fieldset's other children.
    [Fact]
    public void A_disabled_fieldset_is_not_searched_for_each_of_its_fields()
    {
        const int Fields = 2000;
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>:disabled { color: rgb(1, 2, 3) }</style><fieldset disabled><p></p><legend><input id=a></legend><legend><input id=b></legend>"
                + string.Concat(Enumerable.Repeat("<input>", Fields))
                + "<input id=c></fieldset>"
        );
        var counter = new Counter();
        engine.Meter = counter;
        Assert.Equal("rgb(0, 0, 0)", Value(engine, document, "a", "color"));
        Assert.Equal("rgb(1, 2, 3)", Value(engine, document, "b", "color"));
        Assert.Equal("rgb(1, 2, 3)", Value(engine, document, "c", "color"));
        foreach (HtmlElement element in document.DescendantElements())
            engine.GetComputedStyle(element);
        Assert.InRange(counter.Steps, Fields, Fields * 400);
    }

    // What Chrome 150 computes for a control whatever the page's rules say, unless they take its appearance away.
    [Theory]
    [InlineData("<input id=x type=checkbox style='padding:5px;border:3px solid red;border-radius:4px'>", "padding-top", "0px")]
    [InlineData("<input id=x type=checkbox style='padding:5px;border:3px solid red'>", "border-top-width", "0px")]
    [InlineData("<input id=x type=radio style='padding:5px;border:3px solid red'>", "border-top-color", "rgb(0, 0, 0)")]
    [InlineData("<input id=x type=radio style='border-radius:4px'>", "border-top-left-radius", "0px")]
    [InlineData("<input id=x type=checkbox style='appearance:none;padding:5px'>", "padding-top", "5px")]
    [InlineData("<input id=x type=checkbox>", "appearance", "auto")]
    [InlineData("<select id=x>", "appearance", "auto")]
    [InlineData("<select id=x style='line-height:3'>", "line-height", "normal")]
    [InlineData("<select id=x multiple style='line-height:30px'>", "line-height", "30px")]
    [InlineData("<input id=x type=submit style='line-height:30px'>", "line-height", "normal")]
    [InlineData(
        "<input id=x type=submit style='line-height:30px;padding:0;color:red;box-shadow:0 0 1px'>",
        "line-height",
        "normal"
    )]
    [InlineData("<input id=x type=submit style='line-height:30px;border:0'>", "line-height", "30px")]
    [InlineData("<input id=x type=reset style='line-height:30px;border-radius:4px'>", "line-height", "30px")]
    [InlineData("<input id=x type=button style='line-height:30px;background:red'>", "line-height", "30px")]
    [InlineData("<input id=x type=submit style='line-height:30px;appearance:none'>", "line-height", "30px")]
    [InlineData("<select id=x style='line-height:30px;border:0;background:red'>", "line-height", "normal")]
    [InlineData("<button id=x style='line-height:30px'>", "line-height", "30px")]
    [InlineData("<button id=x style='display:inline'>", "display", "inline-block")]
    [InlineData("<input id=x style='display:inline'>", "display", "inline-block")]
    [InlineData("<select id=x style='display:table-cell'>", "display", "inline-block")]
    [InlineData("<textarea id=x style='display:list-item'></textarea>", "display", "block")]
    [InlineData("<meter id=x style='display:inline'></meter>", "display", "inline-block")]
    [InlineData("<progress id=x style='display:table'></progress>", "display", "block")]
    [InlineData("<input id=x type=submit style='display:inline-flex'>", "display", "inline-flex")]
    [InlineData("<button id=x style='display:inline;appearance:none'>", "display", "inline")]
    [InlineData("<span id=x style='display:inline;appearance:button'></span>", "display", "inline")]
    [InlineData("<input id=x type=file>", "border-top-width", "0px")]
    [InlineData("<select id=x size=3>", "background-color", "rgb(255, 255, 255)")]
    [InlineData("<select id=x size=1>", "background-color", "rgb(239, 239, 239)")]
    public void Controls_keep_what_their_appearance_gives(string html, string property, string value)
    {
        (HtmlDocument document, StyleEngine engine) = Load(html);
        Assert.Equal(value, Value(engine, document, "x", property));
    }

    // Chromium 159's computed style of a file input's button, by itself and with rules of the page.
    [Theory]
    [InlineData("", "font-family", "Arial")]
    [InlineData("", "font-size", "20px")]
    [InlineData("", "font-weight", "400")]
    [InlineData("", "font-style", "normal")]
    [InlineData("", "letter-spacing", "normal")]
    [InlineData("", "text-indent", "0px")]
    [InlineData("", "text-transform", "none")]
    [InlineData("", "line-height", "normal")]
    [InlineData("", "color", "rgb(0, 0, 0)")]
    [InlineData("", "background-color", "rgb(239, 239, 239)")]
    [InlineData("", "padding-left", "6px")]
    [InlineData("", "border-top-width", "2px")]
    [InlineData("", "margin-right", "4px")]
    [InlineData("", "text-align", "center")]
    [InlineData("", "appearance", "auto")]
    [InlineData("::file-selector-button { line-height: 50px }", "line-height", "normal")]
    [InlineData("::file-selector-button { line-height: 50px; border: 0 }", "line-height", "50px")]
    [InlineData("input::file-selector-button { font: inherit }", "font-family", "serif")]
    [InlineData("input::-webkit-file-upload-button { font: inherit }", "font-weight", "700")]
    [InlineData("#x::file-selector-button { color: red }", "color", "rgb(255, 0, 0)")]
    [InlineData("#y::file-selector-button { color: red }", "color", "rgb(0, 0, 0)")]
    [InlineData("::file-selector-button { font-size: 2em }", "font-size", "40px")]
    public void A_file_inputs_button_has_a_style_of_its_own(string rules, string property, string value)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>input { font: italic bold 20px serif; letter-spacing: 3px; text-indent: 9px; text-transform: uppercase; "
                + $"color: blue }} {rules}</style><input id=y type=file><input id=x type=file>"
        );
        ComputedStyle button = engine.GetComputedStyle(document.GetElementById("x")!, "::file-selector-button");
        Assert.Equal(value, button.GetPropertyValue(property));
        Assert.Same(button, engine.GetComputedStyle(document.GetElementById("x")!).FileButton);
    }

    [Fact]
    public void The_button_of_a_file_input_follows_the_inputs_class_and_state()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>.a::file-selector-button { color: red }</style><input id=x type=file><input id=t>"
        );
        HtmlElement input = document.GetElementById("x")!;
        Assert.Null(engine.GetComputedStyle(document.GetElementById("t")!).FileButton);
        Assert.Equal("rgb(0, 0, 0)", Color());
        input.SetAttribute("class", "a");
        Assert.Equal("rgb(255, 0, 0)", Color());
        input.SetAttribute("class", "");
        input.SetAttribute("disabled", "");
        Assert.Equal("rgba(16, 16, 16, 0.3)", Color());

        string Color() => engine.GetComputedStyle(input).FileButton!.GetPropertyValue("color");
    }

    [Theory]
    [InlineData("<input id=x disabled>", "color", "rgb(84, 84, 84)", "rgb(170, 170, 170)")]
    [InlineData("<input id=x disabled>", "background-color", "rgba(239, 239, 239, 0.3)", "rgba(59, 59, 59, 0.3)")]
    [InlineData(
        "<textarea id=x disabled></textarea>",
        "border-top-color",
        "rgba(118, 118, 118, 0.3)",
        "rgba(118, 118, 118, 0.3)"
    )]
    [InlineData("<fieldset disabled><button id=x>", "color", "rgba(16, 16, 16, 0.3)", "rgba(255, 255, 255, 0.3)")]
    [InlineData("<input id=x type=reset disabled>", "background-color", "rgba(239, 239, 239, 0.3)", "rgba(19, 1, 1, 0.3)")]
    [InlineData("<select id=x disabled>", "color", "rgb(128, 128, 128)", "rgb(170, 170, 170)")]
    [InlineData("<select id=x disabled>", "opacity", "0.7", "0.7")]
    [InlineData("<input id=x type=checkbox disabled>", "background-color", "rgba(0, 0, 0, 0)", "rgba(0, 0, 0, 0)")]
    [InlineData("<input id=x>", "border-top-color", "rgb(118, 118, 118)", "rgb(133, 133, 133)")]
    [InlineData("<input id=x style='color:light-dark(red, currentcolor)'>", "color", "rgb(255, 0, 0)", "rgb(0, 0, 0)")]
    public void Controls_take_their_schemes_colours(string html, string property, string light, string dark)
    {
        (HtmlDocument document, StyleEngine engine) = Load(html);
        Assert.Equal(light, Value(engine, document, "x", property));
        (document, engine) = Load("<style>#x { color-scheme: dark }</style>" + html);
        Assert.Equal(dark, Value(engine, document, "x", property));
    }

    [Fact]
    public void Var_substitution_past_64_KiB_is_invalid()
    {
        // Each level doubles the value: 2^14 copies of "aaaa " pass 64 KiB.
        string levels = string.Join(" ", Enumerable.Range(1, 14).Select(i => $"--v{i}: var(--v{i - 1}) var(--v{i - 1});"));
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>:root {{ --v0: aaaa; {levels} }} #a {{ --ok: var(--v8); --big: var(--v14); color: var(--big, rgb(1, 2, 3)); }}</style><div id=a></div>"
        );
        Assert.Equal("", Value(engine, document, "a", "--big"));
        Assert.Equal(256 * 5 - 1, Value(engine, document, "a", "--ok").Length);
        Assert.Equal("rgb(1, 2, 3)", Value(engine, document, "a", "color"));
        Assert.Contains(
            engine.Issues,
            i => i.Kind == CssIssueKind.InvalidVariable && i.Subject.Contains("64 KiB", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("max(16px, env(safe-area-inset-bottom))", "16px")]
    [InlineData("calc(4px + ENV(safe-area-inset-top, 20px))", "4px")]
    [InlineData("env(titlebar-area-height, 9px)", "9px")]
    [InlineData("env(viewport-segment-width 0 0, var(--gap))", "7px")]
    [InlineData("env(--mine, 3px)", "3px")]
    [InlineData("env(titlebar-area-height)", "0px")]
    [InlineData("env()", "0px")]
    public void An_environment_variable_is_a_length_of_zero_or_its_fallback(string value, string padding)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>#a {{ --gap: 7px; --pad: {value}; padding-top: {value}; padding-left: var(--pad) }}</style><div id=a></div>"
        );
        Assert.Equal(padding, Value(engine, document, "a", "padding-top"));
        Assert.Equal(padding, Value(engine, document, "a", "padding-left"));
    }

    [Fact]
    public void Var_references_nested_over_32_levels_are_invalid()
    {
        string chain = string.Join(" ", Enumerable.Range(1, 40).Select(i => $"--c{i}: var(--c{i - 1});"));
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>#a {{ --c0: 7px; {chain} margin-top: var(--c20); padding-top: var(--c40, 1px); }}</style><div id=a></div>"
        );
        Assert.Equal("7px", Value(engine, document, "a", "margin-top"));
        Assert.Equal("", Value(engine, document, "a", "--c40"));
        Assert.Equal("1px", Value(engine, document, "a", "padding-top"));
    }

    [Theory]
    [InlineData("var(--b) a")]
    [InlineData("f(a var(--b))")]
    [InlineData("var(--none, var(--b) a)")]
    public void Substituted_custom_properties_are_capped_per_element(string value)
    {
        const int big = 60_000;
        string copies = string.Concat(Enumerable.Range(0, 100).Select(i => $"--x{i}: {value};"));
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>#a {{ --b: {new string('b', big)}; {copies} --plain: 1px; margin-top: var(--plain) }}</style><div id=a></div>"
        );
        long total = engine
            .GetComputedStyle(document.GetElementById("a")!)
            .CustomProperties.Where(p => p.Key.StartsWith("--x", StringComparison.Ordinal))
            .Sum(p => (long)p.Value.Length);
        Assert.InRange(total, big, VarResolver.MaxElementLength + VarResolver.MaxLength);
        Assert.Contains(engine.Issues, i => i.Kind == CssIssueKind.InvalidVariable);
    }

    // A rebuilt block is two characters of text and about 96 bytes of objects.
    [Fact]
    public void Rebuilt_blocks_count_for_more_than_their_text()
    {
        string group = new string('[', 60) + "var(--x)" + new string(']', 60);
        string nested = string.Concat(Enumerable.Repeat(group, 400));
        string copies = string.Concat(Enumerable.Range(0, 10).Select(i => $"--a{i}: {nested};"));
        (HtmlDocument document, StyleEngine engine) = Load($"<style>#a {{ --x: 1; {copies} }}</style><div id=a></div>");
        int built = engine
            .GetComputedStyle(document.GetElementById("a")!)
            .CustomProperties.Keys.Count(name => name.StartsWith("--a", StringComparison.Ordinal));
        Assert.InRange(built, 1, 5);
        Assert.Contains(engine.Issues, i => i.Kind == CssIssueKind.InvalidVariable);
    }

    [Fact]
    public void A_property_that_is_one_var_shares_the_value_it_names()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>#a { --b: 1px solid red; --c: var(--b); --d: var(--c) }</style><div id=a></div>"
        );
        IReadOnlyDictionary<string, CustomValue> custom = engine.GetComputedStyle(document.GetElementById("a")!).CustomProperties;
        Assert.Same(custom["--b"].Values, custom["--d"].Values);
        Assert.Equal("1px solid red", Value(engine, document, "a", "--d"));
    }

    [Fact]
    public void Substitution_is_capped_over_a_document_until_its_next_update()
    {
        string copies = string.Concat(Enumerable.Range(0, 16).Select(i => $"--x{i}: var(--b) a;"));
        string elements = string.Concat(Enumerable.Range(0, 100).Select(i => $"<i id=i{i} style='--n: {i}'></i>"));
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>:root {{ --b: {new string('b', 60_000)} }} i {{ {copies} }}</style><div id=d>{elements}</div>"
        );
        long total = document
            .QuerySelectorAll("i")
            .Sum(e =>
                engine
                    .GetComputedStyle(e)
                    .CustomProperties.Where(p => p.Key.StartsWith("--x", StringComparison.Ordinal))
                    .Sum(p => (long)p.Value.Length)
            );
        Assert.InRange(total, 1, VarBudget.MaxLength + VarResolver.MaxElementLength);
        Assert.Equal("", Value(engine, document, "i99", "--x0"));
        document.GetElementById("i99")!.SetAttribute("style", "--n: 1");
        Assert.Equal(60_002, Value(engine, document, "i99", "--x0").Length);
    }

    [Theory]
    [InlineData(4, 15, true)]
    [InlineData(5, 15, false)]
    [InlineData(32, 60, false)]
    public void Var_substitution_nested_past_the_parsers_cap_is_invalid(int links, int nesting, bool valid)
    {
        string open = string.Concat(Enumerable.Repeat("calc(", nesting));
        string close = new(')', nesting);
        // Declared from the outermost in, so the first one resolved recurses through the whole chain.
        string chain = string.Concat(
            Enumerable.Range(1, links - 1).Select(i => $"--c{links - i}: {open}var(--c{links - i - 1}){close};")
        );
        string html =
            $"<style>#a {{ {chain} --c0: 7px; width: {open}var(--c{links - 1}){close}; height: var(--none, {open}var(--c{links - 1}){close}) }}</style><div id=a></div>";
        string[] values = [];
        var thread = new Thread(
            () =>
            {
                (HtmlDocument document, StyleEngine engine) = Load(html);
                values = [Value(engine, document, "a", "width"), Value(engine, document, "a", "height")];
            },
            maxStackSize: 512 * 1024
        );
        thread.Start();
        thread.Join();
        Assert.Equal(valid ? ["7px", "7px"] : ["auto", "auto"], values);
    }

    [Fact]
    public void Cycles_make_every_member_invalid_and_fall_back()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>#a { --x: var(--y, 1px); --y: var(--x, 2px); --z: var(--x, 3px); margin-top: var(--z); }</style><div id=a></div>"
        );
        Assert.Equal("", Value(engine, document, "a", "--x"));
        Assert.Equal("", Value(engine, document, "a", "--y"));
        Assert.Equal("3px", Value(engine, document, "a", "margin-top"));
    }

    [Fact]
    public void An_update_after_mutations_equals_a_fresh_engine()
    {
        const string html = """
            <style>.on { color: rgb(1, 1, 1) } .on + p { margin-top: 3px } p:first-child { padding-top: 2px }
            p:nth-child(even) { padding-left: 4px } p:nth-last-of-type(2)::before { content: "x"; width: 5px }
            [data-k=v] span { font-weight: 700 } div:empty { border-top: 1px solid } #s { font-size: 30px }</style>
            <div id=root><p id=a>a</p><p id=b>b <span id=c>c</span></p><div id=d></div></div>
            """;
        (HtmlDocument document, StyleEngine engine) = Load(html);
        _ = Snapshot(engine, document);

        document.GetElementById("a")!.SetAttribute("class", "on");
        document.GetElementById("b")!.SetAttribute("data-k", "v");
        HtmlElement d = document.GetElementById("d")!;
        d.AppendChild(document.CreateTextNode("x"));
        HtmlElement first = document.CreateElement("p");
        document.GetElementById("root")!.InsertBefore(first, document.GetElementById("a")!);
        document.QuerySelector("style")!.AppendChild(document.CreateTextNode(" p { letter-spacing: 1px }"));
        document.GetElementById("c")!.SetAttribute("id", "s");

        List<string> updated = Snapshot(engine, document);
        HtmlDocument copy = HtmlDocument.Parse(document.ToHtml());
        using var fresh = new StyleEngine(copy);
        Assert.Equal(Snapshot(fresh, copy), updated);
        engine.Dispose();
    }

    [Fact]
    public void A_change_restyles_only_the_subtree_it_reaches()
    {
        string items = string.Concat(Enumerable.Range(0, 50).Select(i => $"<li id=i{i}>x<b>y</b></li>"));
        (HtmlDocument document, StyleEngine engine) = Load($"<style>.hot {{ color: red }}</style><ul>{items}</ul>");
        engine.Update();
        document.GetElementById("i7")!.SetAttribute("class", "hot");
        document.GetElementById("i8")!.SetAttribute("data-note", "unused");
        engine.Update();
        Assert.Equal(2, engine.RestyledCount);
        Assert.Equal("rgb(255, 0, 0)", Value(engine, document, "i7", "color"));
    }

    [Fact]
    public void A_has_rule_restyles_the_elements_whose_answer_turned()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>div:has(.flag) { color: red }</style><div id=a><p id=p></p></div><div id=b></div>"
        );
        Assert.Equal("rgb(0, 0, 0)", Value(engine, document, "a", "color"));
        document.GetElementById("p")!.SetAttribute("class", "flag");
        engine.Update();
        Assert.Equal(2, engine.RestyledCount);
        Assert.Equal("rgb(255, 0, 0)", Value(engine, document, "a", "color"));
    }

    [Fact]
    public void Hover_and_focus_restyle_through_the_context()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>a:hover { color: red } div:focus-within { outline-style: solid } :focus-visible { outline-width: 5px }</style><div id=d><a id=l href=#>x</a><input id=i></div>"
        );
        engine.SetHovered(document.GetElementById("l"));
        engine.SetFocused(document.GetElementById("i"), visible: true);
        Assert.Equal("rgb(255, 0, 0)", Value(engine, document, "l", "color"));
        Assert.Equal("solid", Value(engine, document, "d", "outline-style"));
        Assert.Equal("5px", Value(engine, document, "i", "outline-width"));
        engine.SetHovered(null);
        Assert.Equal("rgb(0, 0, 238)", Value(engine, document, "l", "color"));
    }

    [Theory]
    [InlineData("a:hover { color: red }", 0)]
    [InlineData(".card.x:hover { color: red }", 0)]
    [InlineData("[data-a]:hover, #other:hover { color: red }", 0)]
    [InlineData(".card:active { color: red }", 0)]
    [InlineData(".card:hover { color: red }", 2)]
    [InlineData("b:not(:hover) { color: red }", 1)]
    [InlineData("div.card { &:hover { color: red } }", 2)]
    [InlineData("b:hover { color: red }", 1)]
    public void Only_an_element_whose_state_a_rule_reads_is_restyled(string css, int restyled)
    {
        (HtmlDocument document, StyleEngine engine) = Load($"<style>{css}</style><div class=card id=c><b id=b></b></div>");
        engine.Update();
        engine.SetHovered(document.GetElementById("b"));
        Assert.Equal(restyled > 0, engine.IsDirty);
        engine.Update();
        if (restyled > 0)
            Assert.Equal(restyled, engine.RestyledCount);
    }

    [Theory]
    [InlineData("class", "on b", false)]
    [InlineData("class", "off b a", false)]
    [InlineData("class", "a", true)]
    [InlineData("class", "a b c", true)]
    [InlineData("id", "y", false)]
    [InlineData("id", "s", true)]
    [InlineData("role", "t", false)]
    [InlineData("data-k", "t", true)]
    public void Only_a_change_a_selector_can_tell_restyles(string name, string value, bool isRead)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>.b { color: red } p:not(.c) { margin: 0 } #s { top: 0 } [data-k] { left: 0 }</style><p id=x class='a b'>x</p>"
        );
        engine.Update();
        document.GetElementById("x")!.SetAttribute(name, value);
        Assert.Equal(isRead, engine.IsDirty);
    }

    [Fact]
    public void Equal_siblings_share_one_style()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>li { color: blue } .x { color: red }</style><ul><li id=a>a</li><li id=b>b</li><li id=c class=x>c</li><li id=d style='color: red'>d</li></ul>"
        );
        ComputedStyle a = engine.GetComputedStyle(document.GetElementById("a")!);
        Assert.Same(a, engine.GetComputedStyle(document.GetElementById("b")!));
        Assert.NotSame(a, engine.GetComputedStyle(document.GetElementById("c")!));
        Assert.NotSame(
            engine.GetComputedStyle(document.GetElementById("c")!),
            engine.GetComputedStyle(document.GetElementById("d")!)
        );
    }

    [Fact]
    public void Media_changes_restyle_and_viewport_units_follow()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>#a { width: 10vw } @media (max-width: 600px) { #a { color: red } } @media (prefers-color-scheme: dark) { #a { background-color: black } }</style><div id=a></div>"
        );
        Assert.Equal("128px", Value(engine, document, "a", "width"));
        engine.Media = new CssMedia
        {
            ViewportWidth = 500,
            ViewportHeight = 400,
            ColorScheme = CssColorScheme.Dark,
        };
        Assert.Equal("50px", Value(engine, document, "a", "width"));
        Assert.Equal("rgb(255, 0, 0)", Value(engine, document, "a", "color"));
        Assert.Equal("rgb(0, 0, 0)", Value(engine, document, "a", "background-color"));
    }

    // getComputedStyle in Chrome 150 at --force-device-scale-factor.
    [Theory]
    [InlineData(1.0, "1px 1px 2px 3px 1px")]
    [InlineData(1.1, "0.909091px 0.909091px 1.81818px 2.72727px 0.909091px")]
    [InlineData(1.25, "0.8px 0.8px 2.4px 2.4px 0.8px")]
    [InlineData(1.5, "0.666667px 0.666667px 2.66667px 2.66667px 0.666667px")]
    [InlineData(1.75, "0.571429px 0.571429px 2.28571px 2.85714px 0.571429px")]
    [InlineData(2.0, "1px 0.5px 2.5px 3px 1px")]
    public void Borders_and_outlines_are_whole_device_pixels_wide(double ratio, string expected)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<div id=a style='border:solid;border-width:1px 0.5px 2.7px medium;outline:1px solid'></div>"
        );
        engine.Media = new CssMedia { DevicePixelRatio = ratio };
        string[] widths =
        [
            .. new[]
            {
                "border-top-width",
                "border-right-width",
                "border-bottom-width",
                "border-left-width",
                "outline-width",
            }.Select(property => Value(engine, document, "a", property)),
        ];
        Assert.Equal(expected, string.Join(' ', widths));
    }

    // As above, for -0.3px, -1.5px, 0, 0.3px and 3px.
    [Theory]
    [InlineData(1.0, "-1px -1px 0px 1px 3px")]
    [InlineData(1.25, "-0.8px -0.8px 0px 0.8px 2.4px")]
    [InlineData(1.5, "-0.666667px -1.33333px 0px 0.666667px 2.66667px")]
    public void An_outline_is_whole_device_pixels_away_from_its_box(double ratio, string expected)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            string.Concat(
                new[] { "-0.3px", "-1.5px", "0", "0.3px", "3px" }.Select(
                    (offset, i) => $"<div id=a{i} style='outline-offset:{offset}'></div>"
                )
            ),
            new CssMedia { DevicePixelRatio = ratio }
        );
        Assert.Equal(
            expected,
            string.Join(' ', Enumerable.Range(0, 5).Select(i => Value(engine, document, $"a{i}", "outline-offset")))
        );
    }

    // 20 px at 1.15 multiply to a little less than 23.
    [Fact]
    public void A_border_of_whole_device_pixels_keeps_its_width()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<div id=a style='border:20px solid'></div>",
            new CssMedia { DevicePixelRatio = 1.15 }
        );
        Assert.Equal("20px", Value(engine, document, "a", "border-top-width"));
    }

    // matchMedia in Chrome 150 at --force-device-scale-factor.
    [Theory]
    [InlineData("(resolution)", 1.0, true)]
    [InlineData("(resolution: 1.5dppx)", 1.5, true)]
    [InlineData("(resolution: 1.5dppx)", 1.0, false)]
    [InlineData("(resolution: 120dpi)", 1.25, true)]
    [InlineData("(min-resolution: 1.25dppx)", 1.25, true)]
    [InlineData("(min-resolution: 1.25dppx)", 1.1, false)]
    [InlineData("(min-resolution: 144dpi)", 1.75, true)]
    [InlineData("(max-resolution: 1.5x)", 1.5, true)]
    [InlineData("(max-resolution: 1.5x)", 1.75, false)]
    [InlineData("(resolution >= 56.7dpcm)", 1.5, true)]
    [InlineData("(resolution >= 56.7dpcm)", 1.25, false)]
    [InlineData("(resolution: 56.6dpcm)", 1.5, true)]
    [InlineData("(resolution: 56.5dpcm)", 1.5, false)]
    [InlineData("(min-resolution: 56.8DPCM)", 1.5, true)]
    [InlineData("(min-resolution: 57dpcm)", 1.5, false)]
    [InlineData("(max-resolution: 56.5dpcm)", 1.5, false)]
    [InlineData("(max-resolution: 1.499dppx)", 1.5, false)]
    [InlineData("(min-width: calc(1px * 2))", 1.0, true)]
    [InlineData("(100px < width <= max(10px, 500rem))", 1.0, true)]
    [InlineData("(width >= calc(500rem * 2 + 1px))", 1.0, false)]
    [InlineData("(min-width: calc(1%))", 1.0, false)]
    [InlineData("(1dppx < resolution <= 2dppx)", 2.0, true)]
    [InlineData("(1dppx < resolution <= 2dppx)", 1.0, false)]
    [InlineData("(resolution: 1.65dppx)", 1.1 * 1.5, true)]
    public void The_resolution_feature_reads_the_device_pixel_ratio(string query, double ratio, bool matches)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>@media {query} {{ #a {{ width: 7px }} }}</style><div id=a style='height:1px'></div>",
            new CssMedia { DevicePixelRatio = ratio }
        );
        Assert.Equal(matches ? "7px" : "auto", Value(engine, document, "a", "width"));
    }

    [Fact]
    public void Report_items_name_what_the_page_will_not_show()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            """
            <style>
            a { color: red; flot: left; offset-path: none; touch-action: auto; -moz-transform: none; transform: none; width: -5px }
            @position-try --a { a { color: blue } }
            @media print { a { color: green } }
            @page { margin: 0 }
            p::first-line { color: red }
            p:unknown { color: red }
            @import url(late.css);
            </style>
            <link rel=stylesheet href=x.css><a id=a style="zoom: 2">x</a>
            """
        );
        _ = Value(engine, document, "a", "color");
        string[] items = [.. engine.Issues.Select(i => $"{i.Severity} {i.Kind} {i.Subject}")];
        Assert.Equal(
            [
                "NotShown SheetNotLoaded x.css",
                "NotShown UnknownProperty flot",
                "NotShown UnknownProperty offset-path",
                "Ignored IgnoredProperty touch-action",
                "Ignored VendorPrefixed -moz-transform",
                "NotShown UnsupportedValue width: -5px",
                "NotShown UnsupportedAtRule @position-try",
                "Ignored IgnoredAtRule @media print",
                "Ignored IgnoredAtRule @page",
                "NotShown UnsupportedSelector ::first-line",
                "NotShown UnsupportedSelector p:unknown",
                "Ignored IgnoredAtRule @import",
                "NotShown UnknownProperty zoom",
            ],
            items
        );
        CssIssue flot = engine.Issues.Single(i => i.Subject == "flot");
        Assert.Equal(2, flot.FirstLocation.Line);
    }

    // They stay in the computed style. The other font features would name themselves on nearly every page.
    [Fact]
    public void Capitals_but_small_ones_and_font_widths_are_reported_as_not_shown()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            """
            <style>
            #a { font-variant: small-caps tabular-nums }
            i { font-variant-caps: small-caps }
            em { font-variant-caps: all-small-caps }
            dfn { font-variant: titling-caps }
            b { font: small-caps condensed 20px serif }
            u { font-stretch: condensed }
            s { font: 16px serif; font-variant: normal; font-stretch: 100%; font-variant-caps: inherit }
            q { font-variant-numeric: tabular-nums; font-variant-ligatures: none; font-feature-settings: "tnum" }
            </style>
            <p id=a>x</p>
            """
        );
        Assert.Equal("small-caps", Value(engine, document, "a", "font-variant-caps"));
        string[] items = [.. engine.Issues.Select(i => $"{i.Severity} {i.Kind} {i.Subject} x{i.Count}")];
        Assert.Equal(
            [
                "NotShown UnsupportedValue font-variant-caps: titling-caps x1",
                "NotShown UnsupportedValue font-stretch: condensed x2",
            ],
            items
        );
    }

    [Fact]
    public void Imports_and_links_load_through_the_runtime_loader_with_cycles_refused()
    {
        var files = new Dictionary<string, string>
        {
            ["a.css"] = "@import 'b.css'; #x { color: rgb(1, 1, 1) }",
            ["b.css"] = "@import 'a.css'; @import url(print.css) print; #x { margin-top: 4px }",
            ["print.css"] = "#x { color: red }",
        };
        HtmlDocument document = HtmlDocument.Parse("<link rel=stylesheet href=a.css><div id=x></div>");
        using var engine = new StyleEngine(
            document,
            CssMedia.Default,
            (href, _) => files.TryGetValue(href, out string? text) ? new CssLoadedSheet(text, href) : null,
            observe: true
        );
        Assert.Equal("rgb(1, 1, 1)", Value(engine, document, "x", "color"));
        Assert.Equal("4px", Value(engine, document, "x", "margin-top"));
        Assert.Contains(engine.Issues, i => i.Kind == CssIssueKind.SheetNotLoaded && i.Subject == "a.css");
    }

    [Fact]
    public void Imports_stop_at_a_total_and_parse_a_file_once()
    {
        // Each file imports the next one four times: 4^16 sheets without a total.
        string Import(int i) => string.Concat(Enumerable.Repeat($"@import '{i}.css';", 4));
        int loads = 0;
        HtmlDocument document = HtmlDocument.Parse("<link rel=stylesheet href=0.css><div id=x></div>");
        using var engine = new StyleEngine(
            document,
            CssMedia.Default,
            (href, _) =>
            {
                loads++;
                int i = int.Parse(href.AsSpan(0, href.IndexOf('.')), System.Globalization.CultureInfo.InvariantCulture);
                return new CssLoadedSheet($"{Import(i + 1)} #x {{ margin-top: {i}px }}", href);
            },
            observe: true
        );
        Assert.Equal("0px", Value(engine, document, "x", "margin-top"));
        Assert.InRange(loads, CascadeRuleSet.MaxImports, CascadeRuleSet.MaxImports + 1);
        Assert.Contains(engine.Issues, i => i.Kind == CssIssueKind.SheetNotLoaded);
    }

    [Fact]
    public void Nested_declarations_stop_multiplying_at_a_total()
    {
        string parents = string.Join(",", Enumerable.Repeat("a", 2_000));
        string runs = string.Concat(Enumerable.Repeat("b{}order:1;", 1_000));
        var issues = new CssIssueLog();
        var input = new CssSheetInput(
            StyleSheet.Parse($"{parents} {{ {runs} }} p {{ order: 1 }}"),
            CssOrigin.Author,
            MediaQueryList.All,
            null,
            0,
            0
        );
        CascadeRuleSet rules = CascadeRuleSet.Build([input], CssMedia.Default, null, issues);
        Assert.Equal(CascadeRuleSet.MaxRules, rules.RuleCount);
        Assert.Equal(1, Assert.Single(issues.Items, i => i.Kind == CssIssueKind.SheetLimit).Count);
    }

    [Theory]
    [InlineData("animation: fade var(--speed) forwards", "1")]
    [InlineData("animation: var(--name) 1s; animation-fill-mode: var(--fill)", "1")]
    [InlineData("animation: fade var(--missing) forwards", "0")]
    [InlineData("--speed: 2x; animation: fade var(--speed) forwards", "0")]
    public void An_animation_set_through_var_shows_its_end_state(string declarations, string opacity)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>@keyframes fade { to { opacity: 1 } } :root { --speed: .3s; --name: fade; --fill: both }"
                + $"#a {{ opacity: 0; {declarations} }}</style><div id=a></div>"
        );
        Assert.Equal(opacity, Value(engine, document, "a", "opacity"));
    }

    [Fact]
    public void Focus_moving_between_an_element_and_its_descendant_restyles_both()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>:focus { margin-top: 3px }</style><div id=card tabindex=0><button id=b>x</button></div>"
        );
        HtmlElement card = document.GetElementById("card")!;
        HtmlElement button = document.GetElementById("b")!;
        string[] Margins() => [Value(engine, document, "card", "margin-top"), Value(engine, document, "b", "margin-top")];

        engine.SetFocused(card, visible: true);
        Assert.Equal(["3px", "0px"], Margins());
        engine.SetFocused(button, visible: true);
        Assert.Equal(["0px", "3px"], Margins());
        engine.SetFocused(card, visible: true);
        Assert.Equal(["3px", "0px"], Margins());
    }

    // Chrome 150: a header is centred only under a parent whose text-align is the initial value.
    [Theory]
    [InlineData("", "", "", "center")]
    [InlineData("text-align: left", "", "", "left")]
    [InlineData("text-align: right", "", "", "right")]
    [InlineData("text-align: start", "", "", "center")]
    [InlineData("text-align: left", "text-align: start", "", "center")]
    [InlineData("text-align: left", "", "text-align: revert", "left")]
    [InlineData("text-align: left", "", "text-align: center", "center")]
    public void A_header_cell_is_centred_unless_its_parent_is_aligned(string table, string row, string cell, string expected)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<table style='{table}'><tr style='{row}'><th id=h style='{cell}'>x</table>"
        );
        Assert.Equal(expected, Value(engine, document, "h", "text-align"));
    }

    // The names Chrome 150 aliases; it ignores the -moz-, -ms- and -o- ones.
    [Theory]
    [InlineData("-webkit-background-clip: text", "background-clip", "text")]
    [InlineData("-webkit-user-select: none", "user-select", "none")]
    [InlineData("-webkit-margin-start: 3px", "margin-left", "3px")]
    [InlineData("-webkit-flex: 2", "flex-grow", "2")]
    [InlineData("user-select: none; -webkit-user-select: text", "user-select", "text")]
    [InlineData("-webkit-transition: left 1s", "transition-property", "left")]
    [InlineData("-moz-user-select: none", null, "NotShown UnknownProperty -moz-user-select")]
    [InlineData("-moz-user-select: none; user-select: none", null, "Ignored VendorPrefixed -moz-user-select")]
    [InlineData("-webkit-box-align: center", null, "NotShown UnknownProperty -webkit-box-align")]
    public void Prefixed_properties_apply_as_Chromes_aliases_or_are_reported(string css, string? property, string expected)
    {
        (HtmlDocument document, StyleEngine engine) = Load($"<style>#a {{ {css} }}</style><div id=a></div>");
        if (property is not null)
            Assert.Equal(expected, Value(engine, document, "a", property));
        Assert.Equal(
            property is null ? [expected] : [],
            engine.Issues.Select(i => $"{i.Severity} {i.Kind} {i.Subject}").ToArray()
        );
    }

    [Fact]
    public void Pseudo_elements_inherit_from_their_element()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<style>#a { color: rgb(1, 2, 3); font-size: 10px } #a::before { content: 'x'; font-size: 2em } li::marker { color: red }</style><div id=a></div><ul><li id=l>x</li></ul>"
        );
        ComputedStyle before = engine.GetComputedStyle(document.GetElementById("a")!, "::before");
        Assert.Equal("rgb(1, 2, 3)", before.GetPropertyValue("color"));
        Assert.Equal("20px", before.GetPropertyValue("font-size"));
        Assert.Equal(
            "inline-block",
            engine.GetComputedStyle(document.GetElementById("l")!, "::marker").GetPropertyValue("display")
        );
    }

    // A script writes such an attribute in one step.
    [Fact]
    public void Classes_in_another_order_restyle_nothing_however_many_they_are()
    {
        string[] names = [.. Enumerable.Range(0, 40_000).Select(i => $"c{i}")];
        HtmlDocument document = HtmlDocument.Parse($"<style>.{string.Join(",.", names)} {{ color: red }}</style><i id=x></i>");
        using var engine = new StyleEngine(document);
        HtmlElement x = document.GetElementById("x")!;
        x.SetAttribute("class", string.Join(' ', names));
        engine.Update();
        x.SetAttribute("class", string.Join(' ', names.Reverse()) + " unknown c1");
        Assert.False(engine.IsDirty);
        x.SetAttribute("class", string.Join(' ', names[1..]));
        Assert.True(engine.IsDirty);
    }

    [Fact]
    public void Misuse_throws()
    {
        (HtmlDocument document, StyleEngine engine) = Load("<div id=a></div>");
        HtmlElement detached = document.CreateElement("p");
        Assert.Throws<ArgumentException>(() => engine.GetComputedStyle(detached));
        Assert.Throws<ArgumentException>(() => engine.GetComputedStyle(document.GetElementById("a")!, "::first-line"));
        Assert.Throws<ArgumentNullException>(() => engine.Media = null!);
        Assert.Throws<ArgumentOutOfRangeException>(() => new CssMedia { ViewportWidth = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new CssMedia { DevicePixelRatio = double.NaN });
        engine.Dispose();
        Assert.Null(document.MutationObserver);
        Assert.Throws<ObjectDisposedException>(() => engine.GetComputedStyle(document.GetElementById("a")!));
    }

    [Fact]
    public void Every_user_agent_rule_parses_and_applies()
    {
        StyleSheet sheet = StyleSheet.Parse(UserAgentStyles.Sheet);
        var issues = new CssIssueLog();
        var input = new CssSheetInput(sheet, CssOrigin.Author, MediaQueryList.All, null, 0, 0);
        CascadeRuleSet rules = CascadeRuleSet.Build([input], CssMedia.Default, null, issues);
        Assert.Empty(issues.Items);
        Assert.True(rules.RuleCount > 80, $"{rules.RuleCount} rules");
    }

    // Else a page with an attribute of its own on every element has them all in one bucket.
    [Fact]
    public void Shared_styles_with_other_hints_have_other_hashes()
    {
        (HtmlDocument document, StyleEngine engine) = Load("<p id=x></p>");
        ComputedStyle parent = engine.GetComputedStyle(document.GetElementById("x")!);

        int[] hashes =
        [
            .. Enumerable
                .Range(0, 100)
                .Select(_ =>
                    new StyleEngine.ShareKey(
                        parent,
                        MatchedRules.None,
                        CssPseudoElement.None,
                        null,
                        new DeclarationBlock([])
                    ).GetHashCode()
                ),
        ];

        Assert.InRange(hashes.Distinct().Count(), 90, 100);
    }

    // Chrome's values.
    [Theory]
    [InlineData("<length>", "0", "", "1px")]
    [InlineData("<length>", "4px", "--x:0", "1px")]
    [InlineData("<length-percentage>", "0", "", "1px")]
    [InlineData("*", "0", "", "auto")]
    [InlineData("<number> | <length>", "0", "", "auto")]
    public void The_zero_of_a_registered_length_is_one_in_a_calculation(string syntax, string initial, string style, string width)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>@property --x{{syntax:'{syntax}';inherits:false;initial-value:{initial}}}</style>"
                + $"<p id=a style='{style};width:calc(1px + var(--x))'></p>"
        );
        Assert.Equal(width, Value(engine, document, "a", "width"));
    }

    [Fact]
    public void The_types_of_a_registered_property_count()
    {
        long few = Steps(1);

        Assert.True(Steps(5000) > few + 100 * 4000);

        static long Steps(int types)
        {
            string syntax = string.Join('|', Enumerable.Range(0, types).Select(i => "a" + i));
            string uses = string.Concat(Enumerable.Range(0, 100).Select(i => $"<p style='--x:b{i};color:var(--x)'></p>"));
            (HtmlDocument document, StyleEngine engine) = Load(
                $"<style>@property --x{{syntax:\"{syntax}\";inherits:false;initial-value:a0}}</style>{uses}"
            );
            var counter = new Counter();
            engine.Meter = counter;
            foreach (HtmlElement element in document.DescendantElements())
                engine.GetComputedStyle(element);
            return counter.Steps;
        }
    }
}
