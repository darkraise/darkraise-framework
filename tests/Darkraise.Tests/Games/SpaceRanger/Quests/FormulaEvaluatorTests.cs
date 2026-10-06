using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Formula;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public sealed class FormulaEvaluatorTests
{
    private static readonly double?[] Params = BuildParams();

    private static double?[] BuildParams()
    {
        var values = new List<double?> { 0, 1, 2, 4, 8, 16, 32, 64, 100 };
        for (int i = 0; i < 100; i++)
            values.Add(i * 2);
        return values.ToArray();
    }

    [Theory]
    [InlineData("2 + 2 * 2", 6)]
    [InlineData("2 +  2 * 2 +2+2", 10)]
    [InlineData("2+(2 *2 +3   )+4", 13)]
    [InlineData("5 + [3..3]*2", 11)]
    [InlineData("10 / 3", 3)]
    [InlineData("-10 / 3", -3)]
    [InlineData("10 / 3 * 3", 10)]
    [InlineData("10 / 2", 5)]
    [InlineData("10 / (-3)", -3)]
    [InlineData("10 / (-4)", -2)]
    [InlineData("-10 / (-4)", 3)]
    [InlineData("10 / 0", 2000000000)]
    [InlineData("-10 / 0", -2000000000)]
    [InlineData("11 / 4", 3)]
    [InlineData("-11 / 4", -3)]
    [InlineData("10 div 3", 3)]
    [InlineData("10 div (-3)", -3)]
    [InlineData("-10 div (-3)", 3)]
    [InlineData("10 div 0", 2000000000)]
    [InlineData("-10 div 0", -2000000000)]
    [InlineData("10 div 3 * 3", 9)]
    [InlineData("11 div 4", 2)]
    [InlineData("-11 div 4", -2)]
    [InlineData("10 mod 3", 1)]
    [InlineData("10 mod (-3)", 1)]
    [InlineData("-10 mod (-3)", -1)]
    [InlineData("10 mod 0", 2000000000)]
    [InlineData("-10 mod 0", -2000000000)]
    [InlineData("2*3", 6)]
    [InlineData(" -3 * (- 3)", 9)]
    [InlineData("4*(-3)", -12)]
    [InlineData("4 * -  3", -12)]
    [InlineData("-4 * -3", 12)]
    [InlineData("-2 + - 2", -4)]
    [InlineData("-6 / -3 * -4", -8)]
    [InlineData("-5", -5)]
    [InlineData("2-10", -8)]
    [InlineData("2 in [1..3]", 1)]
    [InlineData("2 in [3..4]", 0)]
    [InlineData("[3..5] in [1..6]", 1)]
    [InlineData("[3..5] in [7..8]", 0)]
    [InlineData("5 in 5", 1)]
    [InlineData("5 in 6", 0)]
    [InlineData("2 in 2 to 3", 1)]
    [InlineData("2 in 4 to 5", 0)]
    [InlineData("5 in [1..2] to [6..7]", 1)]
    [InlineData("5 in [6..7] to [4..4]", 1)]
    [InlineData("0 in [1..2] to [6..7]", 0)]
    [InlineData("8 in [1..2] to [6..7]", 0)]
    [InlineData("1 > 2", 0)]
    [InlineData("2 >= 2", 1)]
    [InlineData("2 >= 3", 0)]
    [InlineData("2 = 2", 1)]
    [InlineData("3 = 4", 0)]
    [InlineData(" 5 < 1", 0)]
    [InlineData(" 5 <= 4", 0)]
    [InlineData(" 5 <= 5", 1)]
    [InlineData("6 <> 7", 1)]
    [InlineData("6 <> 6", 0)]
    [InlineData("1 and 1+1", 1)]
    [InlineData("1 or 0", 1)]
    [InlineData("10 or 11", 1)]
    [InlineData("0 and 0", 0)]
    [InlineData("3 and 0", 0)]
    [InlineData("0 and 3", 0)]
    [InlineData("0 or 0", 0)]
    [InlineData("0 or 4", 1)]
    [InlineData("2 <> 2", 0)]
    [InlineData("4 <> 5", 1)]
    [InlineData("2 + [p3] * 3", 8)]
    [InlineData("2 + [p4] * 3", 14)]
    [InlineData("[p1]+[p2]*[p3]+[p4]", 6)]
    [InlineData("[p3] in [p2] to [p4]", 1)]
    [InlineData("[p2] in [p3] to [p4]", 0)]
    [InlineData("[-2]", -2)]
    [InlineData("[-3;-3;-3..-3]", -3)]
    [InlineData("0.05*100", 5)]
    [InlineData("100*0.05", 5)]
    [InlineData("10 000 + 1 00", 10100)]
    public void Calculates_the_upstream_table(string text, double expected)
    {
        Assert.Equal(expected, QuestFormula.Calculate(text, Params, new AleaRandom("table")));
    }

    [Theory]
    [InlineData("[p48]+[0..1]*[0..1]*[-1..1]+([p48]=0)*[1..8]", 75, 77)]
    [InlineData("[1..0]", 0, 1)]
    public void Random_formulas_stay_in_their_range(string text, double low, double high)
    {
        // [p48] is 76 in Params, so ([p48]=0) is 0 and the sum is 76 plus -1, 0 or 1.
        var random = new AleaRandom("random");
        for (int i = 0; i < 200; i++)
            Assert.InRange(QuestFormula.Calculate(text, Params, random), low, high);
    }

    [Fact]
    public void Line_breaks_are_spaces()
    {
        Assert.Equal(2, QuestFormula.Calculate(" 1 \n + \r\n 1", [], new AleaRandom("")));
    }

    [Fact]
    public void Calculates_the_codebox_formula()
    {
        const string text =
            "(-(([p4] div 1000) mod 10)*1000*(([p1] div 10)=1)-\n"
            + "            (([p4] div 100) mod 10)*100*(([p1] div 10)=2)-\n"
            + "            (([p4] div 10) mod 10)*10*(([p1] div 10)=3)-(([p4] div 1) mod 10)*1*(([p1] div 10)=4))";

        Assert.Equal(-2, QuestFormula.Calculate(text, [44, 4631, 7584, 3152, 8270, 72], new AleaRandom("")));
    }

    [Fact]
    public void Ranges_pick_only_their_members()
    {
        var random = new AleaRandom("ranges");
        for (int i = 0; i < 2000; i++)
        {
            double a = QuestFormula.Calculate("3 + [4;9;  10..20]", [], random);
            Assert.True(a is 7 or 12 || (a >= 13 && a <= 23), $"{a}");
            double b = QuestFormula.Calculate("3 + [ -20..-10]", [], random);
            Assert.True(b >= -17 && b <= -7, $"{b}");
            double c = QuestFormula.Calculate("3 + [ -10 ..  -12; -3]", [], random);
            Assert.True(c == 0 || (c >= -9 && c <= -7), $"{c}");
        }
    }

    [Fact]
    public void Ranges_pick_evenly()
    {
        var random = new AleaRandom("distribution");
        var counts = new Dictionary<double, int>();
        for (int i = 0; i < 12000; i++)
        {
            double value = QuestFormula.Calculate("3 + [1;3;6..9] - 3", [], random);
            counts[value] = counts.GetValueOrDefault(value) + 1;
        }

        Assert.Equal(new double[] { 1, 3, 6, 7, 8, 9 }, counts.Keys.Order().ToArray());
        Assert.All(counts.Values, count => Assert.InRange(count, 1800, 2200));
    }

    [Theory]
    [InlineData("2+")]
    [InlineData("2 + 2 {")]
    [InlineData("-")]
    [InlineData("-3..")]
    [InlineData("Кек")]
    [InlineData("%")]
    [InlineData("2%4")]
    [InlineData("2 div ")]
    [InlineData(" div 54")]
    [InlineData("#")]
    [InlineData("[pp]")]
    [InlineData("[p1sss] + 2")]
    public void Calculate_throws_on_a_syntax_error(string text)
    {
        Assert.Throws<FormulaSyntaxException>(() => QuestFormula.Calculate(text, [0, 0, 0, 0, 0], new AleaRandom("")));
    }

    [Fact]
    public void A_disabled_or_missing_parameter_throws()
    {
        Assert.Throws<FormulaEvaluationException>(() => QuestFormula.Calculate("[p2]", [0, null], new AleaRandom("")));
        Assert.Throws<FormulaEvaluationException>(() => QuestFormula.Calculate("[p9]", [0], new AleaRandom("")));
        Assert.Throws<FormulaEvaluationException>(() => QuestFormula.Calculate("[p0]", [0], new AleaRandom("")));
    }

    [Fact]
    public void Evaluate_is_unrounded_and_Calculate_rounds_like_javascript()
    {
        var expression = QuestFormula.Parse("10 / 4").Expression!;

        Assert.Equal(2.5, FormulaEvaluator.Evaluate(expression, [], new AleaRandom("")));
        Assert.Equal(3, QuestFormula.Calculate("5 / 2", [], new AleaRandom("")));
        Assert.Equal(-2, QuestFormula.Calculate("-5 / 2", [], new AleaRandom("")));
    }
}
