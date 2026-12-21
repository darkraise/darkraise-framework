using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Limits;

// One instruction can do work as large as the data a script built: it counts as steps, so the clock is read in time.
[Trait("Category", "Webview")]
public sealed class WorkTests
{
    [Theory]
    [InlineData("var o = {}; for (let i = 0; i < 5000; i++) o['k' + i] = i;", "for (const k in o) break;")]
    [InlineData(
        "var o = {}; for (let i = 0; i < 5000; i++) o['k' + i] = i; for (let i = 0; i < 5000; i++) delete o['k' + i];",
        "for (const k in o) ;"
    )]
    [InlineData("var a = []; a[1e9] = 1; for (let i = 0; i < 5000; i++) a[i] = i;", "a.length--;")]
    [InlineData("var a = []; for (let i = 0; i < 5000; i++) a[i] = i;", "[...a];")]
    [InlineData("var a = []; for (let i = 0; i < 5000; i++) a[i] = i;", "var [...r] = a;")]
    [InlineData("var o = {}; for (let i = 0; i < 5000; i++) o['k' + i] = i;", "var { ...r } = o;")]
    [InlineData("var p = {}; for (let i = 0; i < 5000; i++) p = { __proto__: p };", "p.missing;")]
    [InlineData("var p = {}; for (let i = 0; i < 5000; i++) p = { __proto__: p };", "'missing' in p;")]
    [InlineData("var p = {}; for (let i = 0; i < 5000; i++) p = { __proto__: p };", "p instanceof Array;")]
    [InlineData("var s = 'ab'; for (let i = 0; i < 20; i++) s += s; var t = 'x' + s, u = 'x' + s; t[0]; u[0];", "t === u;")]
    [InlineData("var s = 'ab'; for (let i = 0; i < 20; i++) s += s; var t = 'x' + s, u = 'x' + s; t[0]; u[0];", "t < u;")]
    [InlineData("var s = '1'; for (let i = 0; i < 20; i++) s += s;", "+s;")]
    [InlineData("var s = '1'; for (let i = 0; i < 20; i++) s += s; var o = {};", "s in o;")]
    [InlineData("var s = 'ab'; for (let i = 0; i < 20; i++) s += s; var o = { [s]: 1 };", "for (const k in o) ;")]
    [InlineData(
        "var s = 'ab'; for (let i = 0; i < 16; i++) s += s; var o = {}; for (let i = 0; i < 20; i++) o[i + s] = i;",
        "({ ...o });"
    )]
    [InlineData(
        "var s = 'ab'; for (let i = 0; i < 15; i++) s += s; var p = {}; for (let i = 0; i < 20; i++) p = { __proto__: p, i };",
        "p[s];"
    )]
    [InlineData(
        "var s = 'ab'; for (let i = 0; i < 15; i++) s += s; var o = {}; for (let i = 0; i < 20; i++) o[i + s] = i;",
        "for (let i = 0; i < 64; i++) { o.x = 1; delete o.x; }"
    )]
    public void Work_over_large_data_reads_the_clock(string setup, string work)
    {
        var now = TimeSpan.Zero;
        bool counting = false;
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                // Once counting, the deadline falls at the tenth reading.
                Clock = () => counting ? now += TimeSpan.FromMilliseconds(100) : now,
                Limits = new ScriptLimits { MaxTaskAllocation = long.MaxValue, MaxLiveBytes = long.MaxValue },
            }
        );
        Assert.Null(engine.Evaluate(setup).Error);
        engine.Evaluate("var n = 0;");
        counting = true;
        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate($"for (;;) {{ n++; {work} }}").Error?.Kind);
        counting = false;
        // Uncounted, 4,096 instructions between readings would let hundreds of rounds through at each.
        Assert.InRange(engine.Evaluate("n").Value.AsNumber(), 1, 20);
    }
}
