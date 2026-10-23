namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class LuaSyntaxCheckTests
{
    private const string UnfinishedComment = "Unfinished long comment: everything after this line is commented out";
    private const string UnfinishedString = "Unfinished long string: everything after this line is part of the string";

    private static IReadOnlyList<LuaProblem> Check(string text) => LuaSyntaxCheck.Check(LuaParsedText.Parse(text));

    [Fact]
    public void A14_RejectedStatement_IsAnErrorWithTheParsersMessage()
    {
        Assert.Equal(
            new[] { new LuaProblem(0, 0, 13, LuaProblemSeverity.Error, "unexpected symbol") },
            Check("local x = = 1\nprint(x)\n")
        );
    }

    [Fact]
    public void A14_ErrorRunningPastItsFirstLine_SpansToThatLinesEnd()
    {
        Assert.Equal(new[] { new LuaProblem(0, 0, 2, LuaProblemSeverity.Error, "')' expected") }, Check("f(\n  1,\n  2\n"));
    }

    [Fact]
    public void A14_FixedText_HasNoProblem()
    {
        Assert.Empty(Check("local x = 1\nprint(x)\n"));
    }

    [Fact]
    public void A41_UnclosedLongComment_IsOneErrorAtItsOpener()
    {
        Assert.Equal(
            new[] { new LuaProblem(1, 0, 9, LuaProblemSeverity.Error, UnfinishedComment) },
            Check("x = 1\n--[[ open\ny = 2\n")
        );
    }

    [Fact]
    public void A41_UnclosedLongString_IsOneErrorAtItsOpener_NotAlsoTheStatementItBreaks()
    {
        Assert.Equal(
            new[] { new LuaProblem(0, 10, 17, LuaProblemSeverity.Error, UnfinishedString) },
            Check("local s = [[ open\nmore\n")
        );
    }

    [Fact]
    public void ErrorsBeforeAnUnfinishedComment_AreKept()
    {
        Assert.Equal(
            new[]
            {
                new LuaProblem(0, 0, 9, LuaProblemSeverity.Error, "'<name>' expected"),
                new LuaProblem(1, 0, 6, LuaProblemSeverity.Error, UnfinishedComment),
            },
            Check("local = 1\n--[[ x")
        );
    }
}
