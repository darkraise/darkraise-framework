using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;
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
    public void Recursion_through_built_ins_ends_in_a_range_error(string source)
    {
        List<string> lines = OnSmallStack(() =>
            Js.Lines($"var n = 0; try {{ {source} }} catch (e) {{ console.log(e.name, n > 20 && n <= 64); }}")
        );
        Assert.Equal(["RangeError true"], lines);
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
