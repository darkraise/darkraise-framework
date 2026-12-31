using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// AbortController, AbortSignal and a listener's signal, as Chrome 150 has them.
[Trait("Category", "Webview")]
public sealed class AbortSignalTests
{
    private const string Script = "const log = []; const text = () => log.splice(0).join('; ');";

    [Fact]
    public void Aborting_a_controller_tells_its_signal_once()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            Script
                + """
                const c = new AbortController(), s = c.signal;
                log.push([c, s, s.aborted, s.reason, s.onabort, s instanceof EventTarget].map(String).join(' '));
                s.onabort = e => log.push(['on', e.type, e.isTrusted, e.bubbles, e.cancelable, e.target === s].join(' '));
                s.addEventListener('abort', () => log.push('listener'));
                """
        );
        Assert.Equal("[object AbortController] [object AbortSignal] false undefined null true", page.Eval("text()"));
        Assert.Equal("undefined on abort true false false true; listener", page.Eval("c.abort() + ' ' + text()"));
        Assert.Equal(
            "true AbortError 20 signal is aborted without reason",
            page.Eval("(c.abort('again'), [s.aborted, s.reason.name, s.reason.code, s.reason.message].join(' ') + text())")
        );
        Assert.Equal("AbortError: signal is aborted without reason", page.Throws("s.throwIfAborted()"));
        Assert.Equal(
            "5 true null",
            page.Eval(
                "[AbortSignal.abort(5).reason, AbortSignal.abort().aborted, String(AbortSignal.abort(null).reason)].join(' ')"
            )
        );
        Assert.Equal("TypeError: Failed to construct 'AbortSignal': Illegal constructor", page.Throws("new AbortSignal()"));
    }

    [Fact]
    public void A_signal_made_from_others_is_aborted_with_the_first_of_them()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            Script
                + """
                const x = new AbortController(), y = new AbortController();
                const any = AbortSignal.any([x.signal, y.signal]), any2 = AbortSignal.any([any]);
                any2.onabort = () => log.push('any2');
                any.onabort = () => log.push('any ' + any.reason + ' ' + any2.aborted);
                x.signal.onabort = () => log.push('x ' + any.aborted);
                y.abort('Y'); x.abort('X');
                """
        );
        Assert.Equal("any Y true; any2; x true", page.Eval("text()"));
        Assert.Equal("false Y", page.Eval("[AbortSignal.any([]).aborted, AbortSignal.any([y.signal]).reason].join(' ')"));
        Assert.Equal(
            "TypeError: Failed to execute 'any' on 'AbortSignal': Failed to convert value to 'AbortSignal'.",
            page.Throws("AbortSignal.any([1])")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'any' on 'AbortSignal': The provided value cannot be converted to a sequence.",
            page.Throws("AbortSignal.any(1)")
        );
    }

    [Fact]
    public void A_timeout_aborts_its_signal()
    {
        using Scripted.Page page = Scripted.Open("", "const s = AbortSignal.timeout(30);");
        page.Advance(29);
        Assert.Equal("false", page.Eval("s.aborted"));
        page.Advance(1);
        Assert.Equal(
            "true TimeoutError signal timed out 23",
            page.Eval("[s.aborted, s.reason.name, s.reason.message, s.reason.code].join(' ')")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'timeout' on 'AbortSignal': Value is outside the 'unsigned long long' value range.",
            page.Throws("AbortSignal.timeout(-1)")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'timeout' on 'AbortSignal': Value is not of type 'unsigned long long'.",
            page.Throws("AbortSignal.timeout('a')")
        );
    }

    [Fact]
    public void A_listener_goes_with_its_signal()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            Script
                + """
                let n = 0;
                const k = new AbortController(), f = () => n++, fire = () => (document.dispatchEvent(new Event('q')), n);
                document.addEventListener('q', f, { signal: k.signal });
                document.addEventListener('q', f, { signal: k.signal, capture: true });
                const m = new AbortController(), target = new EventTarget();
                target.addEventListener('w', () => { log.push('first'); m.abort(); }, { signal: m.signal });
                target.addEventListener('w', () => log.push('second'), { signal: m.signal });
                target.dispatchEvent(new Event('w'));
                const late = new AbortController();
                late.signal.addEventListener('abort', () => { document.dispatchEvent(new Event('late')); log.push('abort'); });
                document.addEventListener('late', () => log.push('late'), { signal: late.signal });
                late.abort();
                """
        );
        Assert.Equal("2 2", page.Eval("fire() + ' ' + (k.abort(), fire())"));
        Assert.Equal("2", page.Eval("(document.addEventListener('q', f, { signal: k.signal }), fire())"));
        Assert.Equal("first; abort", page.Eval("text()"));
        Assert.Equal(
            "TypeError: Failed to execute 'addEventListener' on 'EventTarget': Failed to read the 'signal' property from 'AddEventListenerOptions': Failed to convert value to 'AbortSignal'.",
            page.Throws("document.addEventListener('q', f, { signal: null })")
        );
    }

    [Fact]
    public void What_a_signals_listeners_hold_counts_as_the_pages()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            const s = new AbortController().signal;
            function fill() {
                for (let i = 0; i < 10; i++) {
                    const big = new Array(1e5).fill(0), target = new EventTarget();
                    target.addEventListener('x', () => big);
                    target.addEventListener('y', () => {}, { signal: s });
                }
            }
            """,
            limits: new WebLimits
            {
                Scripts = new ScriptLimits
                {
                    MaxTaskAllocation = long.MaxValue,
                    MaxLiveBytes = 24 * 1024 * 1024,
                    TaskTimeout = TimeSpan.FromHours(1),
                },
            }
        );
        ScriptError? error = null;
        for (int i = 0; i < 20 && error is null; i++)
            error = page.View.Dom!.Engine.Evaluate("fill()").Error;
        Assert.Equal(ScriptErrorKind.Limit, error?.Kind);
    }
}
