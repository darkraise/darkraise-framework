using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Tests.Scripting.Vm;

// Two engines whose scripts hold each other's objects: `other` is the second one's global object in the first, and `back` the
// other way round. What either does is held to the limits of one.
[Trait("Category", "Webview")]
public sealed class SharedAgentTests
{
    private const long MiB = 1024 * 1024;

    private static (ScriptEngine First, ScriptEngine Second) Pair(string other, ScriptEngineOptions? options = null)
    {
        var first = new ScriptEngine(options ?? new ScriptEngineOptions { Clock = () => TimeSpan.Zero });
        var second = new ScriptEngine(new ScriptEngineOptions(), first);
        first.Realm.GlobalObject.Add("other", second.Realm.GlobalObject.AsValue());
        second.Realm.GlobalObject.Add("back", first.Realm.GlobalObject.AsValue());
        Assert.Null(second.Evaluate(other).Error);
        return (first, second);
    }

    [Theory]
    [InlineData("x = 'mine'; other.f()", "theirs")]
    [InlineData("other.sloppy() === other", "true")]
    [InlineData("other.f.call(null) + other.add.apply(null, [1, 2]) + other.add.bind(null, 3)(4)", "theirs37")]
    [InlineData("[].map.call(other.list, x => x) instanceof Array && [].slice.call(other.list) instanceof Array", "true")]
    [InlineData("other.Array.prototype.concat.call([1], 2) instanceof other.Array", "true")]
    [InlineData("other.list.map(x => x) instanceof other.Array", "true")]
    [InlineData("let n = 0; for (let i = 0; i < 300; i++) n = other.add(n, 1); n", "300")]
    [InlineData("[3, 1, 2].sort(other.minus).join('')", "123")]
    [InlineData("other.Array === Array || [] instanceof other.Array", "false")]
    [InlineData("Array.isArray(other.list) + ' ' + (other.list instanceof other.Array)", "true true")]
    [InlineData("let sum = 0; for (const i of other.list) sum += i; for (const i of other.count()) sum += i; sum", "12")]
    [InlineData("[...other.count(), ...other.list].join('')", "123123")]
    [InlineData("function* g() { return yield* other.count() } const all = [...g()]; all.join('')", "123")]
    [InlineData(
        "const g = other.count(); g.next(); const r = Object.getPrototypeOf(function* () {}.prototype).return.call(g, 7); r.value + ' ' + g.next().done",
        "7 true"
    )]
    [InlineData("let seen = ''; for (const i of other.count()) { seen += i; break } seen + other.closed", "1true")]
    [InlineData(
        "class B extends other.A { constructor() { super(5) } } const b = new B; b.v + ' ' + (b instanceof other.A)",
        "5 true"
    )]
    [InlineData("class B extends other.A {} new B(...[6]).v + new other.A(1).v + Reflect.construct(other.A, [2]).v", "9")]
    [InlineData("Symbol.for('a') === other.Symbol.for('a') && Symbol.iterator === other.Symbol.iterator", "true")]
    [InlineData("try { other.fails() } catch (e) { e.message + (e instanceof other.Error) }", "theirstrue")]
    [InlineData("new other.Function('return x')()", "theirs")]
    [InlineData("other.eval('x') + (0, other.eval)('typeof own')", "theirsundefined")]
    public void A_function_runs_where_it_was_made(string source, string expected)
    {
        (ScriptEngine first, _) = Pair(
            """
            x = 'theirs';
            closed = false;
            list = [1, 2, 3];
            function f() { return x }
            function sloppy() { return this }
            function add(a, b) { return a + b }
            function minus(a, b) { return a - b }
            function* count() { try { yield 1; yield 2; yield 3 } finally { closed = true } }
            function fails() { throw new Error('theirs') }
            var A = class { constructor(v) { this.v = v } };
            """,
            new ScriptEngineOptions { Clock = () => TimeSpan.Zero, CodeFromText = (_, _) => null }
        );
        // Only the first may be asked whether code may be made of a text; the second has its own word.
        if (source.Contains("eval", StringComparison.Ordinal) || source.Contains("Function(", StringComparison.Ordinal))
        {
            Assert.NotNull(first.Evaluate(source).Error);
            return;
        }

        ScriptResult result = first.Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Value.ToString());
    }

    [Fact]
    public void Promise_jobs_of_both_run_in_the_order_they_came()
    {
        (ScriptEngine first, _) = Pair(
            "async function late(v) { back.log.push('in ' + v); await null; back.log.push('after ' + v); return v }"
                + "async function* stream() { yield 1; yield 2 }",
            null
        );
        Assert.Null(
            first
                .Evaluate(
                    "var log = []; Promise.resolve().then(() => log.push('a')); other.late('x').then(v => log.push('then ' + v));"
                        + "Promise.resolve().then(() => log.push('b'));"
                        + "(async () => { for await (const i of other.stream()) log.push(i); log.push(await other.late('y')) })()"
                )
                .Error
        );

        first.RunMicrotasks();

        Assert.Equal("in x,a,after x,b,then x,1,2,in y,after y,y", first.Evaluate("log.join()").Value.ToString());
    }

    [Theory]
    [InlineData("other.forever()")]
    [InlineData("for (;;) other.nothing()")]
    [InlineData("for (;;) back()")]
    public void The_time_of_a_task_is_that_of_the_first(string source)
    {
        TimeSpan now = TimeSpan.Zero;
        (ScriptEngine first, ScriptEngine second) = Pair(
            "function forever() { for (;;); } function nothing() {}",
            new ScriptEngineOptions { Clock = () => now += TimeSpan.FromMilliseconds(10) }
        );
        first.Evaluate("var mine = 1; function back() { other.nothing() }");

        Assert.Equal(ScriptErrorKind.Timeout, first.Evaluate("try { " + source + " } catch {} finally { mine = 2 }").Error?.Kind);

        Assert.False(first.IsBusy || second.IsBusy);
        Assert.Equal("1", first.Evaluate("mine").Value.ToString());
        Assert.Null(second.Evaluate("nothing()").Error);
    }

    [Fact]
    public void Calls_back_and_forth_have_an_end_that_a_script_can_catch()
    {
        (ScriptEngine first, _) = Pair("function there(n) { return back.here(n + 1) }");
        first.Evaluate("function here(n) { return other.there(n + 1) }");

        ScriptResult result = first.Evaluate("try { here(0) } catch (e) { e.message }");

        Assert.Equal("Maximum call stack size exceeded", result.Value.ToString());
        Assert.Null(first.Evaluate("other.Math.max(1, 2)").Error);
    }

    [Theory]
    [InlineData("other.grow()", "The scripts hold more than 32 MiB")]
    [InlineData("for (let i = 0; i < 64; i++) other.held.push('x'.repeat(1 << 20) + i)", "The scripts hold more than 32 MiB")]
    [InlineData("for (;;) other.waste()", "The script allocated more than 64 MiB in one task")]
    public void Memory_counts_for_one_heap(string source, string message)
    {
        (ScriptEngine first, ScriptEngine second) = Pair(
            "var held = []; function grow() { for (;;) held.push({}) } function waste() { return 'x'.repeat(1 << 16) + held.length }",
            new ScriptEngineOptions
            {
                Clock = () => TimeSpan.Zero,
                Limits = new ScriptLimits { MaxTaskAllocation = 64 * MiB, MaxLiveBytes = 32 * MiB },
            }
        );

        ScriptError? error = first.Evaluate(source).Error;

        Assert.StartsWith(message, error?.Message);
        Assert.Equal(first.StoppedBy, second.StoppedBy);
        Assert.Equal(message.Contains("hold", StringComparison.Ordinal), first.StoppedBy is not null);
    }

    [Fact]
    public void What_is_left_of_one_counts_as_long_as_the_other_holds_a_part_of_it()
    {
        (ScriptEngine first, ScriptEngine second) = Pair(
            "var held = ['y'.repeat(8 << 20) + 1]; held.join(); var box = { f() { return 1 } }; back.kept = box; box.cycle = back;"
        );
        long both = first.Realm.Heap.LiveBytes();
        Assert.InRange(both, 16 * MiB, 24 * MiB);

        second.LeaveAgent();
        first.Evaluate("other = null");
        Assert.InRange(first.Realm.Heap.LiveBytes(), 16 * MiB, both);

        // Not its functions, and nothing else that leads there: only a plain object.
        first.Evaluate("delete kept.f; Object.setPrototypeOf(kept, null)");
        Assert.InRange(first.Realm.Heap.LiveBytes(), 0, 2 * MiB);
    }

    [Fact]
    public void What_a_realm_that_was_left_holds_while_it_runs_is_counted()
    {
        (ScriptEngine first, ScriptEngine second) = Pair(
            "function grow() { const mine = []; for (;;) mine.push({}) }",
            new ScriptEngineOptions
            {
                Clock = () => TimeSpan.Zero,
                Limits = new ScriptLimits { MaxTaskAllocation = 256 * MiB, MaxLiveBytes = 16 * MiB },
            }
        );
        second.LeaveAgent();

        Assert.StartsWith("The scripts hold more than 16 MiB", first.Evaluate("other.grow()").Error?.Message);
    }

    // Whichever of them runs the jobs.
    [Fact]
    public void A_promise_job_is_of_the_realm_that_left_it()
    {
        (ScriptEngine first, _) = Pair("var made; Promise.resolve({ then(resolve) { made = resolve } })");

        Assert.Null(first.RunMicrotasks());

        Assert.Equal(
            "true",
            first.Evaluate("String(Object.getPrototypeOf(other.made) === other.Function.prototype)").Value.ToString()
        );
    }
}
