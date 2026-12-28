using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Limits;

// One instruction can do work as large as the data a script built: it counts as steps, so the clock is read in time.
[Trait("Category", "Webview")]
public sealed class WorkTests
{
    private const string LongText = "var s = 'ab'; for (let i = 0; i < 20; i++) s += s; s[0];";
    private const string Elements = "var a = []; for (let i = 0; i < 5000; i++) a[i] = i; var count = (...r) => r.length;";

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
    [InlineData(Elements, "a.slice();")]
    [InlineData(Elements, "a.concat(a);")]
    [InlineData(Elements, "a.indexOf(-1);")]
    [InlineData(Elements, "a.lastIndexOf(-1);")]
    [InlineData(Elements, "a.includes(-1);")]
    [InlineData(Elements, "a.fill(0);")]
    [InlineData(Elements, "a.reverse();")]
    [InlineData(Elements, "a.copyWithin(1, 0);")]
    [InlineData(Elements, "Array.prototype.splice.call({ length: 5000 }, 0, 4000);")]
    [InlineData(Elements, "a.sort();")]
    [InlineData(Elements, "a.toSorted();")]
    [InlineData(Elements, "a.toReversed();")]
    [InlineData(Elements, "a.toSpliced(1, 1);")]
    [InlineData(Elements, "a.with(0, 1);")]
    [InlineData(Elements, "a.flat();")]
    [InlineData(Elements, "a.join();")]
    [InlineData(Elements, "a.map(Object);")]
    [InlineData(Elements, "a.reduce(Object);")]
    [InlineData(Elements, "Array.from(a);")]
    [InlineData(Elements, "Array.from({ length: 5000 });")]
    [InlineData(Elements, "count.apply(null, a);")]
    [InlineData(Elements, "Object.keys(a);")]
    [InlineData(Elements, "Object.entries(a);")]
    [InlineData(Elements, "Object.assign({}, a);")]
    [InlineData(Elements, "Object.getOwnPropertyDescriptors(a);")]
    [InlineData(Elements, "Object.groupBy(a, Object);")]
    [InlineData("var a = new Array(1e9);", "a.forEach(Object);")]
    [InlineData("var a = { length: 2 ** 53 - 1 };", "Array.prototype.pop.call(a); Array.prototype.indexOf.call(a, 1);")]
    [InlineData("var a = Array.from({ length: 50000 }, () => 1);", "a.unshift(a.shift());")]
    [InlineData("var o = {}; for (let i = 0; i < 5000; i++) o['k' + i] = i; Object.freeze(o);", "Object.isFrozen(o);")]
    [InlineData("var o = {}; for (let i = 0; i < 5000; i++) o['k' + i] = i;", "Object.seal(o);")]
    [InlineData(
        "var a = Object.freeze([1]), p = {}; for (let i = 0; i < 5000; i++) p = { __proto__: p };",
        "a.isPrototypeOf(p);"
    )]
    [InlineData(LongText, "s.indexOf('x');")]
    [InlineData("var t = '$&'; for (let i = 0; i < 15; i++) t += t; t[0]; var s = 'ab'.repeat(1000);", "s.replaceAll('', t);")]
    [InlineData(LongText, "s.indexOf(s.slice(0, 1 << 19) + 'x');")]
    [InlineData(LongText, "s.lastIndexOf('x' + s.slice(0, 1 << 19));")]
    [InlineData(LongText, "s.includes('ab'.repeat(15) + 'x');")]
    [InlineData(LongText, "s.split('ab'.repeat(15) + 'x');")]
    [InlineData("var s = 'a'; for (let i = 0; i < 20; i++) s += s;", "s.indexOf(s.slice(0, 1 << 19) + 'b');")]
    [InlineData("var s = 'a'; for (let i = 0; i < 20; i++) s += s;", "s.lastIndexOf('b' + s.slice(0, 1 << 19));")]
    [InlineData("var m = '\\u0301\\u0316'; for (let i = 0; i < 18; i++) m += m; var s = 'a' + m; s[0];", "s.normalize();")]
    [InlineData(LongText, "s.lastIndexOf('x');")]
    [InlineData(LongText, "s.split('a');")]
    [InlineData(LongText, "s.toUpperCase();")]
    [InlineData(LongText, "s.trim();")]
    [InlineData(LongText, "s.replaceAll('a', 'b');")]
    [InlineData(LongText, "s.localeCompare(s + 'x');")]
    [InlineData(LongText, "s.normalize('NFD');")]
    [InlineData(LongText, "s.padEnd(s.length * 2);")]
    [InlineData(LongText, "s.repeat(2);")]
    [InlineData(LongText, "encodeURIComponent(s);")]
    [InlineData(LongText, "JSON.stringify(s);")]
    [InlineData(LongText, "parseFloat(s);")]
    [InlineData(Elements, "new Map(a.entries());")]
    [InlineData(Elements, "new Set(a);")]
    [InlineData(Elements, "new Set(a).union(a.slice(0, 1) && new Set(a));")]
    [InlineData(Elements, "JSON.stringify(a);")]
    [InlineData(Elements, "structuredClone(a);")]
    [InlineData(Elements, "Math.max(...a);")]
    [InlineData(Elements, "String.fromCharCode(...a);")]
    [InlineData("var m = new Map(); for (let i = 0; i < 5000; i++) m.set(i, i);", "m.forEach(Object);")]
    [InlineData("var m = new Map(); for (let i = 0; i < 5000; i++) m.set(i, i);", "[...m];")]
    [InlineData("var t = JSON.stringify(Array.from({ length: 5000 }, (_, i) => ({ i })));", "JSON.parse(t);")]
    [InlineData("var t = JSON.stringify(Array.from({ length: 5000 }, (_, i) => i));", "JSON.parse(t, (k, v) => v);")]
    [InlineData(LongText, "s.match(/a/g);")]
    [InlineData(LongText, "s.replace(/a/g, 'b');")]
    [InlineData(LongText, "s.replace(/(a)/g, '$1$1');")]
    [InlineData(LongText, "s.split(/a/);")]
    [InlineData(LongText, "for (const m of s.matchAll(/ab/g)) ;")]
    [InlineData(LongText, "s.match(/(a*?)*b/g);")]
    [InlineData(LongText, "Date.parse(s);")]
    [InlineData(LongText, "escape(s);")]
    [InlineData(LongText, "unescape('%' + s);")]
    [InlineData(Elements, "Promise.all(a);")]
    [InlineData(Elements, "Promise.allSettled(a);")]
    [InlineData(Elements, "Promise.race(a);")]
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

    // One call over a long text reads the clock while it runs, not only before and after.
    [Theory]
    [InlineData("é", "s.normalize('NFD');")]
    [InlineData("e\u0323\u0302", "s.normalize('NFC');")]
    [InlineData("\u0301\u0316", "s.normalize('NFC');")]
    [InlineData("é", "s.toUpperCase();")]
    [InlineData("Ω", "s.toLowerCase();")]
    [InlineData("\u0301", "('a' + s + 'Σ').toLowerCase();")]
    [InlineData("é", "s.localeCompare('e' + s);")]
    [InlineData("-", "s.localeCompare('a', 'en', { ignorePunctuation: true });")]
    [InlineData("1", "('0' + s).localeCompare(s + '1', 'en', { numeric: true });")]
    [InlineData("1", "new Intl.Collator('en', { numeric: true }).compare('0' + s, s + '1');")]
    [InlineData("é", "escape(s);")]
    [InlineData("é", "s.isWellFormed();")]
    [InlineData(" ", "s.trim();")]
    [InlineData("ab", "/(a*?)*$/.test(s);")]
    public void One_call_over_a_long_text_reads_the_clock(string unit, string call)
    {
        int readings = 0;
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () =>
                {
                    readings++;
                    return TimeSpan.Zero;
                },
                Limits = new ScriptLimits { MaxTaskAllocation = long.MaxValue, MaxLiveBytes = long.MaxValue },
            }
        );
        Assert.Null(engine.Evaluate($"var s = '{unit}'.repeat(1 << 18); s[0];").Error);
        readings = 0;
        Assert.Null(engine.Evaluate(call).Error);
        Assert.InRange(readings, 12, int.MaxValue);
    }

    // Two texts are compared up to their first difference, and Latin letters without making anything.
    [Fact]
    public void Comparing_short_texts_allocates_next_to_nothing()
    {
        var engine = new ScriptEngine();
        engine.Evaluate("var a = 'src/components/Müller 10.tsx', b = 'src/components/Müller 9.tsx'; a.localeCompare(b);");
        engine.Evaluate("var f = () => { for (let i = 0; i < 1000; i++) a.localeCompare(b); }; f();");
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Null(engine.Evaluate("f()").Error);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 512 * 1024);
    }
}
