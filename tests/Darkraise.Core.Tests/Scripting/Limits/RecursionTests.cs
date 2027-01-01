using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;
using Darkraise.Tests.Scripting.Parser;
using Darkraise.Tests.Scripting.Vm;

namespace Darkraise.Tests.Scripting.Limits;

[Trait("Category", "Webview")]
public sealed class RecursionTests
{
    private const int StackSize = 512 * 1024;

    [Theory]
    [InlineData(1, "0")]
    [InlineData(50, "49")]
    [InlineData(2000, "1999")]
    public void Calls_nest_to_the_cap(int depth, string expected)
    {
        var options = new ScriptEngineOptions { Limits = new ScriptLimits { MaxCallDepth = depth } };
        Assert.Equal(
            [expected],
            Js.Lines("var n = 0; function f() { n++; f(); } try { f(); } catch (e) {} console.log(n);", options)
        );
    }

    // Script that recurses through a built-in or a protocol nests the interpreter: a RangeError it can catch, on a
    // small stack too.
    [Theory]
    [InlineData("const o = { get x() { n++; return this.x; } }; o.x;")]
    [InlineData("const o = { set x(v) { n++; this.x = v; } }; o.x = 1;")]
    [InlineData("const o = { toString() { n++; return `${this}`; } }; `${o}`;")]
    [InlineData("const o = { [Symbol.iterator]() { n++; return [...this]; } }; for (const v of o) ;")]
    [InlineData("const o = { [Symbol.iterator]() { return { next() { n++; const [a] = o; return a; } }; } }; [...o];")]
    [InlineData("const o = { [Symbol.hasInstance]() { n++; return 1 instanceof o; } }; 1 instanceof o;")]
    [InlineData("class A { static get p() { n++; return new (class extends A.p {})(); } } A.p;")]
    [InlineData("const o = { get x() { n++; return { ...this }; } }; o.x;")]
    [InlineData("const f = () => { n++; [1].map(f); }; f();")]
    [InlineData("const f = () => { n++; return [2, 1].sort(f); }; f();")]
    [InlineData("const f = () => { n++; return Array.from([1], f); }; f();")]
    [InlineData("const f = () => { n++; return [1].flatMap(f); }; f();")]
    [InlineData("const o = { toString() { n++; return [{ toString: o.toString }].join(); } }; `${o}`;")]
    [InlineData("const o = { get x() { n++; return Object.assign({}, o); } }; o.x;")]
    [InlineData("const f = () => { n++; return Object.groupBy([1], f); }; f();")]
    [InlineData("const o = { toJSON() { n++; return JSON.stringify([o]); } }; JSON.stringify(o);")]
    [InlineData("const f = (k, v) => { n++; return JSON.parse('[1]', f); }; JSON.parse('[1]', f);")]
    [InlineData("const f = () => { n++; new Map([[1, 1]]).forEach(f); }; f();")]
    [InlineData("const o = { get x() { n++; return structuredClone(o); } }; o.x;")]
    [InlineData("const f = () => { n++; return 'a'.replace('a', f); }; f();")]
    [InlineData("const o = { [Symbol.iterator]() { n++; return new Set(o)[Symbol.iterator](); } }; new Set(o);")]
    [InlineData("const o = { get size() { n++; return new Set().union(o).size; }, has() {}, keys() {} }; o.size;")]
    [InlineData("const re = /a/; re.exec = () => { n++; return 'a'.match(re); }; 'a'.match(re);")]
    [InlineData("const f = () => { n++; return 'a'.replace(/a/, f); }; f();")]
    [InlineData("const o = { [Symbol.split]() { n++; return 'a'.split(o); } }; 'a'.split(o);")]
    [InlineData("const o = { valueOf() { n++; return new Intl.NumberFormat().format(o); } }; +o;")]
    [InlineData("const o = { get month() { n++; return new Intl.DateTimeFormat('en', o).format(0); } }; o.month;")]
    [InlineData("function* g() { n++; yield [...g()]; } g().next();")]
    [InlineData("function* g() { n++; yield Array.from(g()); } for (const x of g()) ;")]
    [InlineData("const o = { valueOf() { n++; return new Date(o).getTime(); } }; new Date(o);")]
    public void Recursion_through_built_ins_ends_in_a_range_error(string source)
    {
        List<string> lines = OnSmallStack(() =>
            Js.Lines($"var n = 0; try {{ {source} }} catch (e) {{ console.log(e.name, n > 20 && n <= 64); }}")
        );
        Assert.Equal(["RangeError true"], lines);
    }

    // Generators that step each other, or close each other, nest in frames alone.
    [Theory]
    [InlineData("function* g() { n++; yield* g(); } g().next();")]
    [InlineData("function* g() { n++; for (const x of g()) yield x; } g().next();")]
    [InlineData("function* g() { n++; yield g().next(); } g().next();")]
    [InlineData("function* g() { n++; try { yield 1; } finally { for (const x of g()) break; } } for (const x of g()) break;")]
    public void Generators_nest_to_the_cap(string source)
    {
        List<string> lines = OnSmallStack(() =>
            Js.Lines($"var n = 0; try {{ {source} }} catch (e) {{ console.log(e.name, n > 2400 && n <= 5000); }}")
        );
        Assert.Equal(["RangeError true"], lines);
    }

    [Fact]
    public void Async_generators_nest_in_frames_alone()
    {
        const string Source =
            "var n = 0; async function* d(k) { n++; if (k) for await (const x of d(k - 1)) yield x; else yield 'deep'; }"
            + "async function* e(k) { n++; if (k) yield* e(k - 1); else yield 'deeper'; }"
            + "d(300).next().then(r => console.log(r.value, n)); e(300).next().then(r => console.log(r.value, n));";
        List<string> lines = OnSmallStack(() =>
        {
            var printed = new List<string>();
            ScriptEngine engine = Js.Engine(printed);
            Assert.Null(engine.Evaluate(Source).Error);
            engine.RunMicrotasks();
            return printed;
        });
        Assert.Equal(["deeper 602", "deep 602"], lines);
    }

    // Data nested without end recurses in the built-in itself.
    [Theory]
    [InlineData("let a = []; for (let i = 0; i < 20000; i++) a = [a]; `${a}`;")]
    [InlineData("let a = []; for (let i = 0; i < 20000; i++) a = [a]; a.flat(Infinity);")]
    [InlineData("const a = [1]; a.push(a); a.flat(Infinity);")]
    [InlineData(
        "const a = []; a.toLocaleString = () => a.join.call([a]); a.push(a); a.toLocaleString(); throw new RangeError();"
    )]
    [InlineData("let a = []; for (let i = 0; i < 20000; i++) a = [a]; JSON.stringify(a);")]
    [InlineData("let o = {}; for (let i = 0; i < 20000; i++) o = { o }; structuredClone(o);")]
    [InlineData("let a = []; for (let i = 0; i < 300; i++) a = [a]; JSON.stringify(a);")]
    public void Nested_data_ends_in_a_range_error(string source)
    {
        Assert.Equal(
            ["RangeError", "1,2"],
            OnSmallStack(() => Js.Lines($"try {{ {source} }} catch (e) {{ console.log(e.name); }} console.log([1, 2].join());"))
        );
    }

    [Fact]
    public void A_cycle_in_json_data_is_a_type_error() =>
        Assert.Equal(
            ["TypeError", "1,2"],
            Js.Lines(
                "const a = { b: [] }; a.b.push(a); try { JSON.stringify(a); } catch (e) { console.log(e.name); } console.log([1, 2].join());"
            )
        );

    // Printed by Node.
    [Theory]
    [InlineData(
        "const a = { b: [] }; a.b.push(a); const c = clone(a); log(c !== a, c.b[0] === c, c.b !== a.b);",
        "true true true"
    )]
    [InlineData(
        "const m = new Map(); m.set('self', m); m.set(m, 1); const c = clone(m); log(c.get('self') === c, c.get(c));",
        "true 1"
    )]
    [InlineData("const s = new Set(); s.add(s); const c = clone(s); log(c.has(c), c.size);", "true 1")]
    [InlineData("const e = new Error('x'); e.cause = e; const c = clone(e); log(c.cause === c, c !== e);", "true true")]
    [InlineData(
        "const o = {}; o.e = new Error('x', { cause: o }); const c = clone(o); log(c.e.cause === c, c.e.message);",
        "true x"
    )]
    [InlineData(
        "const a = { n: 1 }, b = { a }; a.b = b; const [x, y] = clone([a, b]); log(x.b === y, y.a === x, x.n);",
        "true true 1"
    )]
    [InlineData("const o = { get g() { return o; } }; const c = clone(o); log(c.g === c);", "true")]
    [InlineData(
        "const a = [1]; a[3] = a; a.k = a; const c = clone(a); log(c[3] === c, c.k === c, c.length, 2 in c);",
        "true true 4 false"
    )]
    [InlineData("const o = {}; o.o = o; o.f = () => 1; try { clone(o); } catch (e) { log(e.name); }", "DataCloneError")]
    [InlineData("const o = { get a() { delete o.b; return 1; }, b: 2 }; log(Object.keys(clone(o)));", "a")]
    [InlineData(
        "(function () { try { clone(arguments); } catch (e) { log(e.name, e.message); } })(1);",
        "DataCloneError Failed to execute 'structuredClone' on 'Window': #<Object> could not be cloned."
    )]
    public void A_clone_keeps_cycles(string source, string expected) =>
        Assert.Equal([expected], Js.Lines($"const clone = structuredClone, log = (...a) => console.log(a.join(' ')); {source}"));

    [Fact]
    public void Bindings_and_forwarded_calls_do_not_nest()
    {
        Assert.Equal(
            "1 390 7",
            OnSmallStack(() =>
                Js.Output(
                    """
                    let one = () => 1;
                    for (let i = 0; i < 20000; i++) one = one.bind();
                    function down(n) { return n ? down.apply(null, [n - 1]) + 1 : 0; }
                    let through = Function.prototype.call, seven = () => 7;
                    for (let i = 0; i < 1000; i++) through = through.bind(Function.prototype.call);
                    console.log(one(), down(390), through(seven));
                    """
                )
            )
        );
    }

    // A callback made with bind is a built-in called by a built-in, with no script between them.
    [Fact]
    public void Built_ins_that_call_each_other_nest_to_a_cap()
    {
        Assert.Equal(
            ["200 ran", "300 RangeError: Maximum call stack size exceeded", "20000 RangeError: Maximum call stack size exceeded"],
            Js.Lines(
                """
                for (const depth of [200, 300, 20000]) {
                  let result = "", f = () => { result = "ran"; };
                  for (let i = 0; i < depth; i++) f = [].forEach.bind([1], f);
                  try { f(); } catch (e) { result = e; }
                  console.log(depth, String(result));
                }
                """
            )
        );
    }

    // A pattern is read when little stack may be left.
    [Fact]
    public void A_nested_pattern_read_deep_in_calls_ends_in_an_error()
    {
        List<string> lines = OnSmallStack(() =>
            Js.Lines(
                """
                const seen = new Set();
                for (let depth = 0; depth < 300; depth += 10) {
                  let f = RegExp.bind(null, "(?:a|".repeat(200) + depth + ")*".repeat(200));
                  for (let i = 0; i < depth; i++) f = [].forEach.bind([1], f);
                  try { f(); } catch (e) { seen.add(e.name); }
                }
                console.log([...seen].sort().join());
                """
            )
        );
        Assert.Equal(["RangeError,SyntaxError"], lines);
    }

    // glibc may give a thread the larger stack of one that ended, so StackSize is only the least it has.
    [Fact]
    public void The_native_stack_left_is_measured()
    {
        Assert.Equal(
            (true, false, true),
            OnSmallStack(() => (NativeStack.Has(128 * 1024), NativeStack.Has(256 * 1024 * 1024), NativeStack.Has(0)))
        );
    }

    [Fact]
    public void Constructors_nest_without_the_native_stack()
    {
        Assert.Equal(
            "390 391",
            Js.Output(
                """
                class Base { constructor() { Base.made = (Base.made || 0) + 1; } }
                class Node extends Base { constructor(depth) { super(); this.child = depth ? new Node(depth - 1) : null; } }
                let depth = 0;
                for (let node = new Node(390); node.child; node = node.child) depth++;
                console.log(depth, Base.made);
                """
            )
        );
    }

    // The deepest script the parser accepts compiles, and runs or throws, on a 512 KiB stack in Debug.
    [Theory]
    [InlineData("", "(", ")", "")]
    [InlineData("", "[", "]", "")]
    [InlineData("", "[...", "]", "")]
    [InlineData("", "({a:", "})", "")]
    [InlineData("", "({...", "})", "")]
    [InlineData("", "{", "}", "")]
    [InlineData("", "if (1) ", "", "")]
    [InlineData("", "try {", "} finally {}", "")]
    [InlineData("", "for (const v of [1]) ", "", "")]
    [InlineData("", "for (const [v] of [[1]]) {", "}", "")]
    [InlineData("", "`${", "}`", "")]
    [InlineData("", "(() => {", "})()", "")]
    [InlineData("", "(() => ", ")()", "")]
    [InlineData("", "class A { m() {", "} }", "")]
    [InlineData("", "(class extends ", " {})", "")]
    [InlineData("", "x = ", "", "")]
    [InlineData("", "!", "", "")]
    [InlineData("", "1 ? ", " : 0", "")]
    [InlineData("var ", "[", "]", " = []")]
    [InlineData("var ", "{a:", "}", " = {}")]
    [InlineData("var ", "{a:", " = {}}", " = {}")]
    [InlineData("(function (", "[", "]", ") {})([])")]
    [InlineData("", "[", "]", " = []")]
    public void The_deepest_script_compiles_on_a_small_stack(string prefix, string open, string close, string suffix)
    {
        string? deepest = null;
        for (int levels = 1; levels <= ScriptLimits.Default.MaxNesting; levels++)
        {
            string source = "var x = null; " + prefix + ScriptLimitsTests.Nest(open, close, levels) + suffix;
            if (ScriptParser.Parse(source).Error is not null)
                break;
            deepest = source;
        }
        Assert.True(deepest is not null, "no level parses");
        ScriptError? error = OnSmallStack(() => new ScriptEngine().Evaluate(deepest!).Error);
        Assert.True(error is null or { Kind: ScriptErrorKind.Exception, Name: "TypeError" }, error?.ToString());
    }

    // A thread's first question is answered by looking, also when nothing is asked for besides what .NET needs.
    [Fact]
    public void The_stack_is_checked_from_the_first_call()
    {
        Assert.InRange(OnSmallStack(() => Depth(0)), 1, 2 * StackSize / 8192);

        static unsafe int Depth(int depth)
        {
            if (!NativeStack.Has(0))
                return depth;
            byte* used = stackalloc byte[8192];
            used[0] = (byte)depth;
            return Depth(depth + 1) + (used[0] - (byte)depth);
        }
    }

    // Callbacks that only compute are called without the interpreter's loop, and nest no deeper for it.
    [Fact]
    public void Recursion_through_a_hot_callback_ends_in_a_range_error()
    {
        List<string> lines = OnSmallStack(() =>
            Js.Lines(
                "var n = 0; const o = { get x() { return n++ < 0 || [1].map(f)[0]; } }; const f = () => o.x;"
                    + "for (let i = 0; i < 100; i++) try { n = 0; f(); } catch (e) { if (i === 99) console.log(e.name, n > 20 && n <= 64); }"
            )
        );
        Assert.Equal(["RangeError true"], lines);
    }

    private static T OnSmallStack<T>(Func<T> run)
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
            throw new InvalidOperationException("The script failed on the small stack.", failure);
        return result;
    }
}
