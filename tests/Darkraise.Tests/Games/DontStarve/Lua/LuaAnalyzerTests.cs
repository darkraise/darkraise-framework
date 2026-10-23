namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class LuaAnalyzerTests
{
    private const string PlayerCommon = """
        local function MakePlayerCharacter(name, customprefabs, customassets, common_postinit, master_postinit)
            local function fn()
                local inst = CreateEntity()
                inst.entity:AddTransform()
                inst:AddComponent("talker")
                if common_postinit ~= nil then
                    common_postinit(inst)
                end
                if not TheWorld.ismastersim then
                    return inst
                end
                inst:AddComponent("health")
                MakeMediumBurnableCharacter(inst, "torso")
                if master_postinit ~= nil then
                    master_postinit(inst)
                end
                return inst
            end
            return Prefab(name, fn, customassets, customprefabs)
        end
        return MakePlayerCharacter
        """;

    private static LuaFileAnalysis Analyze(string text, string path = "prefabs/test") => LuaAnalyzer.Analyze(text, path);

    private static FunctionValue Fn(LuaFileAnalysis analysis, string name) => analysis.Functions.Single(f => f.Name == name);

    private static List<string> Components(IEnumerable<EntityEvent> events) =>
        events.Where(e => e.Kind == EntityEventKind.Component).Select(e => e.Name).ToList();

    private static EntityEvent Included(FunctionValue fn, int parameter) =>
        Assert.Single(fn.Bindings[parameter].Value.Entity!.Events);

    [Fact]
    public void PlainPrefab_AccumulatesComponentsPartsAndFieldsInOrder()
    {
        var analysis = Analyze(
            """
            local function fn()
                local inst = CreateEntity()
                inst.entity:AddTransform()
                inst.entity:AddAnimState()
                inst:AddComponent("weapon")
                inst:AddComponent("inventoryitem")
                inst.damage = 10
                return inst
            end
            return Prefab("spear", fn)
            """
        );
        var fn = Fn(analysis, "fn");
        var events = fn.Returns.Entity!.Events;
        Assert.Equal(new[] { "weapon", "inventoryitem" }, Components(events));
        Assert.Equal(new[] { "Transform", "AnimState" }, events.Where(e => e.Kind == EntityEventKind.Part).Select(e => e.Name));
        Assert.Contains(events, e => e.Kind == EntityEventKind.Field && e.Name == "damage");
        var registration = Assert.Single(analysis.Main.Prefabs);
        Assert.Equal("spear", registration.Name);
        Assert.Same(fn, registration.Constructor);
        Assert.Contains("spear", analysis.Harvest.PrefabNames);
        Assert.Contains("AnimState", analysis.Harvest.EngineParts);
        Assert.All(events.Where(e => e.Kind == EntityEventKind.Component), e => Assert.Equal("prefabs/test", e.Origin));
    }

    [Fact]
    public void ServerSplit_MarksEverythingAddedAfterItServerOnly()
    {
        var analysis = Analyze(
            """
            local function fn()
                local inst = CreateEntity()
                inst:AddComponent("talker")
                if not TheWorld.ismastersim then
                    return inst
                end
                inst:AddComponent("health")
                return inst
            end
            """
        );
        var events = Fn(analysis, "fn").Returns.Entity!.Events;
        Assert.False(events.Single(e => e.Name == "talker").ServerOnly);
        Assert.True(events.Single(e => e.Name == "health").ServerOnly);
    }

    [Fact]
    public void Factory_RecordsEachCallbackCallWithTheStateAtThatCall()
    {
        var analysis = Analyze(PlayerCommon, "prefabs/player_common");
        var factory = analysis.Export.Function!;
        Assert.Equal("MakePlayerCharacter", factory.Name);
        var common = factory.ParamCalls.Single(c => c.Parameter == 3).State;
        Assert.Equal(new[] { "talker" }, Components(common));
        var master = factory.ParamCalls.Single(c => c.Parameter == 4).State;
        Assert.True(master.Single(e => e.Name == "health").ServerOnly);
        Assert.Contains(
            master,
            e => e.Kind == EntityEventKind.ApplyRef && e.Name == "G:MakeMediumBurnableCharacter" && e.ServerOnly
        );
        var registration = Assert.Single(factory.Prefabs);
        Assert.Null(registration.Name);
        Assert.Equal(0, registration.NameParameter);
        Assert.Equal(ValueKind.Entity, registration.Constructor.Returns.Kind);
    }

    [Fact]
    public void FactoryCall_BindsTheCallbacksToTheFactorysCalls()
    {
        var analysis = Analyze(
            """
            local MakePlayerCharacter = require "prefabs/player_common"
            local common_postinit = function(inst) end
            local master_postinit = function(inst) end
            return MakePlayerCharacter("esc", {}, {}, common_postinit, master_postinit)
            """
        );
        foreach (var (name, index) in new[] { ("common_postinit", 3), ("master_postinit", 4) })
        {
            var fn = Fn(analysis, name);
            Assert.Equal(BindingRank.Factory, fn.Bindings[0].Rank);
            var include = Included(fn, 0);
            Assert.Equal(EntityEventKind.IncludeParamCall, include.Kind);
            Assert.Equal("M:prefabs/player_common", include.Name);
            Assert.Equal(index, include.Index);
        }
        var site = Assert.Single(analysis.CallSites);
        Assert.Equal("M:prefabs/player_common", site.CalleeKey);
        Assert.Equal("esc", site.Arguments[0].Name);
        Assert.Contains("prefabs/player_common", analysis.Harvest.Requires);
    }

    [Fact]
    public void Hooks_BindTheirFunctions()
    {
        var analysis = Analyze(
            """
            AddPrefabPostInit("beefalo", function(inst) end)
            AddComponentPostInit("health", function(self, inst) end)
            AddPlayerPostInit(function(inst) end)
            AddClassPostConstruct("widgets/statusdisplays", function(self) end)
            """,
            "modmain"
        );
        var fns = analysis.Functions;
        Assert.Equal(4, fns.Count);
        var prefab = Included(fns[0], 0);
        Assert.Equal((EntityEventKind.IncludePrefab, "beefalo"), (prefab.Kind, prefab.Name));
        Assert.Equal(BindingRank.Declared, fns[0].Bindings[0].Rank);
        Assert.Equal((ValueKind.Component, "health"), (fns[1].Bindings[0].Value.Kind, fns[1].Bindings[0].Value.Name));
        Assert.Equal(ValueKind.Entity, fns[1].Bindings[1].Value.Kind);
        Assert.Equal(EntityEventKind.IncludePlayer, Included(fns[2], 0).Kind);
        Assert.Equal(
            (ValueKind.Module, "widgets/statusdisplays"),
            (fns[3].Bindings[0].Value.Kind, fns[3].Bindings[0].Value.Name)
        );
    }

    [Fact]
    public void ComponentFile_DefinesItsClass()
    {
        var analysis = Analyze(
            """
            --- A charge you can spend.
            local Charge = Class(function(self, inst)
                self.inst = inst
                self.max = 10
            end)

            --- Spends one charge.
            function Charge:Use()
            end

            return Charge
            """,
            "components/charge"
        );
        var cls = analysis.Export.Class!;
        Assert.Equal("Charge", cls.Name);
        Assert.Equal("A charge you can spend.", cls.Doc);
        Assert.Equal(new[] { "inst", "max" }, cls.Fields);
        var use = cls.Methods["Use"];
        Assert.Equal("Spends one charge.", use.Doc);
        Assert.Equal(new[] { "self" }, use.Parameters);
        Assert.Same(cls, use.Bindings[0].Value.Class);
        Assert.Equal(BindingRank.Generic, cls.Constructor!.Bindings[1].Rank);
        Assert.Same(cls, cls.Constructor.Bindings[0].Value.Class);
    }

    [Fact]
    public void Callbacks_GetThePrefabsEntityInItsFinalState()
    {
        var analysis = Analyze(
            """
            local function OnAttacked(inst, data)
            end
            local function onequip(inst, owner)
            end
            local function fn()
                local inst = CreateEntity()
                inst:ListenForEvent("attacked", OnAttacked)
                inst:AddComponent("equippable")
                inst.components.equippable:SetOnEquip(onequip)
                inst:AddComponent("weapon")
                return inst
            end
            """
        );
        var entity = Fn(analysis, "fn").Returns.Entity!;
        foreach (string name in new[] { "OnAttacked", "onequip" })
        {
            var callback = Fn(analysis, name);
            Assert.Equal(BindingRank.Callback, callback.Bindings[0].Rank);
            var include = Included(callback, 0);
            Assert.Same(entity, include.Source);
            Assert.Equal(-1, include.Count);
        }
        Assert.Contains("weapon", Components(entity.Events));
        Assert.Contains("attacked", analysis.Harvest.Events);
    }

    [Fact]
    public void InstParameter_DefaultsToAGenericEntity()
    {
        var helper = Fn(Analyze("local function helper(inst) end"), "helper");
        Assert.Equal(BindingRank.Generic, helper.Bindings[0].Rank);
        Assert.Equal(ValueKind.Entity, helper.Bindings[0].Value.Kind);
    }

    [Fact]
    public void Helpers_AppendApplyEventsAndKeepTheirOwnSummary()
    {
        var analysis = Analyze(
            """
            local fns = require("prefabs/shared")
            local function local_helper(inst)
                inst:AddComponent("lootdropper")
            end
            local function fn()
                local inst = CreateEntity()
                MakeSmallBurnable(inst)
                local_helper(inst)
                fns.MakeShiny(inst)
                return inst
            end
            """
        );
        var events = Fn(analysis, "fn").Returns.Entity!.Events;
        Assert.Contains(events, e => e.Kind == EntityEventKind.ApplyRef && e.Name == "G:MakeSmallBurnable" && e.Index == 0);
        Assert.Contains(events, e => e.Kind == EntityEventKind.ApplyLocal && e.Function!.Name == "local_helper");
        Assert.Contains(events, e => e.Kind == EntityEventKind.ApplyRef && e.Name == "M:prefabs/shared#MakeShiny");
        Assert.Equal(new[] { "lootdropper" }, Components(Fn(analysis, "local_helper").ParamEntities[0].Events));
    }

    [Fact]
    public void SharedConstructor_ReturnsItsEntityToTheCaller()
    {
        var analysis = Analyze(
            """
            local function common()
                local inst = CreateEntity()
                inst:AddComponent("inspectable")
                return inst
            end
            local function fn()
                local inst = common()
                inst:AddComponent("weapon")
                return inst
            end
            """
        );
        var events = Fn(analysis, "fn").Returns.Entity!.Events;
        Assert.Equal(EntityEventKind.IncludeEntity, events[0].Kind);
        Assert.Equal(new[] { "inspectable" }, Components(events[0].Source!.Events));
        Assert.Equal(new[] { "weapon" }, Components(events));
    }

    [Fact]
    public void GlobalsAndModuleTables_AreRecorded()
    {
        var analysis = Analyze(
            """
            function MakeSmallBurnable(inst)
                inst:AddComponent("burnable")
            end
            local fns = {}
            function fns.A(inst) end
            fns.B = function(inst) end
            return fns
            """,
            "standardcomponents"
        );
        var global = analysis.Globals["MakeSmallBurnable"].Function!;
        Assert.Equal("G:MakeSmallBurnable", global.Key);
        Assert.Equal(new[] { "burnable" }, Components(global.ParamEntities[0].Events));
        Assert.Equal(new[] { "A", "B" }, analysis.Export.Table!.Fields.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Harvest_CollectsKeyTreesTagsEngineCallsAndTheModEnvironment()
    {
        var analysis = Analyze(
            """
            TUNING = { SPEAR_DAMAGE = 34, NESTED = { A = 1 } }
            STRINGS = { NAMES = { SPEAR = "Spear" } }
            STRINGS.NAMES.BEEFALO = "Beefalo"
            function CreateEnvironment(modname)
                local env = { pairs = pairs, GLOBAL = _G }
                env.modimport = function(modulename) end
                return env
            end
            local function fn()
                local inst = CreateEntity()
                inst:AddTag("sharp")
                inst.AnimState:SetBank("spear")
                inst.AnimState:SetBank("spear2")
                inst.AnimState:PlayAnimation("idle", true)
            end
            """,
            "mods"
        );
        var harvest = analysis.Harvest;
        Assert.Contains("SPEAR_DAMAGE", harvest.Tuning.Children.Keys);
        Assert.Contains("A", harvest.Tuning.Children["NESTED"].Children.Keys);
        Assert.Equal(new[] { "BEEFALO", "SPEAR" }, harvest.Strings.Children["NAMES"].Children.Keys);
        Assert.Null(harvest.ModEnvironment["pairs"]);
        Assert.Null(harvest.ModEnvironment["GLOBAL"]);
        Assert.Equal(new[] { "modulename" }, harvest.ModEnvironment["modimport"]);
        Assert.Contains("sharp", harvest.Tags);
        Assert.Equal(2, harvest.EngineCalls["AnimState"]["SetBank"].Uses);
        Assert.Contains(2, harvest.EngineCalls["AnimState"]["PlayAnimation"].ArgumentCounts);
    }

    [Fact]
    public void Modimport_IsRecorded()
    {
        Assert.Equal(new[] { "scripts/postinits.lua" }, Analyze("modimport(\"scripts/postinits.lua\")", "modmain").ModImports);
    }

    [Fact]
    public void Doc_IsTheStandaloneCommentBlockDirectlyAbove()
    {
        var analysis = Analyze(
            """
            local Health = Class(function(self, inst) end)

            -- Sets the maximum health
            -- and refills to it.
            function Health:SetMaxHealth(amount)
            end

            local x = 1 -- not a doc
            function Health:DoDelta(amount)
            end
            return Health
            """,
            "components/health"
        );
        var cls = analysis.Export.Class!;
        Assert.Equal("Sets the maximum health\nand refills to it.", cls.Methods["SetMaxHealth"].Doc);
        Assert.Null(cls.Methods["DoDelta"].Doc);
        Assert.Equal(new[] { "self", "amount" }, cls.Methods["SetMaxHealth"].Parameters);
    }

    [Fact]
    public void Probe_SeesTheStatementsBeforeTheEnd_InTheInnermostOpenBlock()
    {
        var chunk = LuaParser.Parse(
            "local inst = CreateEntity()\ninst:AddComponent(\"weapon\")\nlocal h = inst.components.health\nif inst then\n    local inner = 1\n"
        );
        var walker = new LuaFileWalker("prefabs/x", chunk.Comments, keepScopes: true);
        var visible = walker.RunProbe(chunk, new Scope(null)).Visible().ToDictionary(v => v.Name, v => v.Value);
        Assert.Contains("inner", visible.Keys);
        Assert.Equal((ValueKind.Component, "health"), (visible["h"].Kind, visible["h"].Name));
        Assert.Equal(new[] { "weapon" }, Components(visible["inst"].Entity!.Events));
    }

    [Fact]
    public void Probe_StartsFromTheInitialScope()
    {
        var initial = new Scope(null);
        initial.Declare("self", LuaValue.Text("bound"));
        var chunk = LuaParser.Parse("local x = 1\n");
        var visible = new LuaFileWalker("components/x", chunk.Comments, keepScopes: true).RunProbe(chunk, initial).Visible();
        Assert.Contains(visible, v => v.Name == "self" && v.Value.Name == "bound");
        Assert.Contains(visible, v => v.Name == "x");
    }

    [Fact]
    public void Lines_AreKeptForTheEditor_AndDroppedForTheCorpus()
    {
        Assert.Equal(new[] { "a = 1", "b = 2" }, LuaAnalyzer.Analyze("a = 1\r\nb = 2", "x").Lines);
        Assert.Empty(LuaAnalyzer.Analyze("a = 1\nb = 2", "x", keepScopes: false).Lines);
    }

    [Fact]
    public void Analyze_FromParsedText_MatchesTheTextOverload_AndLeavesTheTreeReusable()
    {
        const string text = "local M = {}\nfunction M.f(a)\nend\nfunction g(b, c)\nend\nreturn M\n";
        var parsed = LuaParsedText.Parse(text);
        var fromText = LuaAnalyzer.Analyze(text, "util");
        var first = LuaAnalyzer.Analyze(parsed, "util");
        var second = LuaAnalyzer.Analyze(parsed, "util");

        Assert.Same(text, parsed.Text);
        Assert.Equal(7, parsed.LineCount);
        Assert.Equal(LuaAnalyzer.SplitLines(text), parsed.Lines);
        foreach (var analysis in new[] { first, second })
        {
            Assert.Equal(fromText.Lines, analysis.Lines);
            Assert.Equal(fromText.ErrorCount, analysis.ErrorCount);
            Assert.Equal(
                fromText.Globals.Keys.Order(StringComparer.Ordinal),
                analysis.Globals.Keys.Order(StringComparer.Ordinal)
            );
            Assert.Equal(
                fromText.Functions.Select(f => (f.Name, f.Line, f.EndLine, f.Parameters.Count)),
                analysis.Functions.Select(f => (f.Name, f.Line, f.EndLine, f.Parameters.Count))
            );
            Assert.Equal(new[] { "f" }, analysis.Export.Table!.Fields.Keys);
        }
        Assert.NotSame(first.Main, second.Main);
    }

    [Fact]
    public void OpenLongBracketLevel_ReportsTheLevelTheTextEndsInside()
    {
        Assert.Equal(-1, LuaAnalyzer.OpenLongBracketLevel("local a = 1\n"));
        Assert.Equal(0, LuaAnalyzer.OpenLongBracketLevel("--[[ open\nstill open\n"));
        Assert.Equal(2, LuaAnalyzer.OpenLongBracketLevel("local s = [==[ text\n"));
        Assert.Equal(-1, LuaAnalyzer.OpenLongBracketLevel("--[[ closed ]] local b\n"));
    }

    private static int LineOf(string text, string needle) =>
        Array.FindIndex(LuaAnalyzer.SplitLines(text), l => l.Contains(needle, StringComparison.Ordinal));

    [Fact]
    public void PrefabRegistrations_AndCallSites_KeepTheLineOfTheirCall()
    {
        var item = LuaAnalyzer.Analyze("local function fn()\nend\n\nreturn Prefab(\"myitem\", fn)\n", "prefabs/myitem");
        Assert.Equal(3, Assert.Single(item.Main.Prefabs).Line);

        var factory = LuaAnalyzer.Analyze(DstMiniCorpus.PlayerCommon, "prefabs/player_common");
        var make = factory.Functions.Single(f => f.Name == "MakePlayerCharacter");
        Assert.Equal(LineOf(DstMiniCorpus.PlayerCommon, "return Prefab(name"), Assert.Single(make.Prefabs).Line);

        var wilson = LuaAnalyzer.Analyze(DstMiniCorpus.Wilson, "prefabs/wilson");
        Assert.Equal(
            LineOf(DstMiniCorpus.Wilson, "return MakePlayerCharacter("),
            Assert.Single(wilson.CallSites, s => s.CalleeKey == "M:prefabs/player_common").Line
        );
    }
}
