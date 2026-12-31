using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Tests.Scripting.Parser;

[Trait("Category", "Webview")]
public sealed class ScriptLimitsTests
{
    [Fact]
    public void Defaults_are_the_plans()
    {
        Assert.Equal(16 * 1024 * 1024, ScriptLimits.Default.MaxSourceLength);
        Assert.Equal(1024, ScriptLimits.Default.MaxNesting);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxNesting = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxNesting = 1025 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxSourceLength = 0 });
    }

    [Fact]
    public void A_script_past_the_length_cap_is_refused_whole()
    {
        var limits = new ScriptLimits { MaxSourceLength = 10 };
        Assert.Null(ScriptParser.Parse("var a = 12", limits).Error);
        ScriptError error = ScriptDump.Error("var a = 123", limits);
        Assert.Equal(ScriptErrorKind.Limit, error.Kind);
        Assert.Equal("RangeError", error.Name);
        Assert.Equal("The script is longer than 10 characters", error.Message);
    }

    public static TheoryData<string, string, string> Nestings =>
        new()
        {
            // name, the text opening a level, the text closing it
            { "parentheses", "(", ")" },
            { "arrays", "[", "]" },
            { "objects", "({a:", "})" },
            { "blocks", "{", "}" },
            { "ifs", "if (a) ", "" },
            { "unary", "!", "" },
            { "assignments", "a = ", "" },
            { "conditionals", "a ? b : ", "" },
            { "calls", "f(", ")" },
            { "functions", "(function () {", "})" },
            { "arrows", "() => ", "" },
            { "templates", "`${", "}`" },
            { "exponents", "a ** ", "" },
        };

    [Theory]
    [MemberData(nameof(Nestings))]
    public void Nesting_past_the_cap_is_a_limit_error(string name, string open, string close)
    {
        var limits = new ScriptLimits { MaxNesting = 40 };
        int fits = 0;
        for (int levels = 1; levels <= 60; levels++)
        {
            ParseResult result = ScriptParser.Parse(Nest(open, close, levels), limits);
            if (result.Error is null)
            {
                fits = levels;
                Assert.True(result.Program!.Height <= 40, $"{name}: height {result.Program.Height} at {levels} levels");
                continue;
            }
            Assert.Equal(ScriptErrorKind.Limit, result.Error.Kind);
            Assert.Equal("The script nests deeper than 40 levels", result.Error.Message);
        }
        Assert.InRange(fits, 5, 39);
    }

    internal static string Nest(string open, string close, int levels)
    {
        var text = new StringBuilder();
        for (int i = 0; i < levels; i++)
            text.Append(open);
        text.Append('x');
        for (int i = 0; i < levels; i++)
            text.Append(close);
        return text.ToString();
    }

    [Theory]
    [InlineData("a", " + a")]
    [InlineData("a", ".b")]
    [InlineData("f", "()")]
    [InlineData("a", "[0]")]
    public void Long_left_to_right_chains_count_against_the_cap_by_their_height(string first, string unit)
    {
        ScriptError error = ScriptDump.Error(first + string.Concat(Enumerable.Repeat(unit, 1100)));
        Assert.Equal(ScriptErrorKind.Limit, error.Kind);
        Assert.Null(ScriptParser.Parse(first + string.Concat(Enumerable.Repeat(unit, 1000))).Error);
    }

    [Fact]
    public void Wide_lists_do_not_count_against_the_cap()
    {
        string array = "[" + string.Join(",", Enumerable.Range(0, 100_000)) + "]";
        string statements = string.Concat(Enumerable.Repeat("a = 1;\n", 100_000));
        string template = "`" + string.Concat(Enumerable.Repeat("${a}-", 10_000)) + "`";
        Assert.Null(ScriptParser.Parse(array).Error);
        Assert.Null(ScriptParser.Parse(statements).Error);
        Assert.Null(ScriptParser.Parse(template).Error);
    }

    [Fact]
    public void A_cancelled_parse_throws()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => ScriptParser.Parse("var a = 1", null, cancellation.Token));
    }
}
