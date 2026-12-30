using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

// The window's members of the DOM surface: identity, viewport, scrolling, media queries, the clock, the address and
// listener registration.
[Trait("Category", "Webview")]
public sealed class WindowMemberTests
{
    [Fact]
    public void The_window_is_the_global_object_with_the_viewport_size()
    {
        using Scripted.Page page = Scripted.Open("", width: 1000, height: 700);
        Assert.Equal(
            "true",
            page.Eval(
                "window === self && window === globalThis && window.window === window && top === window && document.defaultView === window"
            )
        );
        Assert.Equal("1000 700 1 true", page.Eval("[innerWidth, innerHeight, devicePixelRatio, isSecureContext].join(' ')"));
        Assert.Equal("false", page.Eval("Object.getOwnPropertyDescriptor(window, 'document').configurable"));
        Assert.Equal("[object Window]", page.Eval("Object.prototype.toString.call(window)"));
    }

    // Chrome 150's answers for the same page.
    [Theory]
    [InlineData("one === document.getElementById('one')", "true")]
    [InlineData(
        "[typeof one, typeof anc, typeof para, typeof pic, typeof frm].join()",
        "object,undefined,undefined,object,object"
    )]
    [InlineData(
        "['one' in window, window.hasOwnProperty('one'), Object.keys(window).includes('one')].join()",
        "true,false,false"
    )]
    [InlineData("Object.prototype.toString.call(dup) + dup.length", "[object HTMLCollection]2")]
    [InlineData("window['a b'].localName", "i")]
    [InlineData("(one = 5, one + ',' + delete window.one + ',' + one.localName)", "5,true,p")]
    [InlineData("typeof mine + mine", "number3")]
    [InlineData("(frm.remove(), typeof frm)", "undefined")]
    [InlineData(
        "(() => { const e = document.createElement('u'); e.id = 'later'; const before = typeof later; document.body.append(e); return before + later.localName })()",
        "undefinedu"
    )]
    [InlineData("typeof nothing", "undefined")]
    public void The_window_answers_for_elements_by_name(string expression, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<p id=one>1</p><img name=pic><form name=frm></form><a name=anc></a><p name=para></p><i id=dup></i><b id=dup></b><i id='a b'></i><i id=mine></i>",
            "var mine = 3;"
        );
        Assert.Equal(expected, page.Eval(expression));
    }

    [Fact]
    public void Scripts_scroll_the_page_laying_it_out_first()
    {
        using Scripted.Page page = Scripted.Open(
            "<div style='height: 3000px; width: 2000px'></div>",
            "scrollTo(0, 300); var first = scrollY;"
        );
        Assert.Equal("300", page.Eval("first"));
        Assert.Equal("500 0", page.Eval("(scrollTo(0, 500), [scrollY, scrollX].join(' '))"));
        Assert.Equal("600 25", page.Eval("(scrollBy({ top: 100, left: 25 }), [pageYOffset, pageXOffset].join(' '))"));
        Assert.Equal("600 5", page.Eval("(scroll({ left: 5 }), [scrollY, scrollX].join(' '))"));
        Assert.Equal("0", page.Eval("(scrollTo(0, -50), scrollY)"));
        page.Eval("scrollTo(0, 1e9)");
        Assert.Equal(page.View.Layout!.ScrollY.ToString(System.Globalization.CultureInfo.InvariantCulture), page.Eval("scrollY"));
    }

    [Fact]
    public void An_offset_given_as_undefined_stays()
    {
        using Scripted.Page page = Scripted.Open("<div style='height: 3000px; width: 2000px'></div>", "scrollTo(20, 30);");
        Assert.Equal("7 30", page.Eval("(scrollTo({ left: 7, top: undefined }), [scrollX, scrollY].join(' '))"));
        Assert.Equal("7 30", page.Eval("(scrollTo({ left: undefined }), [scrollX, scrollY].join(' '))"));
    }

    [Theory]
    [InlineData("var scrollY = 5; scrollY = 7;", "scrollY", "7")]
    [InlineData("'use strict'; scrollX = 9;", "scrollX", "9")]
    [InlineData("function innerWidth() {} innerHeight = 'h';", "typeof innerWidth + innerHeight", "functionh")]
    [InlineData(
        "devicePixelRatio = 3;",
        "JSON.stringify(Object.getOwnPropertyDescriptor(window, 'devicePixelRatio'))",
        "{\"value\":3,\"writable\":true,\"enumerable\":true,\"configurable\":true}"
    )]
    public void A_scripts_value_takes_the_place_of_a_measure(string script, string expression, string expected)
    {
        using Scripted.Page page = Scripted.Open("", script);
        Assert.Empty(page.ScriptIssues);
        Assert.Equal(expected, page.Eval(expression));
    }

    [Fact]
    public void DOMException_is_a_constructor_of_the_window()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "var e; try { document.body.appendChild(document); } catch (x) { e = x; } var made = new DOMException('m', 'AbortError');"
        );
        Assert.Equal(
            "true true 3 true",
            page.Eval(
                "[e instanceof DOMException, e instanceof Error, e.code, e.code === DOMException.HIERARCHY_REQUEST_ERR].join(' ')"
            )
        );
        Assert.Equal(
            "AbortError: m|20|Error||0|[object DOMException]",
            page.Eval(
                "[made, made.code, new DOMException().name, new DOMException().message, new DOMException('a', 'Zed').code, Object.prototype.toString.call(made)].join('|')"
            )
        );
    }

    [Fact]
    public void Media_queries_match_the_page_media()
    {
        using Scripted.Page page = Scripted.Open("", "var wide = matchMedia('(min-width: 600px)');", width: 800);
        Assert.Equal(
            "true false false true (min-width: 600px)",
            page.Eval(
                "[wide.matches, matchMedia('(min-width: 1000px)').matches, matchMedia('(prefers-color-scheme: dark)').matches, matchMedia('screen and (orientation: landscape)').matches, wide.media].join(' ')"
            )
        );
        Assert.Equal(
            "true undefined undefined null",
            page.Eval(
                "[wide instanceof MediaQueryList && wide instanceof EventTarget, wide.addListener(() => {}), wide.addEventListener('change', () => {}), wide.onchange].map(String).join(' ')"
            )
        );
    }

    [Fact]
    public void Performance_now_reads_the_host_clock_to_a_tenth_of_a_millisecond()
    {
        using Scripted.Page page = Scripted.Open("", "var start = performance.now();");
        Assert.Equal("0", page.Eval("start"));
        page.Host.Advance(TimeSpan.FromMilliseconds(12.375));
        Assert.Equal("12.3 number", page.Eval("[performance.now(), typeof performance.timeOrigin].join(' ')"));
    }

    [Fact]
    public void Location_gives_the_page_address()
    {
        using (Scripted.Page page = Scripted.Open(""))
            Assert.Equal(
                "about:blank about:  null",
                page.Eval("[location.href, location.protocol, location.hash, location.origin].join(' ')")
            );

        using var folder = new TempFolder();
        string path = folder.Write(
            "page.html",
            "<script>var where = [location.href, location.protocol, location.pathname, String(location), document.URL === location.href, (location.hash = 'a', document.URL.slice(-2)), document.documentURI === location.href];</script>"
        );
        var host = new ManualWebHost();
        (WebPage view, _) = WebPages.Load(host, path);
        using (view)
        {
            string expected = WebAddress.OfFile(path);
            Assert.Equal(
                $"{expected},file:,{expected["file://".Length..]},{expected},true,#a,true",
                view.Dom!.Engine.Evaluate("where.join()").Value.ToString()
            );
        }
    }

    [Fact]
    public void Listeners_are_accepted_on_every_target()
    {
        using Scripted.Page page = Scripted.Open(
            "<p>x</p>",
            """
            function f() {}
            addEventListener('load', f);
            window.addEventListener('resize', f, { passive: true });
            document.addEventListener('DOMContentLoaded', f, true);
            document.querySelector('p').addEventListener('click', f);
            document.querySelector('p').removeEventListener('click', f);
            addEventListener('keydown', null);
            """
        );
        Assert.Empty(page.ScriptIssues);
        Assert.Equal(
            "TypeError: Failed to execute 'addEventListener' on 'EventTarget': 2 arguments required, but only 1 present.",
            page.Throws("addEventListener('x')")
        );
    }
}
