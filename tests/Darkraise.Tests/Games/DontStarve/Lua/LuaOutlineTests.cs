namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.Globalization;
using Darkraise.Games.DontStarve.Lua;

public class LuaOutlineTests
{
    private static string Render(LuaOutlineSymbol symbol) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{symbol.Kind} {symbol.Name}{(symbol.Detail is null ? "" : " " + symbol.Detail)} {symbol.Line}-{symbol.EndLine}"
        ) + (symbol.Children.Count == 0 ? "" : " [" + string.Join(", ", symbol.Children.Select(Render)) + "]");

    private static string[] Outline(string text) => [.. LuaOutline.Build(LuaParsedText.Parse(text)).Select(Render)];

    [Fact]
    public void A5_ClassMethodsDeclaredBelowIt_AreItsChildren_AndItSpansToTheLast()
    {
        const string component = """
            local Charge = Class(function(self, inst)
                self.inst = inst
            end)

            local function helper(x)
            end

            function Charge:Use()
            end

            function Charge.Make(a, b)
            end

            return Charge
            """;
        Assert.Equal(
            new[] { "Class Charge 0-11 [Method Use () 7-8, Function Make (a, b) 10-11]", "Function helper (x) 4-5" },
            Outline(component)
        );
    }

    [Fact]
    public void A6_PrefabFile_ListsItsFunctionAndPrefab()
    {
        const string item = """
            local assets =
            {
                Asset("ANIM", "anim/myitem.zip"),
            }

            local function fn()
                local inst = CreateEntity()
                return inst
            end

            return Prefab("myitem", fn, assets)
            """;
        Assert.Equal(new[] { "Function fn () 5-8", "Prefab Prefab(\"myitem\") 10-10" }, Outline(item));
    }

    [Fact]
    public void A6_CharacterPrefab_ListsItsPostinitsAndMakePlayerCharacter()
    {
        Assert.Equal(
            new[]
            {
                "Function common_postinit (inst) 2-4",
                "Function master_postinit (inst) 6-8",
                "Prefab MakePlayerCharacter(\"esctemplate\") 10-10",
            },
            Outline(DstMiniCorpus.ModCharacter)
        );
    }

    [Fact]
    public void A7_TopLevelCallsWithAFunction_AreCallbacksSpanningTheCall()
    {
        const string modmain = """
            PrefabFiles = { "myitem" }

            local function MakeLoud(inst)
                inst:AddTag("loud")
            end

            AddPrefabPostInit("beefalo", function(inst)
                local function onattacked(inst, data)
                end
                inst:ListenForEvent("attacked", onattacked)
            end)

            AddSimPostInit(function()
            end)

            if GLOBAL.TheNet:GetIsServer() then
                AddComponentPostInit("health", function(self)
                end)
            end
            """;
        Assert.Equal(
            new[]
            {
                "Function MakeLoud (inst) 2-4",
                "Callback AddPrefabPostInit(\"beefalo\") 6-10 [Function onattacked (inst, data) 7-8]",
                "Callback AddSimPostInit() 12-13",
                "Callback AddComponentPostInit(\"health\") 16-17",
            },
            Outline(modmain)
        );
    }

    [Fact]
    public void NestedFunctions_AreChildren_NamesAreAsWritten_AndErrorsAddNothing()
    {
        const string text = """
            local function outer(a)
                local function inner()
                end
                local x = = 1
            end

            local y = = 2

            local M = {}
            function M.f(a, ...)
            end

            function obj:m()
            end
            """;
        Assert.Equal(
            new[] { "Function outer (a) 0-4 [Function inner () 1-2]", "Function M.f (a, ...) 9-10", "Method obj:m () 12-13" },
            Outline(text)
        );
    }

    [Fact]
    public void FileWithNoFunctions_HasAnEmptyOutline()
    {
        Assert.Empty(Outline("name = \"Test\"\napi_version = 10\n"));
    }
}
