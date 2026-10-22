namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

/// <summary>A hand-written miniature of the game's script shapes: player_common with its ismastersim split and a
/// helper that sorts after it, the Health component, beefalo, spear, wilson, the mod environment builders, TUNING and
/// STRINGS. No game code.</summary>
internal static class DstMiniCorpus
{
    public const string PlayerCommon = """
        local function MakePlayerCharacter(name, customprefabs, customassets, common_postinit, master_postinit, starting_inventory)
            local function fn()
                local inst = CreateEntity()

                inst.entity:AddTransform()
                inst.entity:AddAnimState()
                inst.entity:AddSoundEmitter()
                inst.entity:AddNetwork()

                inst.AnimState:SetBank("wilson")
                inst.AnimState:PlayAnimation("idle")

                inst:AddTag("player")
                inst:AddComponent("talker")

                if common_postinit ~= nil then
                    common_postinit(inst)
                end

                inst.entity:SetPristine()

                if not TheWorld.ismastersim then
                    return inst
                end

                inst:AddComponent("locomotor")
                inst:AddComponent("combat")
                inst:AddComponent("health")
                inst:AddComponent("hunger")
                inst:AddComponent("sanity")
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

    public const string StandardComponents = """
        --- Makes a character burnable and lets fire spread from it.
        function MakeMediumBurnableCharacter(inst, sym, offset)
            inst:AddComponent("burnable")
            inst:AddComponent("propagator")
        end
        """;

    public const string EntityScriptFile = """
        EntityScript = Class(function(self, entity)
            self.entity = entity
            self.components = {}
        end)

        --- Adds the named component to this entity and returns it.
        function EntityScript:AddComponent(name)
        end

        function EntityScript:ListenForEvent(event, fn, source)
        end

        function EntityScript:PushEvent(event, data)
        end

        function EntityScript:DoTaskInTime(time, fn, ...)
        end

        function EntityScript:AddTag(tag)
        end

        function EntityScript:HasTag(tag)
        end

        function EntityScript:GetPosition()
        end
        """;

    public const string Health = """
        local Health = Class(function(self, inst)
            self.inst = inst
            self.maxhealth = 100
            self.currenthealth = 100
        end)

        --- Sets the maximum health and refills to it.
        function Health:SetMaxHealth(amount)
            self.maxhealth = amount
        end

        function Health:DoDelta(amount, overtime, cause, ignore_invincible, afflicter, ignore_absorb)
        end

        function Health:GetPercent()
        end

        return Health
        """;

    public const string Beefalo = """
        local function beefalo()
            local inst = CreateEntity()

            inst.entity:AddTransform()
            inst.entity:AddAnimState()

            inst.AnimState:SetBank("beefalo")
            inst.AnimState:PlayAnimation("idle_loop", true)

            inst:AddTag("beefalo")

            if not TheWorld.ismastersim then
                return inst
            end

            inst:AddComponent("combat")
            inst:AddComponent("health")
            inst:AddComponent("rideable")
            inst:AddComponent("domesticatable")
            inst:ListenForEvent("attacked", function(inst, data) end)

            return inst
        end

        return Prefab("beefalo", beefalo)
        """;

    public const string Spear = """
        local function fn()
            local inst = CreateEntity()
            inst.entity:AddTransform()
            inst.entity:AddAnimState()
            inst.AnimState:SetBank("spear")
            inst.AnimState:PlayAnimation("idle")
            inst:AddComponent("weapon")
            inst:AddComponent("inventoryitem")
            return inst
        end

        return Prefab("spear", fn)
        """;

    public const string Wilson = """
        local MakePlayerCharacter = require("prefabs/player_common")

        local function common_postinit(inst)
            inst:AddTag("wilson")
        end

        local function master_postinit(inst)
            inst.components.health:SetMaxHealth(150)
        end

        return MakePlayerCharacter("wilson", {}, {}, common_postinit, master_postinit)
        """;

    public const string Mods = """
        function CreateEnvironment(modname, isworldgen, isfrontend)
            local modutil = require("modutil")
            local env =
            {
                pairs = pairs,
                TUNING = TUNING,
                GLOBAL = _G,
                modname = modname,
            }
            env.env = env
            env.modimport = function(modulename)
            end
            modutil.InsertPostInitFunctions(env, isworldgen, isfrontend)
            return env
        end
        """;

    public const string ModUtil = """
        local function InsertPostInitFunctions(env, isworldgen, isfrontend)
            env.AddPrefabPostInit = function(prefab, fn)
            end
            env.AddPrefabPostInitAny = function(fn)
            end
            env.AddPlayerPostInit = function(fn)
            end
            env.AddComponentPostInit = function(component, fn)
            end
            env.AddClassPostConstruct = function(package, fn)
            end
        end

        return { InsertPostInitFunctions = InsertPostInitFunctions }
        """;

    public const string Tuning = """
        TUNING = {}

        function Tune(overrides)
            TUNING =
            {
                WILSON_HEALTH = 150,
                SPEAR_DAMAGE = 34,
                BEEFALO_HEALTH = 1000,
            }
        end
        """;

    public const string Strings = """
        STRINGS =
        {
            NAMES =
            {
                SPEAR = "Spear",
                BEEFALO = "Beefalo",
            },
            CHARACTERS =
            {
                GENERIC = { DESCRIBE = { SPEAR = "Pointy." } },
            },
        }
        """;

    public const string ModCharacter = """
        local MakePlayerCharacter = require "prefabs/player_common"

        local common_postinit = function(inst)
            inst:AddTag("esctemplate")
        end

        local master_postinit = function(inst)
            inst.soundsname = "willow"
        end

        return MakePlayerCharacter("esctemplate", {}, {}, common_postinit, master_postinit)
        """;

    public const string ModCharge = """
        local Charge = Class(function(self, inst)
            self.inst = inst
            self.max = 10
        end)

        function Charge:Use()
        end

        return Charge
        """;

    public static IReadOnlyList<DstScriptFile> Files { get; } =
    [
        new("prefabs/player_common", PlayerCommon),
        new("standardcomponents", StandardComponents),
        new("entityscript", EntityScriptFile),
        new("components/health", Health),
        new("components/combat", Component("Combat", "SetDefaultDamage", "damage")),
        new("components/hunger", Component("Hunger", "SetMax", "amount")),
        new("components/sanity", Component("Sanity", "SetMax", "amount")),
        new("components/weapon", Component("Weapon", "SetDamage", "dmg")),
        new("components/talker", Component("Talker", "Say", "script")),
        new("components/locomotor", Component("LocoMotor", "SetExternalSpeedMultiplier", "source")),
        new("components/domesticatable", Component("Domesticatable", "SetDomesticated", "domesticated")),
        new("components/rideable", Component("Rideable", "SetSaddle", "saddle")),
        new("components/burnable", Component("Burnable", "Ignite", "immediate")),
        new("components/propagator", Component("Propagator", "SetRange", "range")),
        new("components/inventoryitem", Component("InventoryItem", "SetOnDroppedFn", "fn")),
        new("prefabs/beefalo", Beefalo),
        new("prefabs/spear", Spear),
        new("prefabs/wilson", Wilson),
        new("mods", Mods),
        new("modutil", ModUtil),
        new("tuning", Tuning),
        new("strings", Strings),
    ];

    public static IReadOnlyList<DstScriptFile> ModFiles { get; } =
    [new("prefabs/esctemplate", ModCharacter), new("components/charge", ModCharge)];

    public static string Component(string className, string method, string parameter) =>
        $$"""
            local {{className}} = Class(function(self, inst)
                self.inst = inst
            end)

            function {{className}}:{{method}}({{parameter}})
            end

            return {{className}}
            """;
}
