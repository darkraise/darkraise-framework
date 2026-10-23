namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstQuoteTriggerTests
{
    private static bool Opens(params string[] lines) =>
        DstCompletionEngine.ShouldOpenOnQuote(
            new DstEditorRequest
            {
                LineCount = lines.Length,
                GetLine = i => lines[i],
                Line = lines.Length - 1,
                Column = lines[^1].Length,
            }
        );

    [Fact]
    public void BlockCommentSpanningLines_Rejects()
    {
        Assert.False(Opens("--[[ disabled", "    inst:AddComponent(\""));
        Assert.False(Opens("local x = 1 --[==[", "    ]] still inside", "    inst:AddComponent(\""));
        Assert.False(Opens("--[[", "    inst:AddComponent(\" ]]"));
    }

    [Fact]
    public void LongStringSpanningLines_Rejects()
    {
        Assert.False(Opens("local s = [[", "    inst:AddComponent(\""));
        Assert.False(Opens("local s = [=[", "", "    ]] inst:AddComponent(\""));
    }

    [Fact]
    public void CodeAfterAClosedBlockComment_StillOpens()
    {
        Assert.True(Opens("--[[ disabled", "    old()", "]]", "    inst:AddComponent(\""));
        Assert.True(Opens("--[[ disabled", "]] inst:AddComponent(\""));
        Assert.True(Opens("local s = [==[", "]=] ]==] inst:AddComponent(\""));
        Assert.True(Opens("--[[ a", "-- ]] inst:AddComponent(\""));
    }

    [Fact]
    public void SingleLine_Unchanged()
    {
        Assert.True(Opens("    inst:AddComponent(\""));
        Assert.True(Opens("--[[ a ]] inst:AddComponent(\""));
        Assert.True(Opens("-- a comment", "    inst:AddComponent(\""));
        Assert.False(Opens("    -- inst:AddComponent(\""));
        Assert.False(Opens("    --[[ inst:AddComponent(\""));
        Assert.False(Opens("    print(\""));
        Assert.False(Opens("local s = [[ x ]] .. [[ inst:AddComponent(\""));
    }
}
