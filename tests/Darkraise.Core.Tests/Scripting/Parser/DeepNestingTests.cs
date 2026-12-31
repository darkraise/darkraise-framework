using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;
using Darkraise.Tests.Scripting.Vm;

namespace Darkraise.Tests.Scripting.Parser;

// D6 and D10: a script nested to ScriptLimits.MaxNesting is read by a thread with a 512 KiB stack in Debug, and one level
// more is a limit error, never a stack overflow.
[Trait("Category", "Webview")]
public sealed class DeepNestingTests
{
    private const int StackSize = 512 * 1024;

    public static TheoryData<string, string> Shapes =>
        new()
        {
            { "(", ")" },
            { "[", "]" },
            { "({a:", "})" },
            { "{", "}" },
            { "if (a) ", "" },
            { "while (a) ", "" },
            { "try {", "} finally {}" },
            { "!", "" },
            { "a = ", "" },
            { "a ? b : ", "" },
            { "f(", ")" },
            { "new A(", ")" },
            { "(function (p) {", "})" },
            { "(async (p) => {", "})" },
            { "() => ", "" },
            { "`${", "}`" },
            { "class A { m() {", "} }" },
            { "a.b(() => {", "})" },
            { "a ** ", "" },
            { "a + (", ")" },
        };

    private static ParseResult OnSmallStack(string source) => OnSmallStack(() => ScriptParser.Parse(source));

    private static T OnSmallStack<T>(Func<T> read)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = read();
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
            throw new InvalidOperationException("The parse failed on the small stack.", failure);
        return result;
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_deepest_script_parses_on_a_512_KiB_stack_and_one_level_more_is_refused(string open, string close)
    {
        int deepest = 0;
        for (int levels = 1; levels <= ScriptLimits.Default.MaxNesting + 1; levels++)
        {
            string source = ScriptLimitsTests.Nest(open, close, levels);
            if (ScriptParser.Parse(source).Error is null)
                deepest = levels;
            else
                break;
        }

        ParseResult fits = OnSmallStack(ScriptLimitsTests.Nest(open, close, deepest));
        Assert.Null(fits.Error);
        // A nested function costs four or five tree levels (statement, function, body, call), so 25 fit.
        Assert.True(deepest >= 20, $"only {deepest} levels parse");
        Assert.InRange(fits.Program!.Height, 1, ScriptLimits.Default.MaxNesting);

        ParseResult refused = OnSmallStack(ScriptLimitsTests.Nest(open, close, deepest + 1));
        Assert.Equal(ScriptErrorKind.Limit, refused.Error?.Kind);
    }

    [Theory]
    [InlineData("var ", "[", "]", " = a")]
    [InlineData("var ", "{a:", "}", " = a")]
    [InlineData("function f(", "[", "]", ") {}")]
    [InlineData("", "[", "]", " = a")]
    [InlineData("(", "{a:", "}", ") => 1")]
    public void The_deepest_pattern_parses_on_a_512_KiB_stack(string prefix, string open, string close, string suffix)
    {
        int deepest = 0;
        for (int levels = 1; levels <= ScriptLimits.Default.MaxNesting + 1; levels++)
        {
            if (ScriptParser.Parse(prefix + ScriptLimitsTests.Nest(open, close, levels) + suffix).Error is null)
                deepest = levels;
            else
                break;
        }
        Assert.True(deepest > 60, $"only {deepest} levels parse");

        ParseResult fits = OnSmallStack(prefix + ScriptLimitsTests.Nest(open, close, deepest) + suffix);
        Assert.Null(fits.Error);
        ParseResult refused = OnSmallStack(prefix + ScriptLimitsTests.Nest(open, close, deepest + 1) + suffix);
        Assert.Equal(ScriptErrorKind.Limit, refused.Error?.Kind);
    }

    // Whatever thread reads it, and the compiler and the interpreter take it from there.
    [Theory]
    [InlineData("x = ", "(", ")", 1000)]
    [InlineData("x = ", "f(", ")", 500)]
    [InlineData("x = ", "1 + (", ")", 500)]
    [InlineData("", "(function () {", "})()", 200)]
    public void A_deep_script_runs_from_a_512_KiB_stack(string prefix, string open, string close, int levels)
    {
        string deep = "var x = 1; function f(v) { return v; } " + prefix + ScriptLimitsTests.Nest(open, close, levels);
        Assert.Null(OnSmallStack(() => new ScriptEngine().Evaluate(deep)).Error);
        ScriptCode? code = OnSmallStack(() =>
            ScriptCode.Read(deep, null, ScriptLimits.Default, TimeSpan.FromMinutes(1), CancellationToken.None)
        );
        Assert.Null(code!.Error);
        Assert.Null(OnSmallStack(() => new ScriptEngine().Run(code)).Error);
    }

    [Theory]
    [InlineData("eval(text)")]
    [InlineData("(0, eval)(text)")]
    [InlineData("Function(text)()")]
    [InlineData("(function () { let own = 2; return eval(text + ' + own') })()")]
    public void A_deep_text_that_a_script_runs_is_read_from_a_512_KiB_stack(string call)
    {
        string text = ScriptLimitsTests.Nest("(", ")", 900);
        ScriptResult result = OnSmallStack(() => TextCode.Engine().Evaluate($"var x = 1, text = '{text}'; {call}; 'ran'"));
        Assert.Null(result.Error);
        Assert.Equal("ran", result.Value.ToString());
    }

    [Fact]
    public void Ten_thousand_levels_are_refused_without_recursing_past_the_cap()
    {
        foreach ((string open, string close) in new[] { ("(", ")"), ("[", "]"), ("{", "}"), ("!", ""), ("`${", "}`") })
        {
            ParseResult result = OnSmallStack(ScriptLimitsTests.Nest(open, close, 10_000));
            Assert.Equal(ScriptErrorKind.Limit, result.Error?.Kind);
        }
    }
}
