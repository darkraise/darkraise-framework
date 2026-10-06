using Darkraise.Games.SpaceRanger.Quests.Formula;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public sealed class FormulaParserTests
{
    private static FormulaExpression Parsed(string text)
    {
        var result = QuestFormula.Parse(text);
        Assert.Null(result.Error);
        return Assert.IsAssignableFrom<FormulaExpression>(result.Expression);
    }

    private static NumberExpression N(double value) => new(value);

    [Fact]
    public void Multiplication_binds_tighter_than_addition()
    {
        Assert.Equal(
            new BinaryExpression(FormulaTokenKind.Plus, N(2), new BinaryExpression(FormulaTokenKind.Asterisk, N(2), N(2))),
            Parsed("2 + 2 * 2")
        );
    }

    [Fact]
    public void Div_binds_tighter_than_multiplication()
    {
        Assert.Equal(
            new BinaryExpression(FormulaTokenKind.Asterisk, new BinaryExpression(FormulaTokenKind.Div, N(10), N(3)), N(3)),
            Parsed("10 div 3 * 3")
        );
    }

    [Fact]
    public void A_keyword_may_touch_a_number()
    {
        Assert.Equal(new BinaryExpression(FormulaTokenKind.Mod, new ParameterExpression(0), N(1000)), Parsed("[p1] mod1000"));
    }

    [Fact]
    public void Numbers_allow_inner_spaces_and_a_decimal_comma()
    {
        Assert.Equal(new BinaryExpression(FormulaTokenKind.Plus, N(10000), N(100)), Parsed("10 000 + 1 00"));
        Assert.Equal(N(0.05), Parsed("0,05"));
        Assert.Equal(N(10), Parsed("10."));
    }

    [Fact]
    public void Unary_minus_applies_to_a_primary()
    {
        Assert.Equal(
            new BinaryExpression(FormulaTokenKind.Asterisk, new NegateExpression(N(4)), new NegateExpression(N(3))),
            Parsed("-4 * -3")
        );
    }

    [Fact]
    public void Brackets_hold_a_parameter_or_ranges()
    {
        Assert.Equal(new ParameterExpression(11), Parsed("[p12]"));

        var range = Assert.IsType<RangeExpression>(Parsed("[1;3;6..9]"));
        Assert.Equal(3, range.Ranges.Count);
        Assert.Null(range.Ranges[0].To);
        Assert.Equal(N(9), range.Ranges[2].To);
    }

    [Fact]
    public void To_and_in_parse_at_their_levels()
    {
        Assert.Equal(
            new BinaryExpression(FormulaTokenKind.In, N(2), new BinaryExpression(FormulaTokenKind.To, N(2), N(3))),
            Parsed("2 in 2 to 3")
        );
    }

    [Fact]
    public void Line_breaks_are_spaces()
    {
        Assert.Equal(new BinaryExpression(FormulaTokenKind.Plus, N(1), N(1)), Parsed(" 1 \n + \r\n 1"));
    }

    [Theory]
    [InlineData("2+", 2)]
    [InlineData("2 + 2 {", 6)]
    [InlineData("-", 1)]
    [InlineData("-3..", 2)]
    [InlineData("Кек", 0)]
    [InlineData("%", 0)]
    [InlineData("2%4", 1)]
    [InlineData("2 div ", 6)]
    [InlineData(" div 54", 1)]
    [InlineData("#", 0)]
    [InlineData("[pp]", 1)]
    [InlineData("[p1sss] + 2", 1)]
    [InlineData("[p99999999999]", 1)]
    [InlineData("(1 + 2", 6)]
    [InlineData("[p1", 3)]
    public void Rejects_bad_formulas_with_a_position(string text, int position)
    {
        var result = QuestFormula.Parse(text);

        Assert.Null(result.Expression);
        Assert.NotNull(result.Error);
        Assert.Equal(position, result.Error.Position);
    }
}
