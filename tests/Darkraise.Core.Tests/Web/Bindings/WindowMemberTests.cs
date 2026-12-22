using Darkraise.Tests.Web.Page;
using Darkraise.Web;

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
            "<script>var where = [location.href, location.protocol, location.pathname, String(location), document.URL === location.href];</script>"
        );
        var host = new ManualWebHost();
        (WebPage view, _) = WebPages.Load(host, path);
        using (view)
        {
            string expected = new Uri(path).AbsoluteUri;
            Assert.Equal(
                $"{expected},file:,{new Uri(path).AbsolutePath},{expected},true",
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
