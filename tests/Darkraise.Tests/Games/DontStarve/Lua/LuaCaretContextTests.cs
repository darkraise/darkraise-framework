namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class LuaCaretContextTests
{
    private static CaretContext? At(string line) => LuaCaretContext.At(line, line.Length);

    [Fact]
    public void MemberChain_AfterADot()
    {
        var context = At("    inst.components.");
        Assert.NotNull(context);
        Assert.Equal(CaretContextKind.Member, context.Kind);
        Assert.Equal("inst", context.Root);
        Assert.Equal(new[] { "components" }, context.Members.Select(m => m.Name));
        Assert.Equal('.', context.Separator);
        Assert.Equal("", context.Prefix);
    }

    [Fact]
    public void MemberChain_AfterAColon_WithAPartialName()
    {
        var context = At("    inst.components.health:SetMax")!;
        Assert.Equal(new[] { "components", "health" }, context.Members.Select(m => m.Name));
        Assert.Equal(':', context.Separator);
        Assert.Equal("SetMax", context.Prefix);
        Assert.Equal("    inst.components.health:".Length, context.PrefixStart);
    }

    [Fact]
    public void MemberChain_ThroughAStringIndex()
    {
        var context = At("inst.components[\"health\"]:")!;
        Assert.Equal("inst", context.Root);
        Assert.Equal(new[] { "components", "health" }, context.Members.Select(m => m.Name));
    }

    [Fact]
    public void MemberChain_ThroughACall()
    {
        var context = At("SpawnPrefab(\"spear\").Transform:")!;
        Assert.Equal("SpawnPrefab", context.Root);
        Assert.True(context.RootIsCall);
        Assert.Equal(new[] { "Transform" }, context.Members.Select(m => m.Name));
    }

    [Theory]
    [InlineData("local x = a..b", "b")]
    [InlineData("    lo", "lo")]
    [InlineData("", "")]
    public void Identifier(string line, string prefix)
    {
        var context = At(line)!;
        Assert.Equal(CaretContextKind.Identifier, context.Kind);
        Assert.Equal(prefix, context.Prefix);
    }

    [Theory]
    [InlineData("local n = 1.")]
    [InlineData("-- inst.")]
    [InlineData("s = [[ inst.")]
    [InlineData("x = 12")]
    public void NoContext(string line) => Assert.Null(At(line));

    [Fact]
    public void ClosedLongComment_IsCode()
    {
        Assert.Equal("inst", At("--[[ c ]] inst.")!.Root);
    }

    [Fact]
    public void String_InACallArgument()
    {
        var context = At("    inst:AddComponent(\"he")!;
        Assert.Equal(CaretContextKind.String, context.Kind);
        Assert.Equal("AddComponent", context.Function);
        Assert.Equal("he", context.Prefix);
        Assert.Equal("    inst:AddComponent(".Length, context.QuoteColumn);
    }

    [Theory]
    [InlineData("require \"components/he", "require", "components/he")]
    [InlineData("local x = GLOBAL.SpawnPrefab('sp", "SpawnPrefab", "sp")]
    [InlineData("inst.components[\"he", "components[", "he")]
    [InlineData("x = \"inst.", "", "inst.")]
    public void String_FunctionAndTypedText(string line, string function, string typed)
    {
        var context = At(line)!;
        Assert.Equal(CaretContextKind.String, context.Kind);
        Assert.Equal(function, context.Function);
        Assert.Equal(typed, context.Prefix);
    }

    [Fact]
    public void String_AsAListEntry()
    {
        Assert.True(At("    \"esctemplate")!.AfterListSeparator);
        Assert.True(At("PrefabFiles = { \"a\", \"b")!.AfterListSeparator);
    }

    [Fact]
    public void StdLib_IsLua51()
    {
        Assert.DoesNotContain("goto", LuaStdLib.Keywords);
        Assert.Contains("local", LuaStdLib.Keywords);
        Assert.Equal(new[] { "t" }, LuaStdLib.BaseFunctions["pairs"]);
        Assert.Equal(new[] { "formatstring", "..." }, LuaStdLib.Libraries["string"]["format"]);
        Assert.Null(LuaStdLib.Libraries["math"]["pi"]);
        Assert.Empty(LuaStdLib.Libraries["os"]["clock"]!);
        Assert.Equal(
            new[] { "coroutine", "io", "math", "os", "string", "table" },
            LuaStdLib.Libraries.Keys.Order(StringComparer.Ordinal)
        );
    }
}
