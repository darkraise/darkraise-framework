namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.Text;
using Darkraise.Games.DontStarve.Lua;

public class LuaNestingLimitTests
{
    private const int Deep = 5000;

    // The UI thread's stack, so a pass here means the editor survives the same file.
    private const int UiStackBytes = 1024 * 1024;

    private static string Repeat(string text, int count) =>
        new StringBuilder(text.Length * count).Insert(0, text, count).ToString();

    public static TheoryData<string> DeeplyNested() =>
        new()
        {
            "x = " + new string('(', Deep) + "1" + new string(')', Deep),
            "x = " + Repeat("{", Deep) + Repeat("}", Deep),
            "x = " + Repeat("not ", Deep) + "y",
            "x = " + Repeat("- ", Deep) + "1",
            "x = " + Repeat("a .. ", Deep) + "a",
            "x = " + Repeat("2 ^ ", Deep) + "2",
            Repeat("do ", Deep) + Repeat("end ", Deep),
            Repeat("if a then ", Deep) + Repeat("end ", Deep),
            Repeat("f(function() ", Deep) + Repeat("end) ", Deep),
            "x = " + Repeat("a[", Deep) + "1" + Repeat("]", Deep),
        };

    public static TheoryData<string> LongChains() =>
        new()
        {
            "x = a" + Repeat(".b", 200_000),
            "x = 1" + Repeat(" + 1", 200_000),
            "f()" + Repeat("()", 100_000),
            "a" + Repeat(":m()", 100_000),
            "x = TUNING" + Repeat("[1]", 100_000),
        };

    private static void OnUiSizedStack(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            },
            UiStackBytes
        );
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException("nested input threw", failure);
    }

    [Theory]
    [MemberData(nameof(DeeplyNested))]
    public void DeepNesting_BecomesAnErrorStatement_NotAStackOverflow(string text)
    {
        LuaChunk? chunk = null;
        OnUiSizedStack(() => chunk = LuaParser.Parse(text));
        Assert.Contains(chunk!.Errors, e => e.Message == "chunk has too many syntax levels");
    }

    [Theory]
    [MemberData(nameof(DeeplyNested))]
    [MemberData(nameof(LongChains))]
    public void DeepInput_IsAnalyzedToTheEnd(string text)
    {
        LuaFileAnalysis? analysis = null;
        OnUiSizedStack(() => analysis = LuaAnalyzer.Analyze(text + "\nlast = 1\n", "modmain"));
        Assert.True(analysis!.Globals.ContainsKey("last"));
    }

    [Fact]
    public void NestingWithinTheLimit_ParsesClean()
    {
        Assert.Empty(LuaParser.Parse("x = " + new string('(', 150) + "1" + new string(')', 150)).Errors);
        Assert.Empty(LuaParser.Parse(Repeat("do ", 150) + Repeat("end ", 150)).Errors);
        Assert.Empty(LuaParser.Parse(Repeat("f(function() ", 60) + Repeat("end) ", 60)).Errors);
    }
}
