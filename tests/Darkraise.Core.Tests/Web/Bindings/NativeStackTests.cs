using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// The page cannot end the host's process: what a member starts (a parse, a restyle, a layout) has the native stack it
// needs, or the script gets a RangeError. On the smallest stack a host's thread has.
[Trait("Category", "Webview")]
public sealed class NativeStackTests
{
    private const int StackSize = 1536 * 1024;

    private const string Boxes =
        "var h = document.getElementById('h'), leaf = h; for (let i = 0; i < 240; i++) { const e = document.createElement('div');"
        + " e.style.display = i % 2 ? 'inline-flex' : 'inline-grid'; leaf.append(e); leaf = e; } leaf.textContent = 'x';";

    // Each makes the work of a depth of calls, new every time.
    [Theory]
    [InlineData("h.setAttribute('onclick', '('.repeat(120) + n + ')'.repeat(120)); return () => h.onclick;")]
    [InlineData("return () => new RegExp('(?:a|'.repeat(200) + n + ')*'.repeat(200));")]
    [InlineData("h.style.height = n + 'px'; return () => h.getBoundingClientRect();")]
    [InlineData("h.style.width = 'calc('.repeat(60) + n + 'px' + ')'.repeat(60); return () => getComputedStyle(h).width;")]
    [InlineData("return () => h.insertAdjacentHTML('beforeend', '<div>'.repeat(200) + n);")]
    public void Work_started_deep_in_calls_ends_in_a_range_error_at_most(string work)
    {
        string result = OnHostStack(() =>
        {
            using Scripted.Page page = Scripted.Open("<div id=h></div>", Boxes);
            page.Eval(
                $$"""
                (() => {
                  globalThis.seen = [];
                  const make = n => { {{work}} };
                  const nest = (levels, f) => levels ? [1].forEach(() => nest(levels - 1, f)) : f();
                  for (const [levels, chain] of [[0, 0], [30, 0], [50, 0], [30, 200], [0, 800], [0, 1000], [0, 1200], [0, 1400]]) {
                    let f = make(levels * 10000 + chain);
                    for (let i = 0; i < chain; i++) f = [].forEach.bind([1], f);
                    try { nest(levels, f); seen.push("ran"); } catch (e) { seen.push(e.name + ": " + e.message); }
                  }
                })()
                """
            );
            page.Advance(10);
            return page.Eval("[seen[0], ...new Set(seen)].filter(s => !s.startsWith('SyntaxError')).join('|')");
        });
        Assert.Equal("ran|ran|RangeError: Maximum call stack size exceeded", result);
    }

    // A script can nest elements deeper than the parser does; what is deeper than layout goes has no part in a selection.
    [Fact]
    public void Selected_text_is_read_only_as_deep_as_layout_goes()
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=h></div><p>shown</p>",
            """
            let at = document.getElementById("h");
            for (let i = 0; i < 400; i++) at = at.appendChild(document.createElement("i"));
            at.textContent = "deep";
            """
        );
        page.View.DispatchKey(new("a", WebModifiers.Control));
        page.Advance(10);
        Assert.Equal("shown", page.View.SelectedText);
    }

    private static T OnHostStack<T>(Func<T> run)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = run();
                }
                catch (Exception e)
                {
                    failure = e;
                }
            },
            StackSize
        );
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException("The page failed on the host's stack.", failure);
        return result;
    }
}
