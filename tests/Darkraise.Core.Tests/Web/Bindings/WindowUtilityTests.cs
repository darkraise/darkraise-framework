namespace Darkraise.Tests.Web.Bindings;

// The CSS namespace, idle callbacks, crypto.randomUUID and popovers that are not shown, as Chrome 150 has them.
[Trait("Category", "Webview")]
public sealed class WindowUtilityTests
{
    [Theory]
    [InlineData("'0'", "\\30 ")]
    [InlineData("'-'", "\\-")]
    [InlineData("'-1'", "-\\31 ")]
    [InlineData("'a b'", "a\\ b")]
    [InlineData("'é😀'", "é😀")]
    [InlineData("'\\0'", "\uFFFD")]
    [InlineData("'\\x01\\x7f'", "\\1 \\7f ")]
    [InlineData("'-0a'", "-\\30 a")]
    [InlineData("'--x_a1'", "--x_a1")]
    [InlineData("'foo#bar.baz'", "foo\\#bar\\.baz")]
    [InlineData("null", "null")]
    public void Escape_makes_an_identifier(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, page.Eval($"CSS.escape({source})"));
    }

    [Theory]
    [InlineData("'display', 'grid'", true)]
    [InlineData("'display', 'foo'", false)]
    [InlineData("'Display', 'GRID'", true)]
    [InlineData("'color', 'red !important'", false)]
    [InlineData("'--x', 'a'", true)]
    [InlineData("'width', 'calc(1px + 2%)'", true)]
    [InlineData("'foo', 'bar'", false)]
    [InlineData("'width', 'var(--x)'", true)]
    [InlineData("'display', ' grid '", true)]
    [InlineData("'display', 'inherit'", true)]
    [InlineData("'width', ''", false)]
    [InlineData("'aspect-ratio', '1/2'", true)]
    [InlineData("'width', '1px;'", false)]
    [InlineData("'(display:grid)'", true)]
    [InlineData("'display:grid'", true)]
    [InlineData("'(display:foo)'", false)]
    [InlineData("'not (display:foo)'", true)]
    [InlineData("'(display:grid) and (color:red)'", true)]
    [InlineData("'selector(a > b)'", true)]
    [InlineData("'selector(:foo)'", false)]
    [InlineData("'(display:grid) or (x:y)'", true)]
    [InlineData("''", false)]
    [InlineData("'(foo)'", false)]
    [InlineData("'(--a:b)'", true)]
    [InlineData("'(--a:)'", true)]
    [InlineData("'--a', ''", false)]
    [InlineData("'--', '1'", false)]
    [InlineData("'width'", false)]
    [InlineData("'((display:grid))'", true)]
    [InlineData("'(width:1px !important)'", true)]
    [InlineData("'display:grid;'", false)]
    public void Supports_answers_for_a_declaration_or_a_condition(string arguments, bool expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected ? "true" : "false", page.Eval($"CSS.supports({arguments})"));
    }

    [Fact]
    public void Idle_callbacks_run_after_what_is_due_and_after_a_frame()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            var log = [];
            const cancelled = requestIdleCallback(() => log.push('cancelled'));
            cancelIdleCallback(cancelled);
            requestIdleCallback(d => {
                log.push(['a', d.didTimeout, d.timeRemaining(), d].join(' '));
                requestIdleCallback(() => log.push('nested'));
            });
            requestIdleCallback(() => log.push('b'));
            setTimeout(() => log.push('timeout'), 0);
            """
        );
        Assert.Equal("timeout", page.Eval("log.join('; ')"));
        page.Advance(0);
        Assert.Equal("timeout; a false 50 [object IdleDeadline]; b", page.Eval("log.join('; ')"));
        page.Settle();
        Assert.Equal("timeout; a false 50 [object IdleDeadline]; b; nested", page.Eval("log.join('; ')"));
        Assert.Null(page.View.NextWake);
        Assert.Equal(
            "TypeError: Failed to execute 'requestIdleCallback' on 'Window': parameter 1 is not of type 'Function'.",
            page.Throws("requestIdleCallback(1)")
        );
    }

    [Fact]
    public void An_idle_callback_ends_before_the_next_timer_and_runs_late_once_its_timeout_passed()
    {
        using Scripted.Page page = Scripted.Open("");
        page.Eval("(log = [], setTimeout(() => {}, 20), requestIdleCallback(d => log.push(d.timeRemaining())))");
        page.Settle();
        Assert.Equal("20", page.Eval("log"));
        page.Eval("requestIdleCallback(d => log.push(d.didTimeout, d.timeRemaining()), { timeout: 5 })");
        page.Advance(5);
        Assert.Equal("20,true,0", page.Eval("log"));
    }

    [Fact]
    public void A_random_uuid_is_of_version_four_from_the_hosts_bytes()
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal("00010203-0405-4607-8809-0a0b0c0d0e0f", page.Eval("crypto.randomUUID()"));
        Assert.Equal("10111213-1415-4617-9819-1a1b1c1d1e1f", page.Eval("crypto.randomUUID()"));
        Assert.Equal("TypeError: Illegal invocation", page.Throws("crypto.randomUUID.call({})"));
    }

    [Fact]
    public void A_popover_is_hidden_until_the_page_shows_it()
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=a popover>p</div><div id=b popover style='display:block'>p</div><dialog id=c popover>x</dialog>",
            "const show = e => getComputedStyle(e).display;"
        );
        Assert.Equal("none block none", page.Eval("[a, b, c].map(show).join(' ')"));
        Assert.Equal("block", page.Eval("(a.removeAttribute('popover'), show(a))"));
        Assert.Equal(
            "fixed 0px 0px 3px solid 4px auto rgb(255, 255, 255)",
            page.Eval(
                "(s => [s.position, s.top, s.left, s.borderTopWidth, s.borderTopStyle, s.paddingTop, s.overflowX, s.backgroundColor].join(' '))(getComputedStyle(b))"
            )
        );
    }
}
