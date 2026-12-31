using System.Runtime.CompilerServices;
using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Vm;

// A function that is called or repeats often runs as trees made from its instructions. Each script runs a function from its
// first call to long after that, where every call has to give what the first one gave.
[Trait("Category", "Webview")]
public sealed class HotFunctionTests
{
    private const string Same = """
        const same = (f, times = 200) => {
            const show = () => { try { return String(f()); } catch (e) { return e.name + ': ' + e.message; } };
            const first = show();
            for (let i = 0; i < times; i++) { const next = show(); if (next !== first) return `${first}, then ${next} at ${i}`; }
            return first;
        };

        """;

    [Theory]
    // Numbers and what takes their place, a real NaN among them.
    [InlineData(
        "same(() => { const n = NaN, u = undefined; return [n + 1, u + 1, 1 + u, n < 1, -n, ~n, n === n, 's' + n]; })",
        "NaN,NaN,NaN,false,NaN,-1,false,sNaN"
    )]
    [InlineData(
        "same(() => { const o = { valueOf: () => 4 }; return [o + 1, o * 2, 9 - o, o < 5, -o, o | 1, 1 << o, o % 3]; })",
        "5,8,5,true,-4,5,16,1"
    )]
    [InlineData(
        "same(() => { let log = ''; const v = (n, r) => ({ valueOf() { log += n; return r; } }); return [v('a', 1) + v('b', 2), v('c', 5) - v('d', 3), v('e', 1) < v('f', 2), log]; })",
        "3,2,true,abcdef"
    )]
    [InlineData(
        "same(() => { const a = [1, 'x', null, , 2.5]; let r = ''; for (let i = 0; i < 6; i++) r += a[i] + 1 + ';'; return r; })",
        "2;x1;1;NaN;3.5;NaN;"
    )]
    [InlineData("same(() => [-0 + -0, 0 * -1, -0 + 0].map(x => 1 / x))", "-Infinity,-Infinity,Infinity")]
    // The order in which operands run, when a later one changes what an earlier one read.
    [InlineData(
        "same(() => { let x = 1; const r = x + (x = 5) + x; let y = 1; return [r, y++ + y, y + y++, -y + ++y]; })",
        "11,3,4,1"
    )]
    [InlineData(
        "same(() => { let a = [1, 2, 3], i = 0; a[i++] = a[i++] + i; let o = { x: 1 }, p = o; o.x = (o = { x: 7 }).x + 1; return [a, p.x, o.x]; })",
        "4,2,3,8,7"
    )]
    [InlineData(
        "same(() => { const log = []; const o = { get f() { log.push('f'); return (...a) => a.length; }, get a() { log.push('a'); return 1; } }; o.f(o.a, log.push('b'), o.a); return log; })",
        "f,a,b,a"
    )]
    // Conditions, keeping operators and optional chains as values and as tests.
    [InlineData(
        "same(() => { let r = ''; for (const v of [0, 1, '', 'a', null, undefined]) { r += (v && 1) + '' + (v || 2) + (v ?? 3) + (v?.length) + '|'; if (v && v !== 1 || v === '') r += '!'; if (!(v || !v)) r += '?'; } return r; })",
        "020undefined|111undefined|20|!1aa1|!null23undefined|undefined23undefined|"
    )]
    [InlineData(
        "same(() => { const o = { a: null, b: { c: () => 3 } }; o.a ??= 1; o.b &&= o.b.c; o.d ||= 4; return [o.a, o.b(), o.d, o.x?.y.z(), o.a?.toFixed(1)]; })",
        "1,3,4,,1.0"
    )]
    // Exceptions, and what finally does to them.
    [InlineData(
        "same(() => { let log = ''; for (let i = 0; i < 4; i++) { try { if (i === 1) continue; if (i === 2) throw i; if (i === 3) break; log += i; } catch (e) { log += 'c' + e; } finally { log += 'f'; } } return log; })",
        "0ffc2ff"
    )]
    [InlineData(
        "same(() => { const f = n => { try { if (n) return f(n - 1) + n; throw new Error('deep'); } finally { n = 9; } }; try { return f(3); } catch (e) { return e.message; } })",
        "deep"
    )]
    [InlineData("same(() => { const o = null; return o.x; })", "TypeError: Cannot read properties of null (reading 'x')")]
    [InlineData("same(() => { const o = {}; return o.go(1); })", "TypeError: o.go is not a function")]
    // Bindings in their dead zone, and the ones that are not.
    [InlineData(
        "same(() => { let r = ''; for (let i = 0; i < 3; i++) { try { r += late; } catch (e) { r += 'z'; } let late = i; r += late; } return r; })",
        "z0z1z2"
    )]
    [InlineData(
        "same(() => { let r = ''; for (const n of [1, 2, 1]) { switch (n) { case 1: let v = 'v'; r += v; break; case 2: try { r += v; } catch (e) { r += e.name[0]; } } } return r; })",
        "vRv"
    )]
    [InlineData(
        "same(() => { const get = () => v; let r; try { r = get(); } catch (e) { r = e.name; } let v = 3; return r + get(); })",
        "ReferenceError3"
    )]
    [InlineData(
        "same(() => { let r = ''; const f = () => { try { return x; } finally { r += 'f'; } }; { try { f(); } catch (e) { r += e.name[0]; } } let x = 1; return r + f(); })",
        "fR1"
    )]
    [InlineData(
        "same(() => { const fs = []; for (let i = 0; i < 3; i++) { const j = i * 2; fs.push(() => i + j); i += 0; } return fs.map(f => f()); })",
        "0,3,6"
    )]
    [InlineData(
        "same(() => { let r = ''; a: for (let i = 0; i < 3; i++) { let x; r += x; x = i; for (;;) { let y = x; if (y === 1) continue a; r += y; break; } } return r; })",
        "undefined0undefinedundefined2"
    )]
    // `this`, wrapped for sloppy functions and changed from call to call.
    [InlineData(
        "same(() => { const f = function () { return typeof this + (this === globalThis); }; const g = function () { 'use strict'; return typeof this; }; return [f(), f.call(1), f.call('s'), f.call(null), g(), g.call(1), g.call('s'), g.call(null)]; })",
        "objecttrue,objectfalse,objectfalse,objecttrue,undefined,number,string,object"
    )]
    [InlineData(
        "same(() => { const m = function () { return this.v; }, a = { v: 1, m }, b = { v: 2, m }; return [a.m(), b.m(), a.m(), m.call({ v: 3 }), a['m']()]; })",
        "1,2,1,3,1"
    )]
    // The frame a call used serves the next: while one is prepared, in recursion, and after a call that threw.
    [InlineData(
        "same(() => { const o = { get g() { return f(1, 1); } }; const f = (a, b) => a * 10 + b; return f(2, f(3, o.g)) + f(o.g, 0); })",
        "171"
    )]
    [InlineData(
        "same(() => { const f = (n, x) => { let y; if (n) f(n - 1, 5); const r = y; y = n; return r; }; return [f(2, 1), f(3), f(0)].map(String); })",
        "undefined,undefined,undefined"
    )]
    [InlineData(
        "same(() => { const f = a => { let k; if (a) { k = a; throw k; } return k; }; try { f(1); } catch { } return String(f(0)); })",
        "undefined"
    )]
    [InlineData(
        "same(() => { const f = function () { return arguments.length; }, g = (...r) => r.length, h = (a, b = a) => b; return [f(1, 2), f(), g(1), g(), h(4), h(4, 5)]; })",
        "2,0,1,0,4,5"
    )]
    [InlineData(
        "same(() => { class A { constructor(x) { this.x = x; } } class B extends A { #p = 1; constructor() { super(4); this.y = this.#p; } get s() { return super.toString().length; } } const b = new B(); return [b.x, b.y, b.s, new A(2).x, new (function () { return { x: 8 }; })().x]; })",
        "4,1,15,2,8"
    )]
    // Built-ins that call back, and what waits in the middle of its code.
    [InlineData(
        "same(() => { const g = function* (n) { for (let i = 0; i < n; i++) { const got = yield i; if (got) i += got; } return 'e'; }; const it = g(9), r = [...g(3)]; r.push(it.next().value, it.next(4).value, it.return(7).value); return r; })",
        "0,1,2,0,5,7"
    )]
    [InlineData(
        "same(() => [3, 1, 2].sort((a, b) => a - b).concat([1, 2, 3].filter(x => x % 2), [[1, 2]].map(([a, b]) => a + b)))",
        "1,2,3,1,3,3"
    )]
    public void Hot_code_gives_what_its_first_run_gave(string script, string expected) =>
        Assert.Equal(expected, Js.Value(Same + script));

    [Fact]
    public void An_error_in_a_hot_function_is_where_it_happened()
    {
        ScriptResult result = new ScriptEngine().Evaluate(
            "function f(o) {\n  let n = 0;\n  n += o.a;\n  return n + o\n    .b.c;\n}\nfor (let i = 0; i < 500; i++) f({ b: {} });\nf({ a: 1 });"
        );

        Assert.Equal("TypeError", result.Error!.Name);
        Assert.Equal((5, 8), (result.Error.Line, result.Error.Column));
    }

    [Fact]
    public void Async_functions_go_on_beside_hot_ones()
    {
        var lines = new List<string>();
        ScriptEngine engine = Js.Engine(lines);

        Assert.Null(
            engine
                .Evaluate(
                    "const add = (a, b) => a + b; async function run() { let s = 0; for (let i = 0; i < 300; i++) s = add(s, await i); console.log(s); } run();"
                )
                .Error
        );
        engine.RunMicrotasks();

        Assert.Equal(["44850"], lines);
    }

    // A switch whose cases all go on at the same long code: the blocks, which share none of it, stay few.
    [Fact]
    public void Code_that_many_places_lead_to_is_not_made_for_each()
    {
        string cases = string.Concat(Enumerable.Range(0, 2000).Select(i => $"case {i}: x = {i};\n"));
        string script =
            $"const f = n => {{ let x = 0; switch (n) {{ {cases} }} return x; }}; let s = 0; for (let i = 0; i < 2000; i++) s += f(i); s";
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromMinutes(1), MaxTaskAllocation = 32L * 1024 * 1024 },
            }
        );

        ScriptResult result = engine.Evaluate(script);

        Assert.Null(result.Error);
        Assert.Equal("3998000", result.Value.ToString());
    }

    [Theory]
    [InlineData("for (;;);")]
    [InlineData("let x = 0; for (;;) x = (x + 1) | 0;")]
    [InlineData("const f = () => 1; for (;;) f();")]
    [InlineData("const f = n => n && f(n - 1); for (;;) f(100);")]
    [InlineData("const o = { get x() { return 1; } }; let s = 0; while (true) s += o.x;")]
    [InlineData("for (;;) { try { throw 1; } catch { } }")]
    [InlineData("for (;;) { if (Math.random() > 2) break; else continue; }")]
    public void A_hot_loop_ends_at_its_deadline(string script)
    {
        TimeSpan now = TimeSpan.Zero;
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromSeconds(1) },
                Clock = () => now += TimeSpan.FromMilliseconds(10),
            }
        );

        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate(script).Error!.Kind);
        Assert.Equal("3", engine.Evaluate("1 + 2").Value.ToString());
    }

    [Theory]
    [InlineData(
        "const f = n => f(n + 1) + 1; for (let i = 0; i < 200; i++) try { f(0); } catch (e) { if (!(e instanceof RangeError)) throw e; } 'ended'"
    )]
    [InlineData(
        "let n = 0; const f = () => { n++; f(); }; let first; for (let i = 0; i < 20; i++) { n = 0; try { f(); } catch { } first ??= n; if (n !== first) throw new Error(first + ' then ' + n); } 'ended'"
    )]
    [InlineData(
        "const f = () => [1].map(f); for (let i = 0; i < 100; i++) try { f(); } catch (e) { if (!(e instanceof RangeError)) throw e; } 'ended'"
    )]
    public void Deep_calls_end_the_same_way_when_hot(string script) => Assert.Equal("ended", Js.Value(script));

    // The last call's frame stays with its caller, but what that call had is not held for it.
    [Fact]
    public void An_ended_call_holds_no_memory()
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = new ScriptLimits
                {
                    TaskTimeout = TimeSpan.FromMinutes(1),
                    MaxLiveBytes = 12L * 1024 * 1024,
                    MaxTaskAllocation = 4096L * 1024 * 1024,
                },
            }
        );

        ScriptResult result = engine.Evaluate(
            "const big = () => new Array(100000).fill(1); const use = function (a) { const b = big(); return a.length + b.length + this.n.length; };"
                + "let s = 0; for (let i = 0; i < 80; i++) s = use.call({ n: big() }, big()); s"
        );

        Assert.Null(result.Error);
        Assert.Equal("300000", result.Value.ToString());
    }

    // The same function rests with its caller after one call and does not after the next: its frame is then taken by a
    // function of the same size, and by that one only.
    [Fact]
    public void A_frame_that_cannot_rest_is_used_once() =>
        Assert.Equal(
            "ok",
            Js.Value(
                """
                const f = (deep, a, b) => { if (deep) { try { return a + b; } finally { a = 0; } } return a - b; };
                const wide = (a, b, c, d, e, g, h) => { let i = a, j = b, k = c, l = d, m = e; return i + j + k + l + m + g + h; };
                const down = (n, a, b) => { if (n === 0) throw new Error('end'); const r = down(n - 1, a + 1, b); return r + n; };
                const add = (n, a, b) => n === 0 ? a : add(n - 1, a + 1, b) + 1;
                const run = i => {
                    if (f(false, 5, i) !== 5 - i || f(true, 5, i) !== 5 + i) return 'f at ' + i;
                    if (wide(1, 2, 3, 4, 5, 6, i) !== 21 + i) return 'wide at ' + i;
                    try { down(20, i, 1); return 'no error at ' + i; } catch (e) { if (e.message !== 'end') return e.message; }
                    if (add(20, i, 1) !== 40 + i) return 'add at ' + i;
                    return '';
                };
                let result = 'ok';
                for (let i = 0; i < 500; i++) { const bad = run(i); if (bad) { result = bad; break; } }
                result
                """
            )
        );

    // A generator that waits keeps the frame of its last call only until memory is measured, when it is not counted.
    [Fact]
    public void A_waiting_generator_holds_no_ended_call()
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = new ScriptLimits
                {
                    TaskTimeout = TimeSpan.FromMinutes(1),
                    MaxLiveBytes = 12L * 1024 * 1024,
                    MaxTaskAllocation = 4096L * 1024 * 1024,
                },
            }
        );

        ScriptResult result = engine.Evaluate(
            "const kept = []; const make = () => { const a = new Array(100000).fill(1); return () => a.length; };"
                + "function* g() { yield make()(); yield 1; }"
                + "let s = 0; for (let i = 0; i < 80; i++) { const it = g(); s += it.next().value; kept.push(it); } s"
        );

        Assert.Null(result.Error);
        Assert.Equal("8000000", result.Value.ToString());
    }

    // Objects made alike share their keys, and a place in the code remembers where it found one: what changes that has
    // to be seen at the next read or write.
    [Theory]
    [InlineData(
        "const p = { x: 1 }, m = { __proto__: p }, o = { __proto__: m }; o.a = 0; const get = () => o.x; for (let i = 0; i < 200; i++) get(); const r = [get()]; m.x = 2; r.push(get()); o.x = 3; r.push(get()); delete o.x; delete m.x; r.push(get()); Object.defineProperty(p, 'x', { get: () => 4 }); r.push(get()); String(r)",
        "1,2,3,1,4"
    )]
    [InlineData(
        "class A { constructor() { this.a = 1; this.b = 2; } } const make = () => new A(); for (let i = 0; i < 200; i++) make(); let seen = 0; Object.defineProperty(A.prototype, 'b', { set(v) { seen = v; }, configurable: true }); const o = make(); String([Object.keys(o), seen])",
        "a,2"
    )]
    [InlineData(
        "class A { constructor() { this.a = 1; this.b = 2; } } const make = () => new A(); for (let i = 0; i < 200; i++) make(); Object.defineProperty(Object.prototype, 'b', { value: 9, writable: false, configurable: true }); let r; try { r = make().b; } catch (e) { r = e.name; } delete Object.prototype.b; String([r, make().b])",
        "TypeError,2"
    )]
    [InlineData(
        "const make = i => ({ a: i, b: i + 1 }); const read = o => [o.a, o.b]; for (let i = 0; i < 200; i++) read(make(i)); const o = make(1); Object.setPrototypeOf(o, { a: 7, c: 8 }); delete o.a; String([read(o), o.c, Object.keys(o)])",
        "7,2,8,b"
    )]
    [InlineData(
        "const add = (o, v) => { o.z = v; return o; }; for (let i = 0; i < 200; i++) add({ a: 1 }, i); const f = Object.freeze({ a: 1 }); let r; try { add(f, 1); r = f.z; } catch (e) { r = e.name; } String([r, Object.isFrozen(f), add({ a: 1 }, 5).z])",
        ",true,5"
    )]
    [InlineData(
        "const make = () => ({ b: 1, a: 2, 1: 3, 0: 4, ['c' + 'd']: 5, a: 6 }); for (let i = 0; i < 200; i++) make(); JSON.stringify(make())",
        "{\"0\":4,\"1\":3,\"b\":1,\"a\":6,\"cd\":5}"
    )]
    [InlineData(
        "const make = n => { const o = {}; for (let i = 0; i < n; i++) o['k' + i] = i; return o; }; let s = 0; for (let i = 0; i < 100; i++) for (const n of [3, 15, 16, 17, 40]) { const o = make(n); s += Object.keys(o).length - n + o['k' + (n - 1)] - n + 1; } s",
        "0"
    )]
    [InlineData(
        "let s = 0; for (let i = 0; i < 2000; i++) { const o = {}; o['p' + i] = i; o.q = 1; s += o['p' + i] - i + o.q; } s",
        "2000"
    )]
    public void Objects_that_share_keys_see_every_change(string script, string expected) =>
        Assert.Equal(expected, Js.Value(script));

    // What an expression has so far counts as held while a getter in the rest of it runs, however deep that goes.
    [Theory]
    [InlineData("[o.big, o.next]")]
    [InlineData("({ a: o.big, b: o.next })")]
    [InlineData("take(o.big, o.next)")]
    [InlineData("new Take(o.big, o.next)")]
    [InlineData("o.text + o.next")]
    [InlineData("o.text - o.next")]
    [InlineData("o.text < o.next")]
    [InlineData("o.big === o.next")]
    [InlineData("o.big == o.next")]
    [InlineData("o.big[o.next]")]
    [InlineData("o.big[key]")]
    [InlineData("o.big.indexOf(o.next)")]
    [InlineData("o.big[method](o.next)")]
    [InlineData("(o.big.x = o.next)")]
    [InlineData("(o.big[0] = o.next)")]
    [InlineData("(o.text + (1 + key))")]
    // Accessors and conversions that do not keep what they are called with.
    [InlineData("(o.big.set = 1)")]
    [InlineData("(o.sink = o.big)")]
    [InlineData("(o['si' + 'nk'] = o.big)")]
    [InlineData("o.big.get")]
    [InlineData("o.big['g' + 'et']")]
    [InlineData("+o.odd")]
    [InlineData("`${o.odd}`")]
    [InlineData("o.long + key")]
    [InlineData("o.long < key")]
    public void An_expression_holds_what_it_has_so_far(string expression)
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = new ScriptLimits
                {
                    TaskTimeout = TimeSpan.FromMinutes(1),
                    MaxLiveBytes = 40L * 1024 * 1024,
                    MaxTaskAllocation = 4096L * 1024 * 1024,
                },
            }
        );
        string script = $$"""
            let size = 1, depth = 0;
            const next = () => depth-- > 0 ? (use(), 0) : 0;
            const o = {
                get big() { return new Array(size).fill(0); },
                get text() { return 'x'.repeat(size * 12); },
                get next() { return next(); },
                set sink(v) { v = 0; next(); },
                get odd() { const a = this.big; a.toString = () => next() + ''; return a; },
                get long() { const text = this.text; return { toString: () => text + '!' }; },
            };
            Object.defineProperty(Array.prototype, 'get', { get: () => next() });
            Object.defineProperty(Array.prototype, 'set', { set: () => { next(); } });
            const key = { toString() { return String(next()); } }, method = 'indexOf';
            const take = (a, b) => 0;
            function Take(a, b) { }
            const use = () => {{expression}};
            for (let i = 0; i < 300; i++) use();
            """;
        Assert.Null(engine.Evaluate(script).Error);
        Assert.Null(engine.Evaluate("size = 100000; depth = 5; use(); 0").Error);

        ScriptResult result = engine.Evaluate("depth = 50; use(); 0");

        Assert.Equal(ScriptErrorKind.Limit, result.Error?.Kind);
    }

    // The frame of a constructor a built-in called is let go of with the generator that called it.
    [Fact]
    public void A_waiting_generator_holds_no_ended_constructor()
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = new ScriptLimits
                {
                    TaskTimeout = TimeSpan.FromMinutes(1),
                    MaxLiveBytes = 12L * 1024 * 1024,
                    MaxTaskAllocation = 4096L * 1024 * 1024,
                },
            }
        );
        const string Script = """
            const kept = [];
            function Big() { const a = new Array(100000).fill(1); this.n = a.length; }
            function* g() { yield Reflect.construct(Big, []).n; yield 1; }
            for (let i = 0; i < 80; i++) { const it = g(); it.next(); kept.push(it); }
            kept.length
            """;

        ScriptResult result = engine.Evaluate(Script);

        Assert.Null(result.Error);
        Assert.Equal("80", result.Value.ToString());
    }

    // A place in the code that remembers how objects were laid out keeps nothing of them.
    [Fact]
    public void Code_keeps_no_layout_of_dropped_objects()
    {
        var engine = new ScriptEngine();
        WeakReference layout = LayoutOfDroppedObjects(engine);
        engine.Realm.Heap.LiveBytes();
        for (int i = 0; i < 10 && layout.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(layout.IsAlive);
        Assert.Equal("3", engine.Evaluate("String(read(add({ a: 1 })))").Value.ToString());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LayoutOfDroppedObjects(ScriptEngine engine)
    {
        ScriptResult result = engine.Evaluate(
            "var read = o => o.a + o.b, add = o => { o.b = 2; return o; }, proto = {};"
                + "(() => { for (let i = 0; i < 300; i++) { const o = Object.create(proto); o.a = 1; read(add(o)); } })(); proto"
        );
        Assert.Null(result.Error);
        var layout = new WeakReference(engine.Realm.GlobalObject.Get("proto").AsObject.EmptyLayout);
        Assert.Null(engine.Evaluate("proto = null; 0").Error);
        return layout;
    }
}
