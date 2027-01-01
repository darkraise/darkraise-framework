namespace Darkraise.Tests.Web.Bindings;

// CSSOM's sheets and rules, with Chrome's answers.
[Trait("Category", "Webview")]
public class StyleSheetTests
{
    private const string Body = """
        <style id=main media="(min-width: 1px)">@layer base, top; .a { color: red } @foo {} .bad:::x {} .b, #c > d { margin: 1px 2px 3px 4px }
        @media  screen and (min-width:100px) { .m { color: blue } .n {} } @keyframes k { from { opacity: 0 } 50.5% { opacity: .5 } to { opacity: 1 } }
        @font-face { font-family: Foo; src: url(a.woff2) format("woff2") } @supports (display:grid) { .s { top: 0 } } @layer base { .l { top: 0 } }
        .nest { color: red; &:hover { color: blue } .in { top: 0 } }</style><p id=t>text</p>
        """;

    private const string Script = """
        const sheet = document.getElementById('main').sheet, rules = sheet.cssRules, t = document.getElementById('t');
        const colour = () => getComputedStyle(t).color;
        const failure = f => { try { f(); return 'none'; } catch (e) { return e.name + ': ' + e.message; } };
        """;

    private static string Eval(string source)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        return page.Do(source);
    }

    [Theory]
    [InlineData("rules.length", "9")]
    [InlineData("rules[0].cssText", "@layer base, top;")]
    [InlineData("rules[1].cssText", ".a { color: red; }")]
    [InlineData("rules[2].cssText", ".b, #c > d { margin: 1px 2px 3px 4px; }")]
    [InlineData("rules[3].cssText", "@media screen and (min-width: 100px) {\n  .m { color: blue; }\n  .n { }\n}")]
    [InlineData(
        "rules[4].cssText",
        "@keyframes k { \n  0% { opacity: 0; }\n  50.5% { opacity: 0.5; }\n  100% { opacity: 1; }\n}"
    )]
    [InlineData("rules[5].cssText", "@font-face { font-family: Foo; src: url(\"a.woff2\") format(\"woff2\"); }")]
    [InlineData("rules[7].cssText", "@layer base {\n  .l { top: 0px; }\n}")]
    [InlineData("rules[8].cssText", ".nest {\n  color: red;\n  &:hover { color: blue; }\n  & .in { top: 0px; }\n}")]
    [InlineData("[...rules].map(r => r.type).join()", "0,1,1,4,7,5,12,0,1")]
    [InlineData("rules[1] === sheet.cssRules.item(1) && rules[1].parentStyleSheet === sheet", "true")]
    [InlineData("rules[3].cssRules[0].parentRule === rules[3]", "true")]
    [InlineData(
        "rules[3].conditionText + '|' + rules[3].media.mediaText",
        "screen and (min-width: 100px)|screen and (min-width: 100px)"
    )]
    [InlineData("rules[1].selectorText + rules[1].style.length + rules[1].style[0]", ".a1color")]
    [InlineData("rules[4].name + rules[4].findRule('to').keyText", "k100%")]
    [InlineData(
        "[sheet, sheet.type, sheet.href, sheet.ownerNode.id, sheet.media.mediaText].join()",
        "[object CSSStyleSheet],text/css,,main,(min-width: 1px)"
    )]
    [InlineData("document.styleSheets.length + ',' + (document.styleSheets[0] === sheet)", "1,true")]
    [InlineData(
        "rules[3] instanceof CSSConditionRule && rules[3] instanceof CSSGroupingRule && rules[3] instanceof CSSRule",
        "true"
    )]
    public void Rules_say_what_they_hold(string source, string expected) => Assert.Equal(expected, Eval(source));

    private const string Insert = "Failed to execute 'insertRule' on 'CSSStyleSheet': ";

    [Theory]
    [InlineData(
        "sheet.insertRule('#t {', 99)",
        "IndexSizeError: " + Insert + "The index provided (99) is larger than the maximum index (9)."
    )]
    [InlineData("sheet.insertRule('nonsense')", "SyntaxError: " + Insert + "Failed to parse the rule 'nonsense'.")]
    [InlineData("sheet.insertRule('.a{} .b{}')", "SyntaxError: " + Insert + "Failed to parse the rule '.a{} .b{}'.")]
    [InlineData("sheet.insertRule('@import \"x.css\"', 5)", "HierarchyRequestError: " + Insert + "Failed to insert the rule.")]
    [InlineData(
        "document.adoptedStyleSheets = [sheet]",
        "NotAllowedError: Failed to set the 'adoptedStyleSheets' property on 'Document': Can't adopt non-constructed stylesheets."
    )]
    [InlineData(
        "sheet.replaceSync('')",
        "NotAllowedError: Failed to execute 'replaceSync' on 'CSSStyleSheet': Can't call replaceSync on non-constructed CSSStyleSheets."
    )]
    [InlineData(
        "new CSSStyleSheet(4)",
        "TypeError: Failed to construct 'CSSStyleSheet': The provided value is not of type 'CSSStyleSheetInit'."
    )]
    [InlineData(
        "document.implementation.createHTMLDocument('').adoptedStyleSheets = [new CSSStyleSheet()]",
        "NotAllowedError: Failed to set the 'adoptedStyleSheets' property on 'Document': Sharing constructed stylesheets in multiple documents is not allowed"
    )]
    public void What_a_sheet_does_not_take(string source, string expected) =>
        Assert.Equal(expected, Eval($"failure(() => {source})"));

    // Each step is asked for its style before the next one.
    [Fact]
    public void The_page_follows_its_rules()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal("rgb(0, 0, 0)", page.Do("colour()"));
        Assert.Equal("9 rgb(1, 1, 1)", page.Do("sheet.insertRule('#t{color:rgb(1,1,1)}', rules.length) + ' ' + colour()"));
        Assert.Equal("0 rgb(1, 1, 1)", page.Do("sheet.insertRule('#t{color:rgb(2,2,2)}') + ' ' + colour()"));
        Assert.Equal("rgb(3, 3, 3)", page.Do("rules[10].style.color = 'rgb(3,3,3)'; colour()"));
        Assert.Equal("#t { color: rgb(3, 3, 3); }", page.Do("rules[10].cssText"));
        Assert.Equal("rgb(2, 2, 2)", page.Do("rules[10].selectorText = '.never'; colour()"));
        Assert.Equal("rgb(0, 0, 0)", page.Do("sheet.deleteRule(0); colour()"));
        Assert.Equal("rgb(4, 4, 4)", page.Do("rules[3].insertRule('#t{color:rgb(4,4,4)}'); colour()"));
        Assert.Equal("rgb(0, 0, 0)", page.Do("sheet.disabled = true; colour()"));
        Assert.Equal("rgb(4, 4, 4)", page.Do("sheet.disabled = false; colour()"));
        Assert.Equal("rgb(0, 0, 0)", page.Do("rules[3].media.mediaText = 'print'; colour()"));
    }

    [Fact]
    public void A_new_text_of_the_element_is_a_new_sheet()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Do("sheet.insertRule('#t{color:rgb(1,1,1)}', 0); colour()");
        Assert.Equal(
            "true,1,rgb(5, 5, 5)",
            page.Do(
                "main.textContent = '#t{color:rgb(5,5,5)}'; [main.sheet !== sheet, main.sheet.cssRules.length, colour()].join()"
            )
        );
        Assert.Equal("null", page.Do("var gone = main; gone.remove(); String(gone.sheet)"));
    }

    [Fact]
    public void A_constructed_sheet_counts_where_it_is_adopted()
    {
        using Scripted.Page page = Scripted.Open(
            Body + "<div id=h></div>",
            Script
                + "const made = new CSSStyleSheet(); made.replaceSync('p{color:rgb(6,6,6)} @import \"x\";'); const r = h.attachShadow({mode:'open'}); r.innerHTML = '<p>x</p>';"
        );
        Assert.Equal("1 rgb(0, 0, 0)", page.Do("made.cssRules.length + ' ' + colour()"));
        Assert.Equal(
            "rgb(6, 6, 6) rgb(0, 0, 0)",
            page.Do("r.adoptedStyleSheets = [made]; getComputedStyle(r.firstChild).color + ' ' + colour()")
        );
        Assert.Equal("rgb(6, 6, 6)", page.Do("document.adoptedStyleSheets.push(made); colour()"));
        Assert.Equal("rgb(7, 7, 7)", page.Do("made.insertRule('p{color:rgb(7,7,7)}', 1); colour()"));
        Assert.Equal("rgb(0, 0, 0)", page.Do("document.adoptedStyleSheets = []; colour()"));
        Assert.Equal("rgb(7, 7, 7)", page.Do("getComputedStyle(r.firstChild).color"));
    }

    // styled-components and emotion write their rules one by one, each with a style read between: every rule alone is read.
    [Fact]
    public void Thousands_of_rules_are_put_in_one_by_one()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(
            "4009 rgb(9, 9, 9)",
            page.Do(
                "for (let i = 0; i < 4000; i++) { sheet.insertRule(`.c${i}{color:rgb(9,9,9)}`, rules.length); if (i % 100 == 0) colour(); } t.className = 'c3999'; rules.length + ' ' + colour()"
            )
        );
    }

    [Theory]
    [InlineData("", "p { width: 5px; }")]
    [InlineData("<!DOCTYPE html>", "p { }")]
    public void A_rule_is_written_as_the_mode_of_its_document_reads_it(string doctype, string expected)
    {
        using Scripted.Page page = Scripted.OpenHtml(doctype + "<style>p { width: 5 }</style><p><script></script>");
        Assert.Equal(expected, page.Do("document.styleSheets[0].cssRules[0].cssText"));
    }

    // A sheet that is read nests 64 blocks at most, and whatever walks the rules goes down with them.
    [Theory]
    [InlineData("rules[1]", "@media all {}")]
    [InlineData("rules[3]", "@media all {}")]
    [InlineData("rules[3]", "@media all { @supports (top:0) { a {} } }")]
    public void Rules_put_into_each_other_nest_no_deeper_than_a_sheet_that_is_read(string start, string rule)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(
            "true HierarchyRequestError: Failed to execute 'insertRule' on 'CSSGroupingRule': Failed to insert the rule.",
            page.Do(
                $"var at = {start}, deep = 0, last = 'none'; while (deep < 5000 && last === 'none') {{ last = failure(() => {{ at.insertRule('{rule}', 0); at = at.cssRules[0]; deep++; }}); }}"
                    + "sheet.cssRules[1].cssText; colour(); (deep > 50 && deep < 64) + ' ' + last"
            )
        );
    }

    [Fact]
    public void The_length_of_adopted_sheets_is_no_work()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(
            "rgb(3, 3, 3)",
            page.Do(
                "const own = new CSSStyleSheet(); own.replaceSync('p{color:rgb(3,3,3)!important}'); document.adoptedStyleSheets.push(own); document.adoptedStyleSheets.length = 4294967295; colour()"
            )
        );
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 5);
    }

    [Theory]
    [InlineData("k.appendRule('50% { --a: ' + 'x'.repeat(100000) + i + ' }')")]
    [InlineData("m[i].media.mediaText = 'x'.repeat(100000) + i")]
    [InlineData("m[i].insertRule('a { --a: ' + 'x'.repeat(100000) + i + ' }')")]
    public void What_a_script_puts_into_rules_counts_as_memory(string source)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Do(
            "var k = rules[4]; for (let i = 0; i < 20; i++) sheet.insertRule('@media all {}', rules.length); var m = [...rules].slice(-20); 0"
        );
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Do($"for (let i = 0; i < 20; i++) {{ {source}; }} 0");
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, 20 * 200_000, long.MaxValue);
    }

    [Fact]
    public void A_medium_that_is_set_again_and_again_counts_once()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Do("rules[3].media.mediaText = 'x'.repeat(10000); 0");
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Do("for (let i = 0; i < 50; i++) rules[3].media.mediaText = i % 2 ? 'x'.repeat(10000) : 'all'; 0");
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, -1_000_000, 100_000);
    }

    private static string EvalWith(string script, string source)
    {
        using Scripted.Page page = Scripted.Open(Body, Script + script);
        return page.Do(source);
    }

    private const string Groups =
        "const at = (type, name) => Object.getOwnPropertyDescriptor(type.prototype, name); const call = (type, name, self, ...rest) => failure(() => type.prototype[name].call(self, ...rest)).split(':')[0];";

    // appendRule puts a rule into another one as insertRule does.
    [Fact]
    public void Rules_appended_to_each_other_nest_no_deeper_either()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(
            "true HierarchyRequestError",
            page.Do(
                "var into = rules[3], levels = 0; while (levels < 5000 && failure(() => into.insertRule('@media all {}', 0)) === 'none') { into = into.cssRules[0]; levels++; }"
                    + "into.parentRule.deleteRule(0); into = [...document.querySelectorAll('style')][0].sheet.cssRules[3]; while (into.cssRules.length && into.cssRules[0].media) into = into.cssRules[0];"
                    + "into.insertRule('@keyframes deep {}', 0); const deep = into.cssRules[0], said = failure(() => deep.appendRule('50% { a { b { c { top: 0 } } } }')); sheet.cssRules[3].cssText; (levels > 50) + ' ' + said.split(':')[0]"
            )
        );
    }

    [Theory]
    [InlineData("call(CSSKeyframesRule, 'appendRule', rules[3], 'a {}')")]
    [InlineData("call(CSSKeyframesRule, 'findRule', rules[1], 'a')")]
    [InlineData("call(CSSKeyframesRule, 'deleteRule', rules[1], 'a')")]
    [InlineData("call(CSSGroupingRule, 'insertRule', rules[4], 'a {}')")]
    [InlineData("call(CSSGroupingRule, 'insertRule', rules[5], 'a {}')")]
    [InlineData("call(CSSGroupingRule, 'deleteRule', rules[5], 0)")]
    [InlineData("failure(() => at(CSSLayerBlockRule, 'name').get.call(rules[1])).split(':')[0]")]
    [InlineData("failure(() => at(CSSStyleRule, 'selectorText').get.call(rules[3])).split(':')[0]")]
    [InlineData("failure(() => at(CSSStyleRule, 'selectorText').set.call(rules[3], 'a')).split(':')[0]")]
    [InlineData("failure(() => at(CSSMediaRule, 'media').get.call(rules[1])).split(':')[0]")]
    public void Members_of_a_rule_refuse_another_kind(string source) => Assert.Equal("TypeError", EvalWith(Groups, source));

    [Fact]
    public void Styles_and_media_of_a_rule_can_be_set_behind_members_of_the_same_name()
    {
        Assert.Equal(
            "none none .a { top: 0px; }",
            EvalWith(
                Groups,
                "Object.defineProperty(rules[1], 'style', { value: 1 }), Object.defineProperty(rules[3], 'media', { value: 1 }), [failure(() => at(CSSStyleRule, 'style').set.call(rules[1], 'top: 0')), failure(() => at(CSSMediaRule, 'media').set.call(rules[3], 'print')), rules[1].cssText].join(' ')"
            )
        );
    }

    // What is said without its blanks and comments takes off no more than what it says.
    [Theory]
    [InlineData(
        "own.insertRule('@media all { .b { --b: ' + big + ' } .a {} }'); var inner = own.cssRules[0].cssRules[1]",
        "inner.selectorText = '.a' + ' '.repeat(1000) + i; inner.selectorText = '.a'"
    )]
    [InlineData(
        "own.insertRule('@media all { .b { --b: ' + big + ' } }'); var inner = own.cssRules[0]",
        "inner.media.mediaText = 'all' + ' '.repeat(1000); inner.media.mediaText = 'print'"
    )]
    [InlineData(
        "own.insertRule('@media all { .b { --b: ' + big + ' } }'); var inner = own.cssRules[0]",
        "inner.insertRule('c { --c: ' + 'y'.repeat(1000) + ' }'); inner.deleteRule(0)"
    )]
    public void Changes_that_leave_a_rule_as_it_was_leave_its_memory(string start, string source)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Do($"var own = new CSSStyleSheet(), big = 'x'.repeat(1000000); {start}; big = 0; 0");
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Do($"for (let i = 0; i < 300; i++) {{ {source}; }} 0");
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, -100_000, 100_000);
    }

    // Each keeps 20 texts of 100,000 characters that nothing else holds.
    [Theory]
    [InlineData(
        "sheet.insertRule('@keyframes d {}', 0); const rule = sheet.cssRules[0]; sheet.deleteRule(0); rule.appendRule('50% { --a: ' + text + ' }'); kept.push(rule)"
    )]
    [InlineData(
        "sheet.insertRule('@media all { a { --a: ' + text + ' } }', 0); kept.push(sheet.cssRules[0].cssRules[0]); sheet.deleteRule(0)"
    )]
    [InlineData(
        "sheet.insertRule('a {}', 0); const rule = sheet.cssRules[0]; sheet.deleteRule(0); rule.style.cssText = '--a: ' + text; kept.push(rule)"
    )]
    [InlineData(
        "const s = document.createElement('style'); s.textContent = 'a { --a: ' + text + ' }'; document.head.append(s); kept.push(s.sheet.cssRules[0]); s.textContent = ''; s.remove()"
    )]
    [InlineData("const s = new CSSStyleSheet({ media: text }); kept.push(s)")]
    [InlineData("const s = new CSSStyleSheet(); s.media.mediaText = text; kept.push(s)")]
    [InlineData("const s = new CSSStyleSheet(); s.media.appendMedium(text); s.media.length; kept.push(s)")]
    public void Rules_and_media_that_only_a_script_holds_count_as_memory(string source)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Do("var kept = []; 0");
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Do($"for (let i = 0; i < 20; i++) {{ const text = 'x'.repeat(100000) + i; {source}; }} 0");
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, 20 * 200_000, long.MaxValue);
    }

    [Fact]
    public void Rules_a_script_forgets_are_forgotten()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Do(
            "for (let i = 0; i < 50; i++) { sheet.insertRule('@media all { a { --a: ' + 'x'.repeat(10000) + i + ' } }', 0); sheet.cssRules[0].cssRules[0].style.top = '1px'; sheet.deleteRule(0); } 0"
        );
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, -100_000, 100_000);
    }

    // The declarations that a group in a style rule begins with become a rule of their own once the group changes.
    // The style of a rule holds its text, and that of each declaration, while the rule is there.
    [Theory]
    [InlineData("", 1)]
    [InlineData("media.insertRule('a {}', 0); media.media.mediaText = 'print'", 1)]
    [InlineData("media.insertRule('a {}', 1); media.media.mediaText = 'print'; media.cssRules[0].style.top = '1px'", 2)]
    [InlineData("media.insertRule('a {}', 1); media.media.mediaText = 'print'; media.deleteRule(0)", 0)]
    [InlineData("media.media.mediaText = 'print'; media.deleteRule(0)", 0)]
    [InlineData("media.cssRules[0].style.cssText = 'top: 0'", 0)]
    public void The_declarations_a_group_begins_with_count_while_they_are_there(string change, int copies)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Do(
            $"for (let i = 0; i < 20; i++) {{ sheet.insertRule('a {{ @media all {{ --a: ' + 'x'.repeat(100000) + i + ' }} }}', 0); const media = sheet.cssRules[0].cssRules[0]; {change}; }} 0"
        );
        long held = page.View.Dom!.Realm.Heap.LiveBytes() - before;
        Assert.InRange(held, copies * 20 * 400_000L, copies * 20 * 400_000L + 200_000);
        page.Do("while (sheet.cssRules.length > 9) sheet.deleteRule(0); 0");
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, -1_000, 1_000);
    }

    private const string OpenGroup =
        "sheet.insertRule('p { @media all { color: rgb(1, 1, 1) } }', rules.length); var group = rules[rules.length - 1].cssRules[0], first = group.cssRules[0];";

    [Theory]
    [InlineData("group.cssRules[0] === first", "true")]
    [InlineData("(first.style.color = 'rgb(2, 2, 2)', colour())", "rgb(2, 2, 2)")]
    [InlineData("(group.deleteRule(0), first.parentRule)", "null")]
    public void The_declarations_a_group_begins_with_stay_one_rule(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Do($"{OpenGroup} group.media.mediaText = 'screen'; group.media.mediaText = 'all'; 0");
        Assert.Equal(expected, page.Do(source));
    }

    [Fact]
    public void Rules_kept_from_before_a_change_take_nothing_off_the_memory()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Do(
            "sheet.insertRule('a { @media all { --a: ' + 'x'.repeat(100000) + ' } }', 0); var held = sheet.cssRules[0].cssRules[0], old = new Set(); 0"
        );
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Do(
            "for (let i = 0; i < 20; i++) { old.add(held.cssRules[0]); held.media.mediaText = i % 2 ? 'all' : 'print'; } for (const rule of old) rule.style.cssText = ''; 0"
        );
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, -450_000, 100_000);
        Assert.Equal("1", page.Do("old.size"));
    }
}
