namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstCompletionEngineTests
{
    private const string Character = """
        local MakePlayerCharacter = require "prefabs/player_common"

        local common_postinit = function(inst)
            inst:AddTag("esctemplate")
            -- probe:common

        end

        local master_postinit = function(inst)
            inst.soundsname = "willow"
            -- probe:master

        end

        return MakePlayerCharacter("esctemplate", {}, {}, common_postinit, master_postinit)
        """;

    private const string Item = """
        local function OnAttacked(inst, data)
            -- probe:onattacked

        end

        local function fn()
            local inst = CreateEntity()
            inst.entity:AddTransform()
            inst.entity:AddAnimState()
            inst.AnimState:SetBank("spear")
            inst:AddComponent("weapon")
            inst:ListenForEvent("attacked", OnAttacked)
            -- probe:fn

            return inst
        end

        return Prefab("testspear", fn)
        """;

    private const string ModMain = """
        PrefabFiles = {
            "esctemplate",
            -- probe:prefabfiles

        }

        local function MakeLoud(inst)
            inst:AddTag("loud")
        end

        AddPrefabPostInit("beefalo", function(inst)
            -- probe:beefalo

        end)

        AddComponentPostInit("health", function(self)
            -- probe:health

        end)
        """;

    private const string Charge = """
        local Charge = Class(function(self, inst)
            self.inst = inst
            self.max = 10
        end)

        function Charge:Use()
            -- probe:use

        end

        return Charge
        """;

    private static readonly DstApiIndex Game = DstIndexBuilder.Build(DstMiniCorpus.Files);
    private static readonly DstApiIndex Mod = DstIndexBuilder.Build(DstMiniCorpus.ModFiles, Game);

    private static DstEditorRequest Request(string text, string probe, string typed, string path, bool modEnvironment)
    {
        var lines = LuaAnalyzer.SplitLines(text).ToList();
        int line = lines.FindIndex(l => l.Contains("-- probe:" + probe, StringComparison.Ordinal)) + 1;
        lines[line] = typed;
        int start = typed.Length;
        while (start > 0 && (char.IsLetterOrDigit(typed[start - 1]) || typed[start - 1] == '_'))
            start--;
        return new DstEditorRequest
        {
            LineCount = lines.Count,
            GetLine = i => lines[i],
            Line = line,
            Column = typed.Length,
            Prefix = typed[start..],
            Analysis = LuaAnalyzer.Analyze(text, path),
            ModEnvironment = modEnvironment,
        };
    }

    private static List<DstCompletionItem> Complete(
        string text,
        string probe,
        string typed,
        string path = "prefabs/esctemplate",
        bool modEnvironment = false,
        DstApiIndex? index = null
    ) => [.. new DstCompletionEngine(index ?? Mod).Complete(Request(text, probe, typed, path, modEnvironment))];

    private static DstCompletionItem Find(List<DstCompletionItem> items, string label) => items.Single(i => i.Label == label);

    [Fact]
    public void Character_MasterPostinit_PutsThePlayersComponentsFirst()
    {
        var items = Complete(Character, "master", "    inst.components.");
        int firstAbsent = items.FindIndex(i => i.SortGroup == 1);
        foreach (string name in new[] { "health", "hunger", "sanity", "combat" })
        {
            var item = Find(items, name);
            Assert.Equal(0, item.SortGroup);
            Assert.Contains("server only", item.Detail, StringComparison.Ordinal);
        }
        Assert.Equal("prefabs/player_common.lua · server only", Find(items, "health").Detail);
        Assert.Equal(1, Find(items, "weapon").SortGroup);
        Assert.Equal("not added here", Find(items, "weapon").Detail);
        Assert.True(firstAbsent > 0);
    }

    [Fact]
    public void Character_CommonPostinit_HasNoHealthYet()
    {
        var items = Complete(Character, "common", "    inst.components.");
        Assert.Equal(1, Find(items, "health").SortGroup);
        Assert.Equal("not added here", Find(items, "health").Detail);
        Assert.Equal(0, Find(items, "talker").SortGroup);
    }

    [Fact]
    public void PlainPrefab_ListsWhatItsFnAdded()
    {
        var items = Complete(Item, "fn", "    inst.components.", "prefabs/testspear");
        Assert.Equal(0, Find(items, "weapon").SortGroup);
        Assert.Equal("added here", Find(items, "weapon").Detail);
        Assert.Equal(1, Find(items, "health").SortGroup);
        Assert.Equal(0, items[0].SortGroup);
        Assert.All(items, i => Assert.Equal(DstCompletionKind.Field, i.Kind));
    }

    [Fact]
    public void Callback_GetsThePrefabsComponents()
    {
        Assert.Equal(0, Find(Complete(Item, "onattacked", "    inst.components.", "prefabs/testspear"), "weapon").SortGroup);
    }

    [Fact]
    public void PostInit_SeesTheVanillaPrefab()
    {
        var items = Complete(ModMain, "beefalo", "    inst.components.", "modmain", modEnvironment: true);
        Assert.Equal(0, Find(items, "domesticatable").SortGroup);
        Assert.Equal(0, Find(items, "rideable").SortGroup);
    }

    [Fact]
    public void ComponentPostInit_SelfIsTheComponent()
    {
        var labels = Complete(ModMain, "health", "    self:", "modmain", modEnvironment: true).Select(i => i.Label).ToList();
        Assert.Contains("SetMaxHealth", labels);
        Assert.Contains("DoDelta", labels);
    }

    [Fact]
    public void ComponentFile_SelfHasItsMethodsAndFields()
    {
        Assert.Contains("Use", Complete(Charge, "use", "    self:", "components/charge").Select(i => i.Label));
        var fields = Complete(Charge, "use", "    self.", "components/charge").Select(i => i.Label).ToList();
        Assert.Contains("max", fields);
        Assert.Contains("inst", fields);
    }

    [Fact]
    public void ComponentMethods_AreSnippets()
    {
        var item = Find(Complete(Character, "master", "    inst.components.health:"), "SetMaxHealth");
        Assert.Equal(DstCompletionKind.Method, item.Kind);
        Assert.Equal("SetMaxHealth(${1:amount})", item.Snippet);
        Assert.Equal("(amount)", item.Detail);
    }

    [Fact]
    public void EngineObject_ListsHarvestedMethods()
    {
        var items = Complete(Item, "fn", "    inst.AnimState:", "prefabs/testspear");
        Assert.Equal("seen 3×", Find(items, "SetBank").Detail);
        Assert.Contains("PlayAnimation", items.Select(i => i.Label));
    }

    [Fact]
    public void LocalTypedAMomentAgo_IsKnown()
    {
        var request = Request(Item, "fn", "    local h = inst.components.health", "prefabs/testspear", false);
        var lines = Enumerable.Range(0, request.LineCount).Select(request.GetLine).ToList();
        lines.Insert(request.Line + 1, "    h:");
        var typed = new DstEditorRequest
        {
            LineCount = lines.Count,
            GetLine = i => lines[i],
            Line = request.Line + 1,
            Column = 6,
            Analysis = request.Analysis,
        };
        Assert.Contains("SetMaxHealth", new DstCompletionEngine(Mod).Complete(typed).Select(i => i.Label));
    }

    [Fact]
    public void StringArguments_OfferTheirVocabulary_AndReplaceTheWholeTypedText()
    {
        var components = Complete(Item, "fn", "    inst:AddComponent(\"", "prefabs/testspear");
        Assert.Contains("weapon", components.Select(i => i.Label));
        Assert.Contains("charge", components.Select(i => i.Label));
        Assert.All(components, i => Assert.Equal("    inst:AddComponent(\"".Length, i.ReplaceStartColumn));
        Assert.Contains("spear", Complete(Item, "fn", "    SpawnPrefab(\"", "prefabs/testspear").Select(i => i.Label));
        var modules = Complete(Item, "fn", "    local H = require(\"components/he", "prefabs/testspear");
        var health = Assert.Single(modules);
        Assert.Equal("components/health", health.Label);
        Assert.Equal("    local H = require(\"".Length, health.ReplaceStartColumn);
        Assert.Contains("attacked", Complete(Item, "fn", "    inst:ListenForEvent(\"", "prefabs/testspear").Select(i => i.Label));
        Assert.Contains("player", Complete(Item, "fn", "    inst:HasTag(\"", "prefabs/testspear").Select(i => i.Label));
        Assert.Contains(
            "spear",
            Complete(ModMain, "prefabfiles", "    \"", "modmain", modEnvironment: true).Select(i => i.Label)
        );
    }

    [Fact]
    public void Identifiers_LocalsThenEnvironmentThenKeywords()
    {
        var items = Complete(ModMain, "beefalo", "    ", "modmain", modEnvironment: true);
        Assert.Equal(0, Find(items, "inst").SortGroup);
        Assert.Equal(0, Find(items, "MakeLoud").SortGroup);
        Assert.Equal(1, Find(items, "AddPrefabPostInit").SortGroup);
        Assert.Equal("AddPrefabPostInit(${1:prefab}, ${2:fn})", Find(items, "AddPrefabPostInit").Snippet);
        Assert.Equal(2, Find(items, "local").SortGroup);
        Assert.Equal(2, Find(items, "ipairs").SortGroup);
        Assert.DoesNotContain("MakeMediumBurnableCharacter", items.Select(i => i.Label));
        var outside = Complete(Item, "fn", "    Make", "prefabs/testspear");
        Assert.Equal(1, Find(outside, "MakeMediumBurnableCharacter").SortGroup);
    }

    [Fact]
    public void GlobalTables_ListTheirKeys()
    {
        Assert.Contains("WILSON_HEALTH", Complete(Item, "fn", "    local x = TUNING.", "prefabs/testspear").Select(i => i.Label));
        Assert.Contains("SPEAR", Complete(Item, "fn", "    local x = STRINGS.NAMES.", "prefabs/testspear").Select(i => i.Label));
        Assert.Contains("format", Complete(Item, "fn", "    local x = string.", "prefabs/testspear").Select(i => i.Label));
        Assert.Contains(
            "EntityScript",
            Complete(ModMain, "beefalo", "    local x = GLOBAL.", "modmain", modEnvironment: true).Select(i => i.Label)
        );
    }

    [Fact]
    public void NoIndex_StillOffersKeywordsTheLibraryAndTheFilesOwnNames()
    {
        var items = Complete(Item, "fn", "    ", "prefabs/testspear", index: DstApiIndex.Empty);
        Assert.Contains("local", items.Select(i => i.Label));
        Assert.Contains("string", items.Select(i => i.Label));
        Assert.Contains("OnAttacked", items.Select(i => i.Label));
        Assert.Equal(
            0,
            Find(Complete(Item, "fn", "    inst.components.", "prefabs/testspear", index: DstApiIndex.Empty), "weapon").SortGroup
        );
    }

    [Fact]
    public void QuoteTrigger_AndContextChecks()
    {
        Assert.True(
            DstCompletionEngine.ShouldOpenOnQuote(Request(Item, "fn", "    inst:AddComponent(\"", "prefabs/testspear", false))
        );
        Assert.False(DstCompletionEngine.ShouldOpenOnQuote(Request(Item, "fn", "    print(\"", "prefabs/testspear", false)));
        Assert.True(DstCompletionEngine.ShouldOpenOnQuote(Request(ModMain, "prefabfiles", "    \"", "modmain", true)));
        Assert.True(DstCompletionEngine.IsMemberOrStringContext("inst.", 5));
        Assert.True(DstCompletionEngine.IsMemberOrStringContext("f(\"a", 4));
        Assert.False(DstCompletionEngine.IsMemberOrStringContext("ins", 3));
    }

    private static DstEditorRequest Lines(params string[] lines) =>
        new()
        {
            LineCount = lines.Length,
            GetLine = i => lines[i],
            Line = lines.Length - 1,
            Column = lines[^1].Length,
        };

    [Fact]
    public void WordlessContext_CoversCommentsAndBracketsOpenedAbove()
    {
        Assert.True(DstCompletionEngine.IsWordlessContext(Lines("--[[ disabled", "    loc")));
        Assert.True(DstCompletionEngine.IsWordlessContext(Lines("local s = [==[", "    ]] still inside", "    loc")));
        Assert.True(DstCompletionEngine.IsWordlessContext(Lines("    -- loc")));
        Assert.True(DstCompletionEngine.IsWordlessContext(Lines("    inst.")));
        Assert.True(DstCompletionEngine.IsWordlessContext(Lines("    f(\"lo")));
        Assert.False(DstCompletionEngine.IsWordlessContext(Lines("    loc")));
        Assert.False(DstCompletionEngine.IsWordlessContext(Lines("--[[ disabled", "]] loc")));
        Assert.False(DstCompletionEngine.IsWordlessContext(Lines("--[[ a ]]", "    loc")));
    }

    private static List<DstCompletionItem> CompleteLines(bool modEnvironment, params string[] lines)
    {
        var request = new DstEditorRequest
        {
            LineCount = lines.Length,
            GetLine = i => lines[i],
            Line = lines.Length - 1,
            Column = lines[^1].Length,
            Analysis = LuaAnalyzer.Analyze(string.Join('\n', lines), "modmain"),
            ModEnvironment = modEnvironment,
        };
        return [.. new DstCompletionEngine(Mod).Complete(request)];
    }

    [Fact]
    public void InsideABlockCommentOpenedAbove_ListsNothing()
    {
        string[] entity = ["local inst = CreateEntity()", "inst:AddComponent(\"weapon\")"];
        Assert.Empty(CompleteLines(false, [.. entity, "--[[ disabled", "inst.components."]));
        Assert.Empty(CompleteLines(true, [.. entity, "--[==[", "AddPre"]));
        Assert.NotEmpty(CompleteLines(false, [.. entity, "inst.components."]));
        Assert.NotEmpty(CompleteLines(true, [.. entity, "--[[ disabled ]]", "AddPre"]));
    }

    [Fact]
    public void CaretPass_IsTimed()
    {
        var engine = new DstCompletionEngine(Mod);
        engine.Complete(Request(Item, "fn", "    inst.components.", "prefabs/testspear", false));
        Assert.True(engine.LastCaretPassMilliseconds > 0);
    }
}
