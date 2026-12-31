using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Vm;

// A place in the code remembers where it found a key, and an ended call's frame serves the next one. Each script runs one
// place on objects that differ, or a function again after a call that left something behind.
[Trait("Category", "Webview")]
public sealed class RememberedLookupTests
{
    [Theory]
    // The key moves, goes, or turns into an accessor.
    [InlineData("const g = o => o.x; [g({ x: 1 }), g({ y: 2, x: 3 }), g({ y: 4 }), g({ x: 5 })].join()", "1,3,,5")]
    [InlineData(
        "const g = o => o.x, o = { a: 1, x: 2, b: 3 }; let r = g(o); delete o.a; r += ',' + g(o); delete o.x; r + ',' + g(o)",
        "2,2,undefined"
    )]
    [InlineData(
        "const g = o => o.x, o = { x: 1 }; let r = g(o); Object.defineProperty(o, 'x', { get() { return 7; } }); r + ',' + g(o)",
        "1,7"
    )]
    [InlineData(
        "const o = {}; Object.defineProperty(o, 'x', { get: () => 7, configurable: true }); Object.defineProperty(o, 'x', { value: 8 }); const d = Object.getOwnPropertyDescriptor(o, 'x'); [d.value, d.get, d.writable].join()",
        "8,,false"
    )]
    [InlineData(
        "const o = { get x() { return 1; }, set x(v) {} }; const d = Object.getOwnPropertyDescriptor(o, 'x'); [typeof d.get, typeof d.set, 'value' in d].join()",
        "function,function,false"
    )]
    // A property found on a prototype, then on the object, then on another prototype.
    [InlineData(
        "class A { m() { return 1; } } const g = o => o.m(), a = new A(); let r = g(a); a.m = () => 2; r += g(a); delete a.m; A.prototype.m = () => 3; r + '' + g(a)",
        "33"
    )]
    [InlineData(
        "const g = o => o.x, p = { x: 1 }, o = Object.create(p); let r = '' + g(o); Object.setPrototypeOf(o, { x: 2 }); r + g(o)",
        "12"
    )]
    // Assignments that something forbids or answers.
    [InlineData("const s = (o, v) => { o.x = v; }, o = {}; s(o, 1); Object.freeze(o); s(o, 2); o.x", "1")]
    [InlineData("const s = o => { o.x = 1; }, o = Object.preventExtensions({}); s({}); s(o); 'x' in o", "false")]
    [InlineData(
        "const s = o => { o.x = 5; }; let got = 0; s({}); const o = Object.create({ set x(v) { got = v; } }); s(o); got + ',' + Object.keys(o).length",
        "5,0"
    )]
    [InlineData("const s = o => { o.x = 5; }; s({}); const o = Object.create(Object.freeze({ x: 1 })); s(o); o.x", "1")]
    [InlineData("const s = o => { o.length = 1; }, a = [1, 2, 3]; s({}); s(a); a.join()", "1")]
    [InlineData("const o = { a: 1, b: 2, a: 3 }; JSON.stringify(o)", "{\"a\":3,\"b\":2}")]
    // Arrays: holes, indices held by a prototype, and lengths.
    [InlineData(
        "const g = (a, i) => a[i]; [g([1, 2], 1), g([1, , 3], 1), g([1], 1), g([1], -1), g([1], 0.5), g('ab', 1)].join('|')",
        "2|||||b"
    )]
    [InlineData(
        "const a = [1, , 3]; Array.prototype[1] = 'p'; const r = a[1]; delete Array.prototype[1]; r + ',' + a[1]",
        "p,undefined"
    )]
    [InlineData("const g = o => o.length; [g([1, 2]), g('abc'), g({ length: 9 }), g((a, b) => 0)].join()", "2,3,9,2")]
    // A global that goes.
    [InlineData(
        "globalThis.q = 1; const g = () => typeof q === 'undefined' ? 'none' : q; let r = g(); delete globalThis.q; r + g()",
        "1none"
    )]
    // Counting without a value.
    [InlineData(
        "function f() { let a = '4', b, c = null, d = true; a++; b++; c--; d++; return [a, b, c, d].join(); } f()",
        "5,NaN,-1,2"
    )]
    [InlineData(
        "function f() { let n = 0; const o = { valueOf() { n++; return 3; } }; let x = o; x++; ++x; return x + ',' + n; } f()",
        "5,1"
    )]
    [InlineData(
        "function f() { try { x++; let x = 1; } catch (e) { return e.name + ': ' + e.message; } } f()",
        "ReferenceError: Cannot access 'x' before initialization"
    )]
    [InlineData("function f() { const x = 1; try { x++; } catch (e) { return x + e.name; } } f()", "1TypeError")]
    [InlineData("function f() { let x = 1; for (let i = 0; i < 3; i++) x--; return x; } f()", "-2")]
    // What a call leaves behind.
    [InlineData(
        "function f(a, set) { let x; if (set) x = 9; return [a, x, this === undefined, new.target, arguments.length].join(); } f(1, true); f()",
        ",,false,,0"
    )]
    [InlineData(
        "function f(a) { 'use strict'; return String(this) + a + (new.target === undefined); } f.call(7, 1); f()",
        "undefinedundefinedtrue"
    )]
    [InlineData(
        "function f(n) { if (n) { try { return 1; } finally { n = 0; } } throw new Error('out'); } f(1); let r; try { f(0); } catch (e) { r = e.message; } r",
        "out"
    )]
    [InlineData(
        "function P(v) { this.v = v; } function f(v) { return new P(v); } const a = f(1), b = f(2); a.v + ',' + b.v",
        "1,2"
    )]
    [InlineData("function f(n) { let k = n; const g = () => k; return g; } const a = f(1), b = f(2); a() + ',' + b()", "1,2")]
    [InlineData(
        "function r(n) { const mine = n; if (n > 0) r(n - 1); return mine; } let ok = true; for (let i = 0; i < 40; i++) ok = ok && r(i) === i; ok",
        "true"
    )]
    [InlineData(
        "function* g(n) { yield n; yield n + 1; } function s(n) { return n; } const a = g(1), b = g(5); s(1); [...a, s(3), ...b].join()",
        "1,2,3,5,6"
    )]
    public void Gives_what_a_fresh_lookup_would(string script, string expected) => Assert.Equal(expected, Js.Value(script));

    [Fact]
    public void A_let_of_a_later_script_hides_a_global_property_already_read()
    {
        ScriptEngine engine = Js.Engine();
        engine.Evaluate("globalThis.v = 1; function read() { return v; } function write(x) { v = x; } read(); write(2);");

        Assert.Equal(2, engine.Evaluate("read()").Value.AsNumber());
        Assert.Null(engine.Evaluate("let v = 5;").Error);
        Assert.Equal(5, engine.Evaluate("read()").Value.AsNumber());
        engine.Evaluate("write(6)");
        Assert.Equal("6,2", engine.Evaluate("read() + ',' + globalThis.v").Value.ToString());
    }

    // What runs once per round and never jumps back must be counted too.
    [Theory]
    [InlineData("function f() { BODY }", "for (;;) f();")]
    [InlineData("function f() { BODY throw 1; }", "for (;;) { try { f(); } catch (e) { } }")]
    [InlineData("function* f() { BODY yield 1; }", "for (;;) f().next();")]
    [InlineData("function f() { BODY }", "for (;;) [1].forEach(f);")]
    [InlineData("function f(n) { BODY if (n > 0) f(n - 1); }", "for (;;) f(50);")]
    [InlineData("function f() { BODY throw 1; }", "for (;;) Promise.resolve().then(f).catch(() => 0);")]
    public void The_clock_is_read_as_often_as_the_work_asks(string function, string loop)
    {
        int reads = 0;
        var now = TimeSpan.Zero;
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromSeconds(1) },
                Clock = () =>
                {
                    reads++;
                    return now;
                },
            }
        );
        string body = string.Concat(Enumerable.Repeat("x = x + 1;", 2000));
        Assert.Null(engine.Evaluate("var x = 0;" + function.Replace("BODY", body, StringComparison.Ordinal)).Error);

        int before = reads;
        Assert.Null(engine.Evaluate(loop.Replace("for (;;)", "for (let i = 0; i < 20; i++)", StringComparison.Ordinal)).Error);

        engine.RunMicrotasks();

        // Each round runs at least 8,000 instructions.
        Assert.True(reads - before >= 20, $"{reads - before} reads");
    }

    [Theory]
    [InlineData("'a'.trim();")]
    [InlineData("[1];")]
    [InlineData("o + 'a';")]
    [InlineData("o.x;")]
    [InlineData("o[k];")]
    [InlineData("n[k]();")]
    [InlineData("w[k] = 1;")]
    [InlineData("w.x = 1;")]
    [InlineData("`${k}a`;")]
    public void Code_without_a_jump_or_a_return_reads_the_clock_after_what_may_take_long(string statement)
    {
        int reads = 0;
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () =>
                {
                    reads++;
                    return TimeSpan.Zero;
                },
            }
        );
        Assert.Null(
            engine
                .Evaluate(
                    "var k = 'x', o = Object.defineProperty({}, k, { get: Date.now }), n = { x: Date.now }, w = Object.defineProperty({}, k, { set: Date.now });"
                )
                .Error
        );
        // Compiled first, because the parser reads the clock too.
        string body = string.Concat(Enumerable.Repeat(statement, 24_000));
        Assert.Null(engine.Evaluate($"function f() {{ {body} }}").Error);

        int before = reads;
        Assert.Null(engine.Evaluate("f()").Error);

        // The call itself reads it a few times.
        Assert.True(reads - before >= 8, $"{reads - before} reads");
    }
}
