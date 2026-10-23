namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstHoverSignatureTests
{
    private const string Character = """
        local MakePlayerCharacter = require "prefabs/player_common"

        local function boost(inst, amount)
        end

        local master_postinit = function(inst)
            inst.components.health:SetMaxHealth(150)
            inst:ListenForEvent("attacked", boost)
            MakeMediumBurnableCharacter(inst, "torso")
            local s = string.format("%d", 1)
            boost(inst, 2)
        end

        return MakePlayerCharacter("esctemplate", {}, {}, nil, master_postinit)
        """;

    private static readonly DstApiIndex Game = DstIndexBuilder.Build(DstMiniCorpus.Files);
    private static readonly string[] Lines = LuaAnalyzer.SplitLines(Character);
    private static readonly LuaFileAnalysis Analysis = LuaAnalyzer.Analyze(Character, "prefabs/esctemplate");

    private static (int Line, int Column) Find(string text)
    {
        int line = Array.FindIndex(Lines, l => l.Contains(text, StringComparison.Ordinal));
        return (line, Lines[line].IndexOf(text, StringComparison.Ordinal));
    }

    private static DstEditorRequest At(int line, int column) =>
        new()
        {
            LineCount = Lines.Length,
            GetLine = i => Lines[i],
            Line = line,
            Column = column,
            Analysis = Analysis,
        };

    private static DstHoverResult? Hover(string text, int offset = 1)
    {
        var (line, column) = Find(text);
        return new DstCompletionEngine(Game).Hover(At(line, column + offset));
    }

    // The call found by `text`, whose callee is its first `callee.Length` characters.
    private static DstSignatureResult? Signature(string text, string callee)
    {
        var (line, column) = Find(text);
        return new DstCompletionEngine(Game).Signature(At(line, column + callee.Length + 1), line, column + callee.Length);
    }

    [Fact]
    public void Hover_ComponentMethod_ShowsSignatureSourceAndDoc()
    {
        var hover = Hover("SetMaxHealth");
        Assert.NotNull(hover);
        Assert.Equal("Health:SetMaxHealth(amount)", hover.Title);
        Assert.StartsWith("components/health.lua:", hover.Content, StringComparison.Ordinal);
        Assert.Contains("Sets the maximum health and refills to it.", hover.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_EntityMethod_AndGlobalFunction_AndLocalFunction()
    {
        Assert.Equal("EntityScript:ListenForEvent(event, fn, source)", Hover("ListenForEvent")!.Title);
        var global = Hover("MakeMediumBurnableCharacter")!;
        Assert.Equal("MakeMediumBurnableCharacter(inst, sym, offset)", global.Title);
        Assert.StartsWith("standardcomponents.lua:", global.Content, StringComparison.Ordinal);
        Assert.Equal("boost(inst, amount)", Hover("boost(inst, 2)")!.Title);
        Assert.Equal("string.format(formatstring, ...)", Hover("format")!.Title);
    }

    [Fact]
    public void Hover_OnNothingKnown_IsNull()
    {
        Assert.Null(Hover("s = string", 0));
        Assert.Null(Hover("\"attacked\""));
    }

    [Fact]
    public void Signature_ComponentMethod()
    {
        var help = Signature("SetMaxHealth(", "SetMaxHealth");
        Assert.NotNull(help);
        Assert.Equal("SetMaxHealth(amount)", help.Label);
        Assert.Equal(new[] { "amount" }, help.Parameters);
    }

    [Fact]
    public void Signature_GlobalLocalAndLibraryFunctions()
    {
        Assert.Equal(
            new[] { "inst", "sym", "offset" },
            Signature("MakeMediumBurnableCharacter(", "MakeMediumBurnableCharacter")!.Parameters
        );
        Assert.Equal(new[] { "inst", "amount" }, Signature("boost(inst, 2", "boost")!.Parameters);
        Assert.Equal(new[] { "formatstring", "..." }, Signature("string.format(", "string.format")!.Parameters);
        Assert.Null(Signature("MakePlayerCharacter(\"esc", "MakePlayerCharacter"));
    }

    [Fact]
    public void OpenLongBracketLevelAbove_WhenGiven_ReplacesLexingTheLinesAbove()
    {
        string[] commented = ["--[[ open", "inst"];
        string[] plain = ["x = 1", "inst"];
        var asked = new List<int>();
        DstEditorRequest Request(string[] lines, Func<int, int>? above) =>
            new()
            {
                LineCount = lines.Length,
                GetLine = i => lines[i],
                Line = 1,
                Column = 4,
                OpenLongBracketLevelAbove = above,
            };

        Assert.True(DstCompletionEngine.IsWordlessContext(Request(commented, null)));
        Assert.False(
            DstCompletionEngine.IsWordlessContext(
                Request(
                    commented,
                    line =>
                    {
                        asked.Add(line);
                        return -1;
                    }
                )
            )
        );
        Assert.Equal(new[] { 1 }, asked);
        Assert.True(DstCompletionEngine.IsWordlessContext(Request(plain, _ => 0)));
    }

    [Fact]
    public void AtLine_KeepsTheHostsLongBracketState_AndTakesAColumn()
    {
        Func<int, int> above = _ => -1;
        var request = new DstEditorRequest
        {
            LineCount = 3,
            GetLine = _ => "",
            Line = 0,
            Column = 2,
            OpenLongBracketLevelAbove = above,
        };
        var moved = request.AtLine(2, 5);
        Assert.Equal((2, 5), (moved.Line, moved.Column));
        Assert.Same(above, moved.OpenLongBracketLevelAbove);
        Assert.Equal(0, request.AtLine(1).Column);
    }
}
