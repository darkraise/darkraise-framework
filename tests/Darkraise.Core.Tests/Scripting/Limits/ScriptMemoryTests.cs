using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Tests.Scripting.Vm;

namespace Darkraise.Tests.Scripting.Limits;

// D10: what a task allocates and what the scripts hold are capped. The clock stands still, so only memory ends a task.
[Trait("Category", "Webview")]
public sealed class ScriptMemoryTests
{
    private const long MiB = 1024 * 1024;

    private static ScriptEngineOptions Options(long task = 256 * MiB, long live = 512 * MiB, List<string>? lines = null) =>
        new()
        {
            Clock = () => TimeSpan.Zero,
            Limits = new ScriptLimits { MaxTaskAllocation = task, MaxLiveBytes = live },
            Console = (_, text) => lines?.Add(text),
        };

    [Fact]
    public void Defaults_are_the_plans()
    {
        Assert.Equal(256 * MiB, ScriptLimits.Default.MaxTaskAllocation);
        Assert.Equal(512 * MiB, ScriptLimits.Default.MaxLiveBytes);
        Assert.Equal(5_000, ScriptLimits.Default.MaxCallDepth);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxTaskAllocation = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxLiveBytes = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxCallDepth = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxCallDepth = 10_001 });
    }

    // A task may make far more than its cap of things that it lets go of; in a built-in, which may hold what no walk over the
    // heap finds, no more than the cap; and one without an end has an end whether or not its clock moves.
    [Theory]
    [InlineData("for (let i = 0; i < 6000; i++) 'x'.repeat(8192) + i;", null)]
    [InlineData(
        "const all = []; for (let i = 0; i < 6000; i++) all.push('x'.repeat(8192) + i);",
        "The scripts hold more than 32 MiB"
    )]
    [InlineData(
        "[1].forEach(() => { for (let i = 0; i < 6000; i++) 'x'.repeat(8192) + i; });",
        "The script allocated more than 16 MiB in one task"
    )]
    [InlineData("for (;;) [1, 2, 3];", "The script allocated more than 16 MiB in one task")]
    public void What_a_task_lets_go_of_is_given_back(string source, string? error)
    {
        var options = new ScriptEngineOptions
        {
            Clock = () => TimeSpan.Zero,
            Limits = new ScriptLimits { MaxTaskAllocation = 16 * MiB, MaxLiveBytes = 32 * MiB },
        };
        Assert.Equal(error, new ScriptEngine(options).Evaluate(source).Error?.Message);
    }

    // The tree of a text that is read is found by no walk: it counts whole, in a direct eval as in an indirect one.
    [Theory]
    [InlineData("eval(text)")]
    [InlineData("(0, eval)(text)")]
    [InlineData("new Function(text)")]
    public void Reading_the_text_of_an_eval_is_not_given_back(string call)
    {
        ScriptEngine engine = TextCode.Engine(
            limits: new ScriptLimits { MaxTaskAllocation = 16 * MiB },
            clock: () => TimeSpan.Zero
        );
        Assert.Equal(
            "The script allocated more than 16 MiB in one task",
            engine.Evaluate($"var text = 'a;'.repeat(100000); {call}").Error?.Message
        );
        Assert.Null(engine.Evaluate($"text = 'a;'.repeat(1000); var a; {call}").Error);
    }

    // A page can keep the function alone, which must not hide what hangs on its object.
    [Theory]
    [InlineData("new Intl.NumberFormat()", "format")]
    [InlineData("new Intl.DateTimeFormat()", "format")]
    [InlineData("new Intl.Collator()", "compare")]
    public void The_function_of_a_format_does_not_keep_the_format(string made, string getter)
    {
        WeakReference held = Kept(made, getter, out ScriptEngine engine);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(held.IsAlive);
        Assert.Equal("function", engine.Evaluate("typeof kept").Value.ToString());

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference Kept(string made, string getter, out ScriptEngine engine)
        {
            engine = new ScriptEngine(Options());
            Assert.Null(engine.Evaluate($"var f = {made}; var kept = f.{getter};").Error);
            var held = new WeakReference(engine.Realm.GlobalObject.Get("f").ObjectOrNull);
            Assert.Null(engine.Evaluate("f = null;").Error);
            return held;
        }
    }

    // The texts of tagged templates live as long as the script's code: also those of a function inside the one kept, and of
    // one that has ended.
    [Theory]
    [InlineData("var keep = () => () => tag`TEXT`; keep()();")]
    [InlineData("var keep = (() => { tag`TEXT`; return () => 1; })();")]
    public void The_texts_of_templates_count_while_a_function_of_their_script_lives(string script)
    {
        string places = string.Concat(Enumerable.Range(0, 2_000).Select(i => "${" + i + "}abcdefgh"));
        Assert.InRange(
            Live(script.Replace("TEXT", places, StringComparison.Ordinal)) - Live(script),
            2_000 * 2 * Heap.ValueBytes,
            MiB
        );

        static long Live(string script)
        {
            var engine = new ScriptEngine(Options());
            Assert.Null(engine.Evaluate("var tag = () => 1; " + script).Error);
            return engine.Realm.Heap.LiveBytes();
        }
    }

    // Each kind of thing a script can make without end.
    [Theory]
    [InlineData("for (;;) a[a.length] = {};")]
    [InlineData("for (;;) ({ x: 1 });")]
    [InlineData("for (;;) [1, 2, 3];")]
    [InlineData("for (;;) a = [...a, 1, 2, 3];")]
    [InlineData("for (;;) () => a;")]
    [InlineData("function* g() {} for (;;) g();")]
    [InlineData("function* g() { for (;;) yield 1; } for (const x of g()) a.push(x);")]
    [InlineData("const g = (function* () { for (;;) yield 1; })(); for (;;) g.next();")]
    [InlineData("const g = (function* () { yield* { [Symbol.iterator]: () => ({ next: () => ({}) }) }; })(); for (;;) g.next();")]
    [InlineData("const g = (async function* () { await new Promise(() => {}); })(); for (;;) g.next();")]
    [InlineData("const g = (async function* () {})(); g.return(); for (;;) g.next();")]
    [InlineData("for (let i = 0; ; i++) { const k = i; a[0] = () => k; }")]
    [InlineData("for (let i = 0; ; i++) a['k' + i] = i;")]
    [InlineData("for (;;) { class A { m() {} } }")]
    [InlineData("for (;;) (function () { return arguments; })(1, 2, 3);")]
    [InlineData("for (;;) ((...r) => r)(1, 2, 3);")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; for (;;) (s + 'y')[0];")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; for (;;) `${s}${s}`;")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; const e = new Error(s); for (;;) `${e}`[0];")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; const o = { [Symbol.toStringTag]: s }; for (;;) `${o}`[0];")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; for (;;) (class { static get [s]() {} });")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; s = Symbol(s); for (;;) try { null[s]; } catch (e) {}")]
    [InlineData("for (let i = 0; i < 5000; i++) a['k' + i] = i; for (;;) ({ ...a });")]
    [InlineData("for (let i = 0; i < 5000; i++) a['k' + i] = i; for (;;) for (const k in a) ;")]
    [InlineData("var s = 'x'; for (let i = 0; i < 20; i++) s += s; for (const k in s) ;")]
    [InlineData("for (;;) a.push(1);")]
    [InlineData("for (;;) a.unshift(1, 2, 3, 4, 5, 6, 7, 8);")]
    [InlineData("a = Array(2000).fill('abcdefgh'); for (;;) a.join('');")]
    [InlineData("a = Array(2000).fill(12345); for (;;) a.toSorted();")]
    [InlineData("a = Array(2000).fill(1); for (;;) a.concat(a);")]
    [InlineData("a = Array(2000).fill(1); for (;;) Object.entries(a);")]
    [InlineData("a = Array(2000).fill(1); for (;;) (() => 1).apply(null, a);")]
    [InlineData("a = Array(2000).fill(1); for (;;) (() => 1).bind(null, ...a);")]
    [InlineData("for (;;) a.entries();")]
    [InlineData("function f() { /* a comment that makes the text of this function longer */ } for (;;) f.toString();")]
    [InlineData("for (;;) Object.getOwnPropertyDescriptor([1], 0);")]
    [InlineData("Array.from({ length: 1e9 });")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; for (;;) s.toUpperCase();")]
    [InlineData("var s = 'é'; for (let i = 0; i < 16; i++) s += s; for (;;) s.toUpperCase();")]
    [InlineData("var s = 'é'; for (let i = 0; i < 16; i++) s += s; for (;;) s.normalize('NFD');")]
    [InlineData("var s = 'é'; for (let i = 0; i < 16; i++) s += s; for (;;) s.localeCompare(s + 'x');")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; for (;;) s.split('');")]
    [InlineData("var s = 'x'; for (let i = 0; i < 16; i++) s += s; for (;;) s.replaceAll('x', 'yy');")]
    [InlineData("for (;;) 'ab'.repeat(1000);")]
    [InlineData("for (;;) 'x'.padStart(1000);")]
    [InlineData("for (;;) (255.5).toString(2);")]
    [InlineData("for (;;) (1 / 3).toFixed(20);")]
    [InlineData("for (;;) String(1.5);")]
    [InlineData("for (;;) encodeURIComponent('é ü');")]
    [InlineData("a = Array(2000).fill('abcdefgh'); for (;;) JSON.stringify(a);")]
    [InlineData("var t = JSON.stringify(Array(2000).fill({ a: 1 })); for (;;) JSON.parse(t);")]
    [InlineData("a = Array(2000).fill(1); for (;;) structuredClone(a);")]
    [InlineData("for (let i = 0; ; i++) new Set([i, i + 1]);")]
    [InlineData("var m = new Map(); for (let i = 0; ; i++) m.set(i, i);")]
    [InlineData(
        "var s = 'x'; for (let i = 0; i < 16; i++) s += s; 'x'.replace('x', '$`$`'); s.replace('x', '$`'); for (;;) (s + 'x').replace('x', '$`'.repeat(64));"
    )]
    [InlineData("var s = 'é'; for (let i = 0; i < 16; i++) s += s; for (;;) encodeURIComponent(s);")]
    [InlineData("for (;;) JSON.parse('['.repeat(5000) + ']'.repeat(5000));")]
    [InlineData("const m = new Map(), it = m.keys(); for (;;) { m.set(1, 1); m.clear(); }")]
    [InlineData("for (;;) Promise.resolve(1).then(() => {});")]
    [InlineData("for (;;) (async () => { await null; })();")]
    [InlineData("for (;;) Promise.all([1, 2, 3]);")]
    [InlineData("for (;;) new Date(0).toISOString();")]
    [InlineData("for (;;) /(a)(b)?/g.exec('ab');")]
    [InlineData("for (;;) 'a,b,c'.split(/,/);")]
    [InlineData("for (let i = 0; ; i++) new RegExp('a' + i);")]
    [InlineData("var s = 'ab'; for (let i = 0; i < 18; i++) s += s; /(a|b)*$/.test(s);")]
    [InlineData("var s = 'ab'; for (let i = 0; i < 18; i++) s += s; /(?:a|ab)*$/.test(s);")]
    [InlineData("var s = 'a'.repeat(1 << 14); new RegExp('(?:' + '(?=(a))'.repeat(500) + 'a)*').test(s);")]
    [InlineData("/(){1000000}/.test('');")]
    [InlineData("/(?:a?b?c?d?e?f?g?h?){100000}/.test('');")]
    [InlineData("var s = 'x'.repeat(1 << 16); /(?:a?b?c?d?e?f?g?h?x)*$/.test(s);")]
    [InlineData("var s = 'x'.repeat(1 << 18); /^.*$/u.test(s);")]
    [InlineData("var s = 'x'.repeat(1 << 18); /^[\\D\\W]*$/.test(s);")]
    [InlineData("var s = 'x'.repeat(1 << 13); /(?:\\b\\b\\b\\b\\b\\b\\b\\bx)*$/.test(s);")]
    [InlineData("var s = 'a'.repeat(1 << 15); /(a)(?:\\1\\1\\1\\1\\1\\1\\1\\1a)*$/.test(s);")]
    [InlineData("var s = 'a'.repeat(4000); for (;;) for (const m of s.matchAll(/(?=(a+))/g));")]
    [InlineData("var s = 'a'.repeat(2048); for (;;) for (const m of s.matchAll(/(?=(a)+)/g));")]
    [InlineData("for (;;) (1234.5).toLocaleString('en-US', { style: 'currency', currency: 'USD' });")]
    [InlineData("const f = new Intl.DateTimeFormat('en-US', { dateStyle: 'full' }); for (;;) f.formatToParts(0);")]
    [InlineData("const f = new Intl.RelativeTimeFormat(); for (;;) f.format(1e300, 'day');")]
    [InlineData("const f = new Intl.ListFormat(), s = 'x'.repeat(1 << 16); f.format(Array(1 << 12).fill(s));")]
    [InlineData("new Intl.ListFormat().format((function* () { for (;;) yield 'x'; })());")]
    public void A_task_past_its_allocation_ends_without_catch_or_finally(string loop)
    {
        var lines = new List<string>();
        var engine = new ScriptEngine(Options(task: 8 * MiB, lines: lines));
        ScriptError? error = engine
            .Evaluate(
                $"var a = [];\ntry {{ {loop} }} catch (e) {{ console.log('caught'); }} finally {{ console.log('finally'); }}"
            )
            .Error;
        Assert.Equal((ScriptErrorKind.Limit, "RangeError", 2), (error?.Kind, error?.Name, error?.Line));
        Assert.Equal("The script allocated more than 8 MiB in one task", error!.Message);
        Assert.Empty(lines);

        // The next task starts from nothing, on the same globals.
        Assert.Null(engine.StoppedBy);
        Assert.Equal("object", engine.Evaluate("for (let i = 0; i < 100; i++) ({ i }); typeof a").Value.ToString());
    }

    [Fact]
    public void A_function_with_a_huge_frame_counts_as_memory()
    {
        string names = string.Join(", ", Enumerable.Range(0, 20_000).Select(i => $"v{i}"));
        ScriptError error = Js.Error(
            $"function f(n) {{ var {names}; return n ? f(n - 1) : 0; }} f(300);",
            Options(live: 32 * MiB)
        );
        Assert.Equal(ScriptErrorKind.Limit, error.Kind);
    }

    [Fact]
    public void Text_built_row_by_row_is_not_copied_at_every_row()
    {
        // 20,000 rows of 200 characters: copied at each step they would take 80 GB.
        const string Rows = "const cell = '<td>0123456789</td>'.length; let row = 'x'; while (row.length < 200) row += 'x';";
        Assert.Equal(
            "4000000 x 4000000",
            Js.Output(
                Rows
                    + "let a = '', b = ''; for (let i = 0; i < 20000; i++) { a += row; b = `${b}${row}`; } console.log(a.length, a[3999999], b.length);",
                Options(task: 64 * MiB)
            )
        );
    }

    [Fact]
    public void Joined_text_reads_as_one_string()
    {
        Assert.Equal(
            "true true 1024 abcabc true 512",
            Js.Output(
                """
                let left = 'abcd', right = '';
                for (let i = 0; i < 8; i++) left += left;
                for (let i = 0; i < 1024; i++) right += 'abcd'[i % 4];
                const keyed = { [left]: 1 };
                let both = (left + right), half = both;
                console.log(left === right, both < both + 'a', both.length / 2, `${both[0]}${both[1]}${both[2]}${half[2044]}${half[2045]}${half[2046]}`, right in keyed, (left + 1 + right).length - both.length + 511);
                """
            )
        );
    }

    // What the scripts still hold stops the engine for good, wherever they hold it.
    [Theory]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held[held.length] = { i };")]
    [InlineData("var held = {}, n = 0", "for (let i = 0; i < 2000; i++) held['key number ' + n++] = i;")]
    [InlineData("var held = null", "for (let i = 0; i < 2000; i++) { const before = held; held = () => before; }")]
    [InlineData(
        "var held = null",
        "class N { constructor(next) { this.next = next; } } for (let i = 0; i < 2000; i++) held = new N(held);"
    )]
    [InlineData("var held = '', n = 0", "for (let i = 0; i < 2000; i++) held += 'a row of the text, number ' + n++;")]
    [InlineData("let held = [], n = 0", "for (let i = 0; i < 2000; i++) held[held.length] = 'item ' + n++;")]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held[held.length] = [i][Symbol.iterator]();")]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held.push((() => 1).bind({ i }, [i], i, i));")]
    [InlineData("var held = []", "held.push(Object.freeze(Array.from({ length: 2000 }, (_, i) => i)));")]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held[held.length] = { get [Symbol('s' + i)]() { return i; } };")]
    [InlineData(
        "var held = [], n = 0",
        "for (let i = 0; i < 20; i++) { let key = 'k' + n++; while (key.length < 10000) key += key; held[held.length] = { [key]: 1 }; }"
    )]
    [InlineData(
        "var held = [], n = 0",
        "for (let i = 0; i < 20; i++) { let key = 'k' + n++; while (key.length < 10000) key += key; held[held.length] = { [Symbol(key)]: 1 }; }"
    )]
    [InlineData(
        "(function () { arguments[Symbol.iterator].held = []; })(); delete Array.prototype.values; delete Array.prototype[Symbol.iterator];",
        "(function () { const { held } = arguments[Symbol.iterator]; for (let i = 0; i < 2000; i++) held[held.length] = { i }; })();"
    )]
    [InlineData("var held = new Map(), n = 0", "for (let i = 0; i < 2000; i++) held.set(n++, { i });")]
    [InlineData("var held = new Set(), n = 0", "for (let i = 0; i < 2000; i++) held.add('item number ' + n++);")]
    [InlineData(
        "var held = new WeakMap(), keys = []",
        "for (let i = 0; i < 2000; i++) { const k = {}; keys.push(k); held.set(k, [i]); }"
    )]
    [InlineData("var held = []", "held.push(JSON.parse('[' + '1,'.repeat(2000) + '1]'));")]
    [InlineData("var held = [], n = 0", "for (let i = 0; i < 2000; i++) held.push(Symbol.for('a registered key ' + n++));")]
    [InlineData("var held = [], m = new Map()", "for (let i = 0; i < 2000; i++) { m.set(i, { i }); held.push(m.values()); }")]
    [InlineData("var m = new Map(), held = m.keys()", "for (let i = 0; i < 2000; i++) { m.set(i, i); m.clear(); }")]
    [InlineData("var n = 0", "for (let i = 0; i < 2000; i++) Promise.resolve([i, n++]).then(() => {});")]
    [InlineData("var n = 0", "for (let i = 0; i < 2000; i++) Promise.reject([i, n++]);")]
    [InlineData(
        "var hold = new Promise(() => {})",
        "for (let i = 0; i < 2000; i++) (async () => { const a = [i, i, i]; await hold; return a; })();"
    )]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held.push((function* () { yield [i]; })());")]
    [InlineData(
        "var held = []",
        "for (let i = 0; i < 2000; i++) { const g = (function* () { const a = [i]; yield a; })(); g.next(); held.push(g); }"
    )]
    [InlineData(
        "var hold = new Promise(() => {})",
        "for (let i = 0; i < 2000; i++) (async function* () { const a = [i]; await hold; return a; })().next();"
    )]
    [InlineData("var g = (async function* () { await new Promise(() => {}); })()", "for (let i = 0; i < 2000; i++) g.next([i]);")]
    [InlineData(
        "var held = []",
        "for (let i = 0; i < 2000; i++) { const g = (async function* () { const a = [i]; await new Promise(() => {}); })(); g.next(); held.push(g); }"
    )]
    [InlineData("var held = [], n = 0", "for (let i = 0; i < 2000; i++) held.push(new RegExp('pattern ' + n++));")]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held.push(new Date(i));")]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held.push(new Intl.NumberFormat());")]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held.push(new Intl.DateTimeFormat().format);")]
    [InlineData("var held = []", "for (let i = 0; i < 2000; i++) held.push(new Intl.Collator().compare);")]
    public void Scripts_that_hold_too_much_stop_the_engine(string first, string task)
    {
        var engine = new ScriptEngine(Options(live: 4 * MiB));
        Assert.Null(engine.Evaluate(first).Error);
        ScriptError? error = null;
        for (int i = 0; i < 1000 && error is null; i++)
            error = engine.Evaluate($"{{ {task} }}").Error;
        Assert.Equal((ScriptErrorKind.Limit, "RangeError"), (error?.Kind, error?.Name));
        Assert.Equal("The scripts hold more than 4 MiB", error!.Message);

        Assert.Same(error, engine.StoppedBy);
        Assert.Same(error, engine.Evaluate("1").Error);
        // What the task was making when it stopped, a list of 2,000 values at most, is no longer held, but a table that grew to
        // twice its size is.
        Assert.InRange(engine.Realm.Heap.LiveBytes(), 4 * MiB - 2 * 2_001 * Heap.ValueBytes, 8 * MiB);
    }

    // What a pattern was translated and built into is held by its RegExp and by the realm's cache of programs.
    [Fact]
    public void A_pattern_holds_what_it_was_built_into()
    {
        long Live(string source)
        {
            var engine = new ScriptEngine(Options());
            Assert.True(engine.Evaluate(source).Succeeded);
            return engine.Realm.Heap.LiveBytes();
        }
        long small = Live("var r = /x/u; r.test('x');");
        Assert.InRange(Live("var r = new RegExp('[\\\\p{L}]', 'u'); r.test('x');") - small, 256 * 1024, 64 * MiB);
        Assert.InRange(Live("new RegExp('[\\\\p{L}]', 'u').test('x');") - small, 256 * 1024, 64 * MiB);
    }

    // .NET joins such characters and alternatives one at a time and copies what it has so far for each: a gigabyte for
    // the longest pattern, counted before it is allocated.
    [Theory]
    [InlineData("'\\\\.'.repeat(30000)", "")]
    [InlineData("'\\\\.{9}'.repeat(10000)", "")]
    [InlineData("'(?:-)'.repeat(12000)", "")]
    [InlineData("'\\u4e00'.repeat(30000)", "i")]
    [InlineData("Array.from({ length: 15000 }, (_, i) => String.fromCharCode(256 + 2 * i)).join('|')", "")]
    [InlineData("Array.from({ length: 15000 }, (_, i) => 'x' + String.fromCharCode(256 + 2 * i)).join('|')", "u")]
    [InlineData("Array.from({ length: 7000 }, (_, i) => `(?:${String.fromCharCode(256 + 2 * i)}|-)`).join('|')", "")]
    [InlineData("Array.from({ length: 15000 }, (_, i) => '|' + String.fromCharCode(256 + 2 * i)).join('|')", "")]
    [InlineData("Array.from({ length: 6000 }, (_, i) => String.fromCharCode(256 + 2 * i) + '\\\\d+').join('|')", "")]
    [InlineData("'-(?=)'.repeat(12000)", "")]
    public void A_pattern_that_takes_too_much_to_build_ends_its_task(string pattern, string flags)
    {
        string source = $"var p = {pattern}; new RegExp(p, '{flags}').test('x');";
        long before = GC.GetAllocatedBytesForCurrentThread();
        ScriptError? error = new ScriptEngine(Options(task: 64 * MiB)).Evaluate(source).Error;

        Assert.Equal(ScriptErrorKind.Limit, error?.Kind);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 128 * MiB);
    }

    [Theory]
    [InlineData("'word'.repeat(15000)", "")]
    [InlineData("Array.from({ length: 9000 }, (_, i) => 'w' + i).join('|')", "")]
    [InlineData("Array.from({ length: 1500 }, (_, i) => String.fromCharCode(19968 + i, 20000 + i)).join('|')", "")]
    [InlineData("'[ab]'.repeat(15000)", "")]
    [InlineData("'\\\\.'.repeat(2000)", "")]
    [InlineData("'.'.repeat(60000)", "iu")]
    [InlineData("'\\\\W'.repeat(20000)", "iu")]
    [InlineData("'[^k]'.repeat(15000)", "iu")]
    public void Long_patterns_of_ordinary_shapes_are_built(string pattern, string flags)
    {
        ScriptEngine engine = new(Options(task: 64 * MiB));

        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Null(engine.Evaluate($"var p = {pattern}; new RegExp(p, '{flags}').test('x');").Error);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 128 * MiB);
    }

    // A match's backtracking memory is kept by the regular expression for the next one, so a global search over a
    // text is charged for the text once, not at each match.
    [Fact]
    public void A_global_search_is_charged_for_its_text_once()
    {
        Assert.Equal(
            "65536",
            Js.Output(
                "var s = 'a'.repeat(1 << 16), n = 0; const r = /(a)/g; while (r.exec(s)) n++; console.log(n);",
                Options(task: 64 * MiB)
            )
        );
    }

    [Fact]
    public void What_only_running_functions_hold_is_measured()
    {
        const string Source = """
            function hold(depth) {
              const mine = [];
              for (let i = 0; i < 1000; i++) mine[i] = { i };
              return depth ? hold(depth - 1) + mine.length : 0;
            }
            """;
        var engine = new ScriptEngine(Options(live: 4 * MiB));
        Assert.True(engine.Evaluate(Source + "hold(5)").Succeeded);
        Assert.Equal(ScriptErrorKind.Limit, engine.Evaluate("hold(50)").Error?.Kind);

        // Also in the frames outside a built-in that called back into script.
        var nested = new ScriptEngine(Options(live: 4 * MiB));
        nested.Evaluate("const o = { get deeper() { return depth-- > 0 ? holdHere() : 0; } }; let depth = 30;");
        nested.Evaluate(
            "function holdHere() { const mine = []; for (let i = 0; i < 1000; i++) mine[i] = { i }; return o.deeper + mine.length; }"
        );
        Assert.Equal(ScriptErrorKind.Limit, nested.Evaluate("holdHere()").Error?.Kind);
    }

    [Fact]
    public void Garbage_is_not_held_against_the_scripts()
    {
        var engine = new ScriptEngine(Options(live: 4 * MiB));
        engine.Evaluate("var last;");
        for (int i = 0; i < 40; i++)
        {
            ScriptError? error = engine
                .Evaluate("{ const temporary = []; for (let i = 0; i < 3000; i++) temporary[i] = { i }; last = temporary; }")
                .Error;
            Assert.True(error is null, $"task {i}: {error}");
        }
        Assert.InRange(engine.Realm.Heap.LiveBytes(), 1, 4 * MiB);
    }

    [Fact]
    public void A_text_in_many_places_is_counted_once()
    {
        var engine = new ScriptEngine(Options());
        engine.Evaluate("var text = 'x'; for (let i = 0; i < 20; i++) text += text; text[0]; var a = [];");
        long one = engine.Realm.Heap.LiveBytes();
        engine.Evaluate("for (let i = 0; i < 10000; i++) a[i] = text;");
        Assert.InRange(engine.Realm.Heap.LiveBytes() - one, 10_000 * 24, MiB);
        Assert.InRange(one, 2 * MiB, 3 * MiB);
    }

    [Fact]
    public void Engines_on_one_thread_count_apart()
    {
        // The outer engine's console callback runs a script of another engine, then goes on counting its own.
        var inner = new ScriptEngine(Options(task: MiB));
        ScriptError? innerError = null;
        var outer = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () => TimeSpan.Zero,
                Limits = new ScriptLimits { MaxTaskAllocation = 8 * MiB },
                Console = (_, _) => innerError = inner.Evaluate("for (;;) ({});").Error,
            }
        );
        Assert.True(outer.Evaluate("console.log(); ({ ok: 1 }).ok").Succeeded);
        Assert.Equal("The script allocated more than 1 MiB in one task", innerError?.Message);
        Assert.Equal("The script allocated more than 8 MiB in one task", outer.Evaluate("for (;;) ({});").Error?.Message);
    }

    // An async function's frame stays while its promise waits, however small it is.
    [Fact]
    public void Functions_that_wait_count_as_memory()
    {
        string locals = string.Join(',', Enumerable.Range(0, 200).Select(i => $"a{i}"));
        string script =
            $"const never = new Promise(() => {{}}); async function f() {{ var {locals}; await never; return a1 }} Array(5000).fill(0).forEach(f);";

        Assert.Equal(ScriptErrorKind.Limit, new ScriptEngine(Options(task: 16 * MiB)).Evaluate(script).Error!.Kind);
        ScriptEngine held = new(Options(live: 16 * MiB));
        held.Evaluate(script);
        Assert.Equal(ScriptErrorKind.Limit, held.StoppedBy!.Kind);
    }

    // A generator that waits inside many try blocks keeps the handler of each.
    [Fact]
    public void The_handlers_of_a_waiting_generator_count()
    {
        const int Blocks = 40;
        string nested =
            string.Concat(Enumerable.Repeat("try {", Blocks))
            + "yield 1;"
            + string.Concat(Enumerable.Repeat("} catch {}", Blocks));
        var engine = new ScriptEngine();
        Assert.Null(engine.Evaluate($"function* g() {{ {nested} }} var held = [];").Error);
        const string Hold = "held = []; for (let i = 0; i < 1000; i++) held.push(g());";
        Assert.Null(engine.Evaluate(Hold).Error);
        long unstarted = engine.Realm.Heap.LiveBytes();
        Assert.Null(engine.Evaluate($"{Hold} for (const i of held) i.next();").Error);
        // Each handler is two numbers and a reference.
        Assert.InRange(engine.Realm.Heap.LiveBytes() - unstarted, 1000 * Blocks * 16, 1000 * Blocks * 48);
    }

    // The frames of a generator the end of its task found running are held by nothing.
    [Theory]
    [InlineData("(function* () { const a = Array(100000).fill(1); for (;;) ; })()")]
    [InlineData("(function* () { const a = Array(100000).fill(1); yield* (function* () { for (;;) ; })(); })()")]
    [InlineData("(async function* () { const a = Array(100000).fill(1); for (;;) ; })()")]
    public void A_generator_its_task_ended_in_is_over(string generator)
    {
        TimeSpan time = TimeSpan.Zero;
        var lines = new List<string>();
        var engine = new ScriptEngine(
            new ScriptEngineOptions { Clock = () => time += TimeSpan.FromMilliseconds(1), Console = (_, text) => lines.Add(text) }
        );
        Assert.Null(engine.Evaluate($"var g = {generator};").Error);
        long before = engine.Realm.Heap.LiveBytes();
        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate("g.next()").Error?.Kind);
        Assert.InRange(engine.Realm.Heap.LiveBytes(), 0, before + 1024);
        engine.Evaluate("Promise.resolve(g.next()).then(r => console.log(r.value, r.done))");
        engine.RunMicrotasks();
        Assert.Equal(["undefined true"], lines);
    }

    // The cap can end a task anywhere: what it leaves behind still has to be right.
    [Fact]
    public void An_object_a_task_left_at_the_cap_still_finds_its_keys()
    {
        for (int cap = 6; cap <= 12; cap++)
        {
            var engine = new ScriptEngine(Options(task: cap * MiB));
            Assert.Equal(
                ScriptErrorKind.Limit,
                engine
                    .Evaluate("var m = {}, n = 0; for (;;) { m['k' + n] = n; if (n >= 3000) delete m['k' + (n - 3000)]; n++; }")
                    .Error!.Kind
            );
            Assert.Equal(
                "0",
                engine
                    .Evaluate("Object.keys(m).filter(k => m[k] !== +k.slice(1)).length + (Object.keys(m).length < 2900 ? 1 : 0)")
                    .Value.ToString()
            );
        }
    }

    [Fact]
    public void A_task_the_cap_ends_leaves_the_whole_call_depth()
    {
        string locals = string.Join(',', Enumerable.Range(0, 3_000).Select(i => $"a{i}"));
        var engine = new ScriptEngine(Options(task: 8 * MiB));
        engine.Evaluate($"function big() {{ var {locals}; }} var d; function deep(n) {{ d = n; deep(n + 1); }}");
        const string Depth = "try { deep(1) } catch (e) {} d";
        string before = engine.Evaluate(Depth).Value.ToString();
        for (int i = 0; i < 5; i++)
        {
            engine.Evaluate(
                "const p = Promise.resolve(); for (let i = 0; i < 3000; i++) p.then(big)"
                    .Replace("const p", $"var p{i}")
                    .Replace("p.then", $"p{i}.then")
            );
            Assert.Equal(ScriptErrorKind.Limit, engine.RunMicrotasks()!.Kind);
        }
        Assert.Equal(before, engine.Evaluate(Depth).Value.ToString());
    }

    // Ten thousand strings, each time through as many operators, were a hundred million copies.
    [Theory]
    [InlineData("--x")]
    [InlineData("&&[\\q{aa|ab}]")]
    public void The_strings_of_a_set_are_not_copied_at_each_operator(string operation)
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions { Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromSeconds(1) } }
        );
        engine.Evaluate(
            "const letters = Array.from({ length: 100 }, (_, i) => String.fromCharCode(0x4e00 + i));"
                + "const strings = 'aa|ab|' + letters.flatMap(a => letters.map(b => a + b)).join('|');"
        );

        ScriptResult result = engine.Evaluate(
            $"new RegExp('^[\\\\q{{' + strings + '}}' + '{operation.Replace("\\", "\\\\")}'.repeat(30000 / {operation.Length}) + ']$', 'v').test('aa')"
        );

        Assert.Null(result.Error);
        Assert.Equal("true", result.Value.ToString());
    }

    // Each script's function holds its own text and a string that was cut out of it.
    [Theory]
    [InlineData("kept.push(function () { return '", true)]
    [InlineData("(function () { return '", false)]
    public void The_code_of_a_script_counts_while_a_function_of_it_is_kept(string start, bool isKept)
    {
        var engine = new ScriptEngine(Options(live: 16 * MiB));
        engine.Evaluate("var kept = []");
        int scripts = 0;
        while (scripts < 200 && engine.StoppedBy is null)
        {
            Assert.True(engine.EvaluateScript($"{start}{new string('x', 100_000)}{scripts}' }})", null).Error is null || isKept);
            scripts++;
        }
        if (isKept)
            Assert.InRange(scripts, 30, 60);
        else
            Assert.Equal(200, scripts);
    }
}
