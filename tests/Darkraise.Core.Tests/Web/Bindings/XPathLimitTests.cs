using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// XPath over a page's texts: the functions that are our own give what XPath 1.0 says, and work on a long text ends with the
// task's time.
[Trait("Category", "Webview")]
public sealed class XPathLimitTests
{
    [Theory]
    [InlineData("concat('a', 1, true(), //p, 'd')", "a1true one  two d")]
    [InlineData("contains('abc', 'bc')", "true")]
    [InlineData("contains('abc', 'cb')", "false")]
    [InlineData("contains('abc', '')", "true")]
    [InlineData("substring-before('1999/04/01', '/')", "1999")]
    [InlineData("substring-after('1999/04/01', '/')", "04/01")]
    [InlineData("substring-before('abc', 'x')", "")]
    [InlineData("substring-after('abc', '')", "abc")]
    [InlineData("substring('12345', 2, 3)", "234")]
    [InlineData("substring('12345', 2)", "2345")]
    [InlineData("substring('12345', 1.5, 2.6)", "234")]
    [InlineData("substring('12345', 0, 3)", "12")]
    [InlineData("substring('12345', 0 div 0, 3)", "")]
    [InlineData("substring('12345', 1, 0 div 0)", "")]
    [InlineData("substring('12345', -42, 1 div 0)", "12345")]
    [InlineData("substring('12345', -1 div 0, 1 div 0)", "")]
    [InlineData("substring('12345', '2', true())", "2")]
    [InlineData("normalize-space('  a \t\n b  ')", "a b")]
    [InlineData("normalize-space(//p)", "one two")]
    [InlineData("translate('bar', 'abc', 'AB')", "BAr")]
    [InlineData("translate('--aaa--', 'abc-', 'ABC')", "AAA")]
    [InlineData("translate('aa', 'aba', 'xyz')", "xx")]
    [InlineData("count(//p[normalize-space() = 'one two'])", "1")]
    [InlineData("count(//li[contains(., 'x')])", "2")]
    [InlineData("count(//li[contains(., 'x')][2])", "1")]
    [InlineData("count(//li[contains (concat(' ', @class, ' '), ' b ')])", "1")]
    [InlineData("count(//li[position() = string-length(substring-before('ab)c(', ')'))])", "1")]
    [InlineData("count(//li[substring-after(@class, 'a')])", "1")]
    [InlineData("10-string-length(translate('abc', 'b', ''))", "8")]
    [InlineData("\"contains('a', 'b')\"", "contains('a', 'b')")]
    [InlineData("count(//contains | //p)", "2")]
    public void A_function_gives_what_xpath_says(string expression, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<p> one  two </p><ul><li class='a b'>x</li><li class=c>x</li><li>y</li></ul><contains>c</contains>"
        );
        Assert.Equal(expected, page.Eval($"document.evaluate(`{expression}`, document, null, 2).stringValue"));
    }

    [Theory]
    [InlineData("contains('a')")]
    [InlineData("translate('a', 'b')")]
    [InlineData("concat('a')")]
    [InlineData("substring('a', 1, 2, 3)")]
    [InlineData("substring-before()")]
    [InlineData("normalize-space('a', 'b')")]
    [InlineData("contains('a', 'b'")]
    [InlineData("child::contains('a', 'b')")]
    [InlineData("darkraise-texts:other('a')")]
    [InlineData("x:contains('a', 'b')")]
    public void A_wrong_call_is_a_wrong_expression(string expression)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.StartsWith(
            $"SyntaxError: Failed to execute 'createExpression' on 'Document': The string '{expression}' is not",
            page.Throws($"document.createExpression(`{expression}`)")
        );
    }

    // The clock moves by a tenth of the task's time at each reading, so a work that never reads it goes on to its end.
    [Theory]
    [InlineData("translate(//p, //q, '')", "", "")]
    [InlineData("1-string-length(translate(//p, //q, ''))", "", "")]
    [InlineData("count(//b[contains(//p, //q)])", "", "")]
    [InlineData("count(//b[substring-before(//p, //q) = 'x'])", "", "")]
    [InlineData("count(//b[substring-after(//p, //q) = 'x'])", "", "")]
    [InlineData("string-length(NEST)", "normalize-space(", ")")]
    [InlineData("string-length(NEST)", "concat('x', ", ")")]
    [InlineData("string-length(NEST)", "substring(", ", 1)")]
    [InlineData("count(//b[string(//u) = 'x'])", "", "")]
    public void Work_on_a_long_text_ends_with_the_time(string expression, string open, string close)
    {
        const int Depth = 60;
        expression = expression.Replace(
            "NEST",
            string.Concat(Enumerable.Repeat(open, Depth)) + "//p" + string.Concat(Enumerable.Repeat(close, Depth))
        );
        var host = new ManualWebHost();
        using Scripted.Page page = Scripted.OpenHtml(
            $"<!doctype html><script></script><p>{new string('a', 200_000)}</p><q>{new string('a', 100_000)}b</q>"
                + $"{string.Concat(Enumerable.Repeat("<b></b>", 300))}<u>{string.Concat(Enumerable.Repeat("<i></i>", 300))}</u>",
            limits: new WebLimits { LoadingTaskTimeout = TimeSpan.FromSeconds(1) },
            host: host
        );
        host.AdvancePerCheck = TimeSpan.FromMilliseconds(100);
        ScriptResult result = page.View.Dom!.Engine.Evaluate($"document.evaluate(\"{expression}\", document, null, 0)");
        host.AdvancePerCheck = TimeSpan.Zero;
        Assert.Equal(ScriptErrorKind.Timeout, result.Error?.Kind);
        Assert.Null(page.View.Dom.Engine.StoppedBy);
    }

    [Fact]
    public void A_kept_expression_counts_to_the_memory_with_its_resolver()
    {
        using Scripted.Page page = Scripted.Open("");
        ScriptEngine engine = page.View.Dom!.Engine;
        long before = engine.Realm.Heap.LiveBytes();
        page.Eval(
            "kept = Array.from({ length: 10 }, () => document.createExpression('1' + '+1'.repeat(400), { held: 'x'.repeat(50000) + 'y' }))"
        );
        Assert.InRange(engine.Realm.Heap.LiveBytes() - before, 1_500_000, 3_000_000);
    }

    [Fact]
    public void What_an_evaluation_makes_counts_to_the_task()
    {
        using Scripted.Page page = Scripted.Open(
            string.Concat(Enumerable.Repeat("<i></i>", 1000)),
            limits: new() { Scripts = new ScriptLimits { MaxTaskAllocation = 1 << 20 } }
        );
        ScriptResult result = page.View.Dom!.Engine.Evaluate(
            "for (let i = 0; i < 100; i++) document.evaluate('count(//i/preceding-sibling::i[1])', document)"
        );
        Assert.Equal(ScriptErrorKind.Limit, result.Error?.Kind);
    }

    // As pages that look up each of their rows do.
    [Fact]
    public void A_task_has_room_for_many_evaluations()
    {
        using Scripted.Page page = Scripted.Open("<div id=d><b class=a>x</b><b>y</b></div>");
        ScriptResult result = page.View.Dom!.Engine.Evaluate(
            "let n = 0; for (let i = 0; i < 25000; i++) n += document.evaluate(\"//div[@id='d']/b[contains(concat(' ', normalize-space(@class), ' '), ' a ')]\", document).iterateNext().textContent.length; n"
        );
        Assert.Null(result.Error);
        Assert.Equal(25_000, result.Value.AsNumber());
    }

    // Each of its characters is a node of the expression's tree or stands between two.
    [Fact]
    public void An_expression_counts_what_its_tree_takes()
    {
        using Scripted.Page page = Scripted.Open("");
        ScriptResult result = page.View.Dom!.Engine.Evaluate(
            Scripted.Held("for (let i = 0; i < 1500; i++) document.createExpression('concat(a' + ',a'.repeat(1000) + ')')")
        );
        Assert.Equal(ScriptErrorKind.Limit, result.Error?.Kind);
    }

    [Fact]
    public void The_attributes_of_an_element_are_found_at_once()
    {
        using Scripted.Page page = Scripted.Open(
            "<main></main>",
            "m = document.querySelector('main'); for (let i = 0; i < 5000; i++) m.setAttribute('a' + i, i)"
        );
        Assert.Equal("5000", page.Eval("document.evaluate('count(//main/@*[. >= 0])', document).numberValue"));
        Assert.Equal(
            "true",
            page.Eval(
                "(() => { for (let i = 0; i < 5000; i++) if (m.attributes['A' + i].value !== '' + i) return i; return true })()"
            )
        );
    }
}
