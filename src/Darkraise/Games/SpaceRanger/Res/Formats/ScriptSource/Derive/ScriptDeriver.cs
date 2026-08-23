namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Derive;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

public sealed class ScriptDeriveOptions
{
    /// <summary>The name the derived document takes, and therefore the name a recompile will give its
    /// own text table. Normally the file stem.</summary>
    public required string ScriptName { get; init; }

    /// <summary>
    /// The table name the binary's own <c>CT()</c> references carry, which is what the inliner has to
    /// match. Usually equal to <see cref="ScriptName"/>; for the 12 cloned scripts it is the name the
    /// mod was copied from. Defaults to <see cref="ScriptName"/> when they agree.
    /// <para/>
    /// Keeping one name for both is a silent-corruption bug: the inliner's marker would never match,
    /// nothing would inline, no diagnostic would fire, the document would NOT be marked lossy, and the
    /// first save would extract the verbatim CT identifier strings as translatable text.
    /// </summary>
    public string? TableName { get; init; }

    /// <summary>The localisation rows, resolved by the caller. Empty when the script references none.</summary>
    public IReadOnlyList<ScriptTextEntry> Text { get; init; } = [];

    /// <summary>Keep every <c>CT()</c> reference as a reference instead of inlining its text. Chosen by
    /// the caller, which knows before derivation whether the table resolved and whether any referenced
    /// row's text is duplicated — the deriver cannot decide it, because the duplicate test reads a set
    /// the inliner only builds WHILE inlining.</summary>
    public bool PreserveTextReferences { get; init; }
}

public sealed class ScriptDeriveResult
{
    public required ScriptSourceDocument Document { get; init; }

    /// <summary>Everything that could not be recovered faithfully. A non-empty list means recompiling
    /// this document will not reproduce the binary it came from.</summary>
    public required IReadOnlyList<string> Diagnostics { get; init; }
}

/// <summary>
/// Rebuilds an authored source project from a compiled script, for the 134 shipped scripts that ship
/// no source at all.
/// <para/>
/// It creates exactly the links the compiler reads to place a record, and no others. The emitter reads
/// the same link list to decide what CODE to write — a message-to-answer link becomes a <c>DAdd</c>
/// line inside that message's span — so a link added here for graph tidiness silently changes the
/// emitted bytes.
/// </summary>
public static class ScriptDeriver
{
    public static ScriptDeriveResult Derive(ScrScript script, ScriptDeriveOptions options)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(options);

        var structure = ScrTailScanner.Read(script.Tail, script.Version);
        return new Derivation(script, structure, options).Run();
    }

    private sealed class Derivation
    {
        private const string RecordLevel = "    ";

        private readonly ScrScript script;
        private readonly ScrStructure structure;
        private readonly ScriptDeriveOptions options;
        private readonly ScriptSourceDocument document;
        private readonly List<string> diagnostics = [];

        private readonly List<ScriptObject> variables = [];
        private readonly List<ScriptObject> stars = [];
        private readonly List<ScriptObject> planets = [];
        private readonly List<ScriptObject> places = [];
        private readonly List<ScriptObject> items = [];
        private readonly List<ScriptObject> groups = [];
        private readonly List<ScriptObject> states = [];
        private readonly List<ScriptObject> dialogs = [];
        private readonly List<ScriptObject> messages = [];
        private readonly List<ScriptObject> answers = [];

        private int nextRow;

        internal Derivation(ScrScript script, ScrStructure structure, ScriptDeriveOptions options)
        {
            this.script = script;
            this.structure = structure;
            this.options = options;

            document = new ScriptSourceDocument
            {
                FileId = 0x22334455,
                FileVersion = 8,
                ScriptName = options.ScriptName,
                PreserveTextReferences = options.PreserveTextReferences,
            };

            foreach (var entry in options.Text.OrderBy(e => e.Id))
                document.Text.Add(new ScriptTextEntry { Id = entry.Id, Text = entry.Text });
        }

        internal ScriptDeriveResult Run()
        {
            Variables();
            Stars();
            Places();
            Items();
            Groups();
            Quest();

            // Every name-to-id and index-to-object reference is resolved in ONE pass at the end.
            // Resolving inline would read lists that later passes still have to fill: an item held by
            // a group looked up during Items() finds an empty group list, gets no link, and the record
            // is then emitted with an empty container name and no exception.
            References();
            Code();

            return new ScriptDeriveResult { Document = document, Diagnostics = diagnostics };
        }

        private void Variables()
        {
            foreach (var global in script.GlobalVars)
                Variable(global.Name, TypeName(global.Type), InitOf(global), isGlobal: true);

            // The local table is every non-global TVar FIRST, then the names each record writer
            // declares as it goes. Only the leading run is a variable; the rest are the objects created
            // below, and turning them into TVars would double every one of them.
            int declared =
                structure.Stars.Count
                + structure.Stars.Sum(s => s.Planets.Count)
                + structure.Places.Count
                + structure.Items.Count
                + structure.Groups.Count
                + structure.Dialogs.Count;

            int count = structure.LocalVars.Count - declared;
            if (count < 0)
            {
                diagnostics.Add(
                    $"the local table holds {structure.LocalVars.Count} entries but {declared} names are declared by records"
                );
                count = 0;
            }

            for (int i = 0; i < count; i++)
            {
                var local = structure.LocalVars[i];
                Variable(local.Name, TypeName(local.Type), local.Init, isGlobal: false, local.Elements);
            }
        }

        private void Variable(
            string name,
            string type,
            string init,
            bool isGlobal,
            IReadOnlyList<ScrArrayElement>? elements = null
        )
        {
            var node = Add("TVar", name);
            ScriptPayload.SetText(node.Payload, "Var.Type", type);
            ScriptPayload.SetText(node.Payload, "Init", init);
            ScriptPayload.SetBool(node.Payload, "Global", isGlobal);

            // Only written when it carries something. An array of trivial placeholder elements is the
            // corpus norm and the compiler reproduces it from the count alone.
            if (elements is { Count: > 0 } && elements.Any(e => e.Type != ScrVarType.Unknown || e.Name.Length > 0))
            {
                if (elements.Any(e => e.Type == ScrVarType.Array))
                {
                    // ScrArrayElement keeps a nested array's count but not its elements, so nothing here
                    // could reproduce them. No corpus file nests, and saying so beats writing an empty
                    // array over whatever it held.
                    diagnostics.Add($"TVar '{name}': a nested array element cannot be reproduced");
                }

                ScriptPayload.SetText(node.Payload, "Array.Elements", Encode(elements));
            }

            variables.Add(node);
        }

        /// <summary>
        /// <c>name:type:value</c> per element, joined by <c>;</c>. Every corpus element is unnamed and
        /// holds an integer, so neither separator can occur in the parts; a name or value that did
        /// contain one would come back split, which is why <see cref="Decode"/>'s inverse is pinned by a
        /// round-trip test rather than trusted.
        /// </summary>
        private static string Encode(IReadOnlyList<ScrArrayElement> elements) =>
            string.Join(";", elements.Select(e => e.Name + ":" + (int)e.Type + ":" + e.Value));

        /// <summary>The corpus spelling of each variable class, as <c>ScriptCompiler.ToScrVar</c>
        /// switches on it. "Integer" and "String" are the enum's names and appear in no source file.</summary>
        private static string TypeName(ScrVarType type) =>
            type switch
            {
                ScrVarType.Integer => "Int",
                ScrVarType.Dword => "Dword",
                ScrVarType.Float => "Float",
                ScrVarType.String => "Str",
                ScrVarType.Array => "Array",
                _ => "Unknown",
            };

        private static string InitOf(ScrVar variable) =>
            variable.Type == ScrVarType.Array
                ? variable.ArrayCount.ToString(CultureInfo.InvariantCulture)
                : variable.Value switch
                {
                    // "R" for the float, matching ReadLocalVar, so the two paths cannot disagree about
                    // how a double is spelled.
                    double d => d.ToString("R", CultureInfo.InvariantCulture),
                    uint u => ((int)u).ToString(CultureInfo.InvariantCulture),
                    null => string.Empty,
                    var other => Convert.ToString(other, CultureInfo.InvariantCulture) ?? string.Empty,
                };

        private void Stars()
        {
            foreach (var star in structure.Stars)
            {
                var node = Add("TStar", star.Name);

                // The compiler writes "Constellation" MINUS ONE (ScriptCompiler.WriteStars), and the
                // constellation-count scalar is derived from the same biased value, so the payload has
                // to be the stored value plus one or every round trip drifts it down by one.
                ScriptPayload.SetInt(node.Payload, "Constellation", star.Constellation + 1);
                ScriptPayload.SetBool(node.Payload, "NoKling", star.NoKling);
                ScriptPayload.SetBool(node.Payload, "NoComeKling", star.NoComeKling);
                stars.Add(node);

                foreach (var planet in star.Planets)
                {
                    var child = Add("TPlanet", planet.Name);
                    ScriptPayload.SetInt(child.Payload, "Race", (int)planet.Race);
                    ScriptPayload.SetInt(child.Payload, "Owner", (int)planet.Owner);
                    ScriptPayload.SetInt(child.Payload, "Economy", (int)planet.Economy);
                    ScriptPayload.SetInt(child.Payload, "Goverment", (int)planet.Government); // corpus spelling
                    ScriptPayload.SetInt(child.Payload, "RangeMin", planet.RangeMin);
                    ScriptPayload.SetInt(child.Payload, "RangeMax", planet.RangeMax);

                    // Dialog is an OBJECT ID, not a name: ScriptCompiler.ReferencedName reads it with
                    // IntOf and resolves the id to a name at write time. Wired in References().
                    ScriptPayload.SetInt(child.Payload, "Dialog", -1);
                    planets.Add(child);
                    Join(node, child);
                }

                for (int i = 0; i < star.Ships.Count; i++)
                {
                    var ship = star.Ships[i];

                    // The binary stores no ship name, so one is synthesized. Nothing resolves a ship by
                    // name — it is addressed only through its star — so this cannot redirect a
                    // reference the way a wrong star or planet name would.
                    var child = Add("TStarShip", star.Name + "_ship" + i.ToString(CultureInfo.InvariantCulture));
                    ScriptPayload.SetInt(child.Payload, "Count", ship.Count);
                    ScriptPayload.SetInt(child.Payload, "Owner", (int)ship.Owner);
                    ScriptPayload.SetInt(child.Payload, "Ship.Type", (int)ship.Type); // not "Type"
                    ScriptPayload.SetBool(child.Payload, "Player", ship.IsPlayer);
                    ScriptPayload.SetInt(child.Payload, "SpeedMin", ship.SpeedMin);
                    ScriptPayload.SetInt(child.Payload, "SpeedMax", ship.SpeedMax);
                    ScriptPayload.SetInt(child.Payload, "Weapon", ship.Weapon);
                    ScriptPayload.SetInt(child.Payload, "CargoHook", ship.CargoHook);
                    ScriptPayload.SetInt(child.Payload, "EmptySpace", ship.EmptySpace);
                    Statuses(child, ship.Status);
                    ScriptPayload.SetSingle(child.Payload, "StrengthMin", ship.StrengthMin);
                    ScriptPayload.SetSingle(child.Payload, "StrengthMax", ship.StrengthMax);
                    ScriptPayload.SetText(child.Payload, "Ruins", ship.Ruins);
                    Join(node, child);
                }
            }

            // Star links are index-keyed and resolve against the star list, so they can only be wired
            // once every star exists.
            for (int i = 0; i < structure.Stars.Count; i++)
            {
                foreach (var link in structure.Stars[i].Links)
                {
                    if (link.EndStar < 0 || link.EndStar >= stars.Count)
                    {
                        diagnostics.Add(
                            $"TStar '{structure.Stars[i].Name}': jump link names star #{link.EndStar}, which does not exist"
                        );
                        continue;
                    }

                    var edge = Join(stars[i], stars[link.EndStar], "TStarLink");
                    ScriptPayload.SetInt(edge.Payload, "DistMin", link.DistanceMin);
                    ScriptPayload.SetInt(edge.Payload, "DistMax", link.DistanceMax);
                    ScriptPayload.SetBool(edge.Payload, "Hole", link.IsHole);
                }
            }
        }

        private void Places()
        {
            foreach (var place in structure.Places)
            {
                var node = Add("TPlace", place.Name);
                ScriptPayload.SetInt(node.Payload, "Place.Type", (int)place.Type);
                ScriptPayload.SetSingle(node.Payload, "Angle", place.Angle);
                ScriptPayload.SetSingle(node.Payload, "Dist", place.Distance); // the key is "Dist"
                ScriptPayload.SetInt(node.Payload, "Radius", place.Radius);

                // Obj1 and Obj2 are OBJECT IDS resolved to names at write time, not names. Type 6 names
                // two script VARIABLES rather than an object, so its two ids point at TVars.
                ScriptPayload.SetInt(node.Payload, "Obj1", -1);
                ScriptPayload.SetInt(node.Payload, "Obj2", -1);

                places.Add(node);
                JoinNamed(node, place.Star, stars, "TPlace", place.Name, "star");
            }
        }

        private void Items()
        {
            foreach (var item in structure.Items)
            {
                var node = Add("TItem", item.Name);
                ScriptPayload.SetInt(node.Payload, "Class", item.Kind); // "Class", not "Kind"
                ScriptPayload.SetInt(node.Payload, "Item.Type", item.Type);
                ScriptPayload.SetInt(node.Payload, "Size", item.Size);
                ScriptPayload.SetInt(node.Payload, "Level", item.Level);
                ScriptPayload.SetInt(node.Payload, "Radius", item.Radius);
                ScriptPayload.SetInt(node.Payload, "Owner", item.Owner);
                ScriptPayload.SetText(node.Payload, "Useless", item.Useless);
                items.Add(node); // its container is wired in References(), after groups exist
            }
        }

        private void Groups()
        {
            foreach (var group in structure.Groups)
            {
                var node = Add("TGroup", group.Name);
                ScriptPayload.SetInt(node.Payload, "Owner", (int)group.Owner);
                ScriptPayload.SetInt(node.Payload, "Group.Type", (int)group.Type);
                ScriptPayload.SetInt(node.Payload, "CntShipMin", group.CountMin);
                ScriptPayload.SetInt(node.Payload, "CntShipMax", group.CountMax);
                ScriptPayload.SetInt(node.Payload, "SpeedMin", group.SpeedMin);
                ScriptPayload.SetInt(node.Payload, "SpeedMax", group.SpeedMax);
                ScriptPayload.SetInt(node.Payload, "Weapon", group.Weapon);
                ScriptPayload.SetInt(node.Payload, "CargoHook", group.CargoHook);
                ScriptPayload.SetInt(node.Payload, "EmptySpace", group.EmptySpace);
                ScriptPayload.SetBool(node.Payload, "AddPlayer", group.AddPlayer);
                Statuses(node, group.Status);
                ScriptPayload.SetInt(node.Payload, "DistSearch", group.SearchDistance);
                ScriptPayload.SetInt(node.Payload, "Dialog", -1); // an object id, wired in References()
                ScriptPayload.SetSingle(node.Payload, "StrengthMin", group.StrengthMin);
                ScriptPayload.SetSingle(node.Payload, "StrengthMax", group.StrengthMax);
                ScriptPayload.SetText(node.Payload, "Ruins", group.Ruins);
                groups.Add(node);

                JoinNamed(node, group.Planet, planets, "TGroup", group.Name, "planet");
            }
        }

        private void Quest()
        {
            foreach (var state in structure.States)
            {
                var node = Add("TState", state.Name);
                ScriptPayload.SetInt(node.Payload, "Move", (int)state.Move);
                ScriptPayload.SetBool(node.Payload, "TakeAllItem", state.TakeAll);
                ScriptPayload.SetText(node.Payload, "OnTalk", state.OutMessage);
                ScriptPayload.SetText(node.Payload, "OnActCode", state.InMessage);

                // MoveObj and TakeItem are OBJECT IDS. -1 is the "not set" value every corpus source
                // uses, and RequiredName diagnoses a missing MoveObj rather than writing nothing, so
                // both are seeded here and resolved in References() once every object exists.
                ScriptPayload.SetInt(node.Payload, "MoveObj", -1);
                ScriptPayload.SetInt(node.Payload, "TakeItem", -1);
                EtherFields(node, state.Ether);
                states.Add(node);
            }

            foreach (var dialog in structure.Dialogs)
                dialogs.Add(Add("TDialog", dialog.Name));

            for (int i = 0; i < structure.Messages.Count; i++)
            {
                var node = Add("TDialogMsg", structure.Messages[i].Command);

                // Document-wide ordinals in # order, settled by spec open question 4 across all 213
                // sources. A per-dialog numbering would break files it never touched.
                ScriptPayload.SetInt(node.Payload, "DMsg.Num", i);
                messages.Add(node);
            }

            for (int i = 0; i < structure.Answers.Count; i++)
            {
                var node = Add("TDialogAnswer", structure.Answers[i].Command);
                ScriptPayload.SetInt(node.Payload, "AMsg.Num", i);
                answers.Add(node);
            }
        }

        /// <summary>
        /// Every reference that needs an object created by a later pass. Six payload fields are OBJECT
        /// IDS the compiler resolves to names at write time — a planet's and a group's Dialog, a
        /// state's MoveObj and TakeItem, and a place's Obj1 and Obj2 — and writing a name string into
        /// one makes ScriptCompiler.IntOf read it as absent and emit an empty widestring.
        /// </summary>
        private void References()
        {
            for (int i = 0; i < structure.Places.Count; i++)
            {
                var place = structure.Places[i];
                if (place.Type == 6)
                {
                    // Not an object pair: two script variables holding the coordinates.
                    Refer(places[i], "Obj1", place.Object, variables);
                    Refer(places[i], "Obj2", place.ObjectY, variables);
                }
                else if (place.Type != 0)
                {
                    Refer(places[i], "Obj1", place.Object, stars, planets, items, groups);
                }
            }

            var allPlanets = structure.Stars.SelectMany(star => star.Planets).ToList();
            for (int i = 0; i < allPlanets.Count; i++)
                Refer(planets[i], "Dialog", allPlanets[i].Dialog, dialogs);

            for (int i = 0; i < structure.Items.Count; i++)
            {
                var item = structure.Items[i];

                // One name field covers three container kinds, probed in the order WriteItems probes
                // them. Kind 5 is the one class that legitimately has no container.
                var container = Find(places, item.Container) ?? Find(groups, item.Container) ?? Find(planets, item.Container);
                if (container is not null)
                    Join(items[i], container);
                else if (item.Kind != 5 && item.Container.Length > 0)
                    diagnostics.Add($"TItem '{item.Name}': no place, group or planet is named '{item.Container}'");
            }

            for (int i = 0; i < structure.Groups.Count; i++)
            {
                var group = structure.Groups[i];
                Refer(groups[i], "Dialog", group.Dialog, dialogs);

                // A group's state is an INDEX, so it can only be wired once every state exists.
                if (group.State >= 0 && group.State < states.Count)
                    Join(groups[i], states[group.State]);
                else if (states.Count > 0)
                    diagnostics.Add($"TGroup '{group.Name}': state index {group.State} is out of range");
            }

            for (int i = 0; i < structure.States.Count; i++)
            {
                var state = structure.States[i];
                Refer(states[i], "MoveObj", state.MoveObject, stars, planets, places, items, groups);
                Refer(states[i], "TakeItem", state.TakeItem, items);
                Attacks(states[i], state);
            }

            // Both ends are INDEXES into the group list, so group links can only be built once every
            // group object exists. Dropping them writes groupLinkCount=0 with no diagnostic at all.
            foreach (var link in structure.GroupLinks)
            {
                if (link.Begin < 0 || link.Begin >= groups.Count || link.End < 0 || link.End >= groups.Count)
                {
                    diagnostics.Add($"a group link joins #{link.Begin} and #{link.End}, which are not both groups");
                    continue;
                }

                var edge = Join(groups[link.Begin], groups[link.End], "TGroupLink");
                ScriptPayload.SetInt(edge.Payload, "Rel1", link.Relation1);
                ScriptPayload.SetInt(edge.Payload, "Rel2", link.Relation2);
                ScriptPayload.SetSingle(edge.Payload, "WarWeightMin", link.WarWeightMin);
                ScriptPayload.SetSingle(edge.Payload, "WarWeightMax", link.WarWeightMax);
            }
        }

        /// <summary>Writes an object-id payload field, leaving the -1 already there when the name is
        /// empty. First match across the candidate lists in the order the compiler probes them.</summary>
        private void Refer(ScriptObject owner, string key, string name, params List<ScriptObject>[] candidates)
        {
            if (name.Length == 0)
                return;

            foreach (var list in candidates)
            {
                if (Find(list, name) is { } target)
                {
                    ScriptPayload.SetInt(owner.Payload, key, target.Id);
                    return;
                }
            }

            diagnostics.Add($"{owner.Type} '{owner.Name}' (#{owner.Id}): {key} names '{name}', which is not in the document");
        }

        private void Attacks(ScriptObject node, ScrState state)
        {
            ScriptPayload.SetInt(node.Payload, "Attack.Count", state.Attacks.Count);
            if (state.Attacks.Count == 0)
                return;

            var targets = new List<int>();
            foreach (string name in state.Attacks)
            {
                var target =
                    Find(groups, name) ?? Find(planets, name) ?? Find(stars, name) ?? Find(places, name) ?? Find(items, name);
                if (target is null)
                    diagnostics.Add($"TState '{state.Name}': attack target '{name}' is not in the document");
                else
                    targets.Add(target.Id);
            }

            ScriptPayload.SetInt(node.Payload, "Attack.Count", targets.Count);
            node.Payload["Attack.Items"] = AttackItems(targets);
        }

        /// <summary>The array-of-objects shape WriteAttackList reads: one object per target, each
        /// carrying a single "Target.N" property naming an object id.
        /// <para/>
        /// Built here rather than added to ScriptPayload, because one call site does not earn a new
        /// public API — and JsonSerializer.SerializeToElement is not an option: the Modder app sets
        /// PublishAot, so it compiles and then throws at run time. JsonDocument.Parse is AOT-safe.</summary>
        private static JsonElement AttackItems(IReadOnlyList<int> ids)
        {
            var builder = new StringBuilder("[");
            for (int i = 0; i < ids.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');

                builder
                    .Append("{\"Target.")
                    .Append(i.ToString(CultureInfo.InvariantCulture))
                    .Append("\":")
                    .Append(ids[i].ToString(CultureInfo.InvariantCulture))
                    .Append('}');
            }

            using var parsed = JsonDocument.Parse(builder.Append(']').ToString());
            return parsed.RootElement.Clone();
        }

        /// <summary>
        /// The ether call the compiler rebuilds from two fields. <c>EtherCall</c> composes them;
        /// splitting the stored string back apart is not possible in general, so an unrecognised shape
        /// is left whole in EMsg.
        /// </summary>
        private static void EtherFields(ScriptObject node, string ether)
        {
            ScriptPayload.SetText(node.Payload, "EUnique", string.Empty);
            ScriptPayload.SetText(node.Payload, "EMsg", ether);
        }

        private void Statuses(ScriptObject owner, IReadOnlyList<int> status)
        {
            string[] keys =
            [
                "StatusTraderMin",
                "StatusTraderMax",
                "StatusWarriorMin",
                "StatusWarriorMax",
                "StatusPirateMin",
                "StatusPirateMax",
            ];

            for (int i = 0; i < keys.Length && i < status.Count; i++)
                ScriptPayload.SetInt(owner.Payload, keys[i], status[i]);
        }

        private ScriptObject Add(string type, string name)
        {
            var node = new ScriptObject
            {
                // Allocated from the document rather than a private counter, because the decomposer
                // adds nodes of its own during Code() and a second counter would hand out an id it had
                // already taken -- duplicate #, which breaks every index-keyed reference at once.
                Id = document.Objects.Count == 0 ? 0 : document.Objects.Max(o => o.Id) + 1,
                Type = type,
                Name = name,
                Category = ScriptCategories.CategoryFor(type) ?? string.Empty,

                // Laid out one per row so nothing shares a point: equal positions fall back to # order
                // in the emitter's sort, which is fine, but overlapping nodes are unreadable.
                PosX = 0,
                PosY = nextRow++ * 40,
            };

            document.Objects.Add(node);
            return node;
        }

        private ScriptLink Join(ScriptObject begin, ScriptObject end, string type = "TGraphLink")
        {
            var link = new ScriptLink
            {
                Type = type,
                Begin = begin.Id,
                End = end.Id,

                // Arrow is a source-format visual field that never reaches the binary, so the binary
                // cannot tell us what it was. 13,149 of the 13,188 links in authored sources set it,
                // and ScriptLinkEdits sets it on every link a user draws — a decompiled document that
                // left it false was the only thing on the canvas drawing flow with no direction.
                // TStarLink is the documented exception the link rules already make.
                Arrow = type != "TStarLink",
            };
            document.Links.Add(link);
            return link;
        }

        private void JoinNamed(
            ScriptObject node,
            string name,
            List<ScriptObject> candidates,
            string type,
            string owner,
            string what
        )
        {
            if (name.Length == 0)
                return;

            var target = Find(candidates, name);
            if (target is null)
                diagnostics.Add($"{type} '{owner}': no {what} is named '{name}'");
            else
                Join(node, target);
        }

        /// <summary>First match, which is what the game's own name resolution does. Duplicate names are
        /// legal and common, so this reproduces the ambiguity rather than resolving it.</summary>
        private static ScriptObject? Find(List<ScriptObject> candidates, string name) =>
            candidates.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.Ordinal));

        private void Code()
        {
            var inliner = new ScriptTextInliner(
                document.Text,
                "Script." + (options.TableName ?? options.ScriptName) + ".",
                options.PreserveTextReferences
            );

            Section(inliner, script.GlobalCode, "Global", "GlobalCode");
            foreach (string kind in new[] { "InitCode", "TurnCode", "DialogBeginCode" })
            {
                var span = structure.Spans.First(s => s.Kind == kind);
                Section(inliner, script.GetCode(span), kind[..^4], kind);
            }

            for (int i = 0; i < structure.States.Count; i++)
                Child(inliner, states[i], script.GetCode(structure.States[i].Code), "StateCode");

            for (int i = 0; i < structure.Dialogs.Count; i++)
                Child(inliner, dialogs[i], script.GetCode(structure.Dialogs[i].Code), "DialogCode");

            for (int i = 0; i < structure.Messages.Count; i++)
                Message(inliner, messages[i], script.GetCode(structure.Messages[i].Code));

            for (int i = 0; i < structure.Answers.Count; i++)
                Answer(inliner, answers[i], structure.Answers[i], script.GetCode(structure.Answers[i].Code));

            foreach (string message in inliner.Diagnostics)
                diagnostics.Add(message);

            Collisions(inliner);
        }

        /// <summary>A whole-file section becomes one code root carrying the section name. The emitter
        /// selects roots by "Code.Type" and lays them out at BaseLevel.</summary>
        private void Section(ScriptTextInliner inliner, string stored, string section, string kind)
        {
            string emitted = ScriptBlockShape.Unfinalize(inliner.Inline(stored), kind);
            if (emitted.Length == 0)
                return;

            var node = Opaque(emitted, ScriptCodeEmitter.BaseLevel, kind);
            ScriptPayload.SetText(node.Payload, "Code.Type", section);
        }

        /// <summary>A record's span is EmitChildren over its linked children, at RecordLevel.</summary>
        private void Child(ScriptTextInliner inliner, ScriptObject owner, string stored, string kind)
        {
            string emitted = ScriptBlockShape.Unfinalize(inliner.Inline(stored), kind);
            if (emitted.Length == 0)
                return;

            Join(owner, Opaque(emitted, RecordLevel, kind));
        }

        /// <summary>
        /// A <c>DText(Format("…",…));</c> head, split into the message text and the wrapper's remaining
        /// arguments. Null when the span does not open with that shape.
        /// <para/>
        /// The wrapper survives only when <see cref="ScriptTextInliner"/> could not fold it, which
        /// happens when the row carries none of the placeholders the call names — the arguments are
        /// then real code the model has to keep rather than text it can substitute.
        /// </summary>
        /// <summary>
        /// A <c>Format("…",…)</c> call starting at <paramref name="at"/>, split into the literal's text
        /// and the arguments after it, plus the index just past the call's closing paren. Null when the
        /// text does not open with that shape.
        /// <para/>
        /// Such a wrapper survives only when <see cref="ScriptTextInliner"/> could not fold it, which
        /// happens when the row carries none of the placeholders the call names — the arguments are then
        /// real code the model has to keep rather than text it can substitute.
        /// </summary>
        private static (string Text, string Arguments, int End)? FormatCall(string text, int at)
        {
            const string Open = "Format(\"";
            if (at + Open.Length > text.Length || string.CompareOrdinal(text, at, Open, 0, Open.Length) != 0)
                return null;

            // Escape() turns every quote into ~quot~, so the first quote after the opening one closes
            // the literal and cannot be an escaped quote inside it.
            int quoteEnd = text.IndexOf('"', at + Open.Length);
            if (quoteEnd < 0 || quoteEnd + 1 >= text.Length || text[quoteEnd + 1] != ',')
                return null;

            int depth = 1; // Format( is open here.
            for (int i = quoteEnd + 1; i < text.Length; i++)
            {
                char c = text[i];
                if (c is '"' or '\'')
                {
                    int close = text.IndexOf(c, i + 1);
                    if (close < 0)
                        return null;

                    i = close;
                }
                else if (c is '(' or '[')
                {
                    depth++;
                }
                else if (c == ']')
                {
                    depth--;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                        return (text[(at + Open.Length)..quoteEnd], text[(quoteEnd + 2)..i], i + 1);
                }
            }

            return null;
        }

        /// <summary>The index of the paren that closes a call whose opening paren sits just before
        /// <paramref name="at"/>, or -1. Quote-aware, so a paren inside a literal does not count.</summary>
        private static int CallEnd(string text, int at)
        {
            int depth = 1;
            for (int i = at; i < text.Length; i++)
            {
                char c = text[i];
                if (c is '"' or '\'')
                {
                    int close = text.IndexOf(c, i + 1);
                    if (close < 0)
                        return -1;

                    i = close;
                }
                else if (c is '(' or '[')
                {
                    depth++;
                }
                else if (c is ')' or ']')
                {
                    depth--;
                    if (depth == 0)
                        return c == ')' ? i : -1;
                }
            }

            return -1;
        }

        /// <summary>
        /// A <c>DText</c> head whose argument is a preserved <c>CT()</c> reference — bare, or wrapped in
        /// an author's <c>Format</c> — and how much of the span it consumed.
        /// <para/>
        /// The two opening shapes are the whole test. Inline mode replaces a reference to THIS script's
        /// table with its text before this runs, so what reaches here is either a preserve-mode span or
        /// a reference to another table, and both belong in the payload verbatim.
        /// </summary>
        private static (string Code, int Length)? ReferenceHead(string emitted)
        {
            const string Open = RecordLevel + "DText(";
            if (!emitted.StartsWith(Open, StringComparison.Ordinal))
                return null;

            var argument = emitted.AsSpan(Open.Length);
            if (!argument.StartsWith("CT(\"") && !argument.StartsWith("Format(CT(\""))
                return null;

            int end = CallEnd(emitted, Open.Length);
            if (end < 0 || end + 1 >= emitted.Length || emitted[end + 1] != ';')
                return null;

            return (emitted[Open.Length..end], end + 2);
        }

        /// <summary>A <c>DText(Format("…",…));</c> head, and how much of the span it consumed.</summary>
        private static (string Text, string Arguments, int Length)? WrappedHead(string emitted)
        {
            const string Open = RecordLevel + "DText(";
            if (!emitted.StartsWith(Open, StringComparison.Ordinal) || FormatCall(emitted, Open.Length) is not { } call)
                return null;

            // The DText call's own closing paren and terminator have to follow the Format call's.
            if (call.End + 1 >= emitted.Length || emitted[call.End] != ')' || emitted[call.End + 1] != ';')
                return null;

            return (call.Text, call.Arguments, call.End + 2);
        }

        private void Message(ScriptTextInliner inliner, ScriptObject node, string stored)
        {
            string emitted = ScriptBlockShape.Unfinalize(inliner.Inline(stored), "DialogMsgCode");

            // The head is synthesized from the object's own Msg on every compile, so it has to come out
            // of the span rather than staying inside an opaque block.
            //
            // Split on the head's OWN terminator, not on the first line break. WriteDialogMessages
            // concatenates head + EmitChildren with nothing between them, and Prefix appends its CRLF
            // at the END of each line it writes — so on a message that has any child, the first CRLF
            // falls after the child's line, not after the DText call.
            const string Open = RecordLevel + "DText(\"";
            const string Close = "\");";

            int close = emitted.Length < Open.Length ? -1 : emitted.IndexOf(Close, Open.Length, StringComparison.Ordinal);
            string head = close < 0 ? emitted : emitted[..(close + Close.Length)];
            string rest = close < 0 ? string.Empty : emitted[(close + Close.Length)..];

            // A head the inliner could not fold keeps its Format wrapper, so the message text is one
            // argument of a call rather than the whole of DText's. The text still belongs in Msg; the
            // arguments the wrapper carries are code and go beside it, for the compiler to put back.
            // A message left as a CT() reference: code, not text. Msg.Code holds the expression ALONE —
            // the writer wraps it in DText(...) again.
            if (ReferenceHead(emitted) is { } reference)
            {
                ScriptPayload.SetText(node.Payload, "Msg", string.Empty);
                ScriptPayload.SetText(node.Payload, "Msg.Code", reference.Code);
                rest = emitted[reference.Length..];
            }
            else if (WrappedHead(emitted) is { } wrapped)
            {
                ScriptPayload.SetText(node.Payload, "Msg", ScriptBlockShape.FromCodeText(wrapped.Text));
                ScriptPayload.SetText(node.Payload, "Msg.Args", wrapped.Arguments);
                rest = emitted[wrapped.Length..];
            }
            else if (close >= 0 && emitted.StartsWith(Open, StringComparison.Ordinal))
            {
                ScriptPayload.SetText(node.Payload, "Msg", ScriptBlockShape.FromCodeText(head[Open.Length..^Close.Length]));
            }
            else
            {
                diagnostics.Add($"TDialogMsg #{node.Id}: the span does not open with the DText line the compiler writes");
                ScriptPayload.SetText(node.Payload, "Msg", string.Empty);
                rest = emitted;
            }

            if (rest.Length > 0)
                Join(node, Opaque(rest, RecordLevel, "DialogMsgCode"));
        }

        private void Answer(ScriptTextInliner inliner, ScriptObject node, ScrDialogAnswer answer, string stored)
        {
            ScriptPayload.SetText(node.Payload, "Msg", AnswerMessage(inliner, node, answer));

            // The node was named from the record's command, but BuildAnswerSpan re-emits the LINE from
            // Name — so the line's own spelling has to win, and the record's is kept separately only
            // when the two disagree. Mod_RevElection is the corpus's one case.
            string lineName = AnswerName(inliner.Inline(answer.Line).Trim());
            if (lineName.Length > 0)
                node.Name = lineName;
            if (!string.Equals(answer.Command, node.Name, StringComparison.Ordinal))
                ScriptPayload.SetText(node.Payload, "Command", answer.Command);

            string emitted = ScriptBlockShape.Unfinalize(inliner.Inline(stored), "DialogAnswerCode");
            if (emitted.Length > 0)
                Join(node, Opaque(emitted, RecordLevel, "DialogAnswerCode"));
        }

        /// <summary>The name inside a stored DAnswer line, or empty when the line carries none — the
        /// double-quoted form is a message with no name at all.</summary>
        private static string AnswerName(string line)
        {
            const string Open = "DAnswer('";
            if (!line.StartsWith(Open, StringComparison.Ordinal))
                return string.Empty;

            int end = line.IndexOf('\'', Open.Length);
            if (end < 0)
                return string.Empty;

            string name = line[Open.Length..end];
            return name.EndsWith('~') ? name[..^1] : name;
        }

        /// <summary>
        /// The four shapes <c>ScriptCompiler.BuildAnswerSpan</c> writes, inverted. The stored line has
        /// already had its trailing CRLF trimmed by the writer.
        /// </summary>
        private string AnswerMessage(ScriptTextInliner inliner, ScriptObject node, ScrDialogAnswer answer)
        {
            string line = inliner.Inline(answer.Line).Trim();

            if (line.StartsWith("DAnswer(\"", StringComparison.Ordinal) && line.EndsWith("\");", StringComparison.Ordinal))
                return ScriptBlockShape.FromCodeText(line["DAnswer(\"".Length..^"\");".Length]);

            int split = line.IndexOf("~'+\"", StringComparison.Ordinal);
            if (split >= 0 && line.EndsWith("\");", StringComparison.Ordinal))
                return ScriptBlockShape.FromCodeText(line[(split + 4)..^"\");".Length]);

            // The same wrapper a DText head can keep: the inliner could not fold this call, so the
            // message is one argument of a Format and the rest are code. Both the named and the bare
            // form can carry one.
            int wrapped =
                line.IndexOf("~'+Format(\"", StringComparison.Ordinal) is var named && named >= 0
                    ? named + "~'+".Length
                    : "DAnswer(".Length;
            if (
                line.EndsWith(");", StringComparison.Ordinal)
                && FormatCall(line, wrapped) is { } call
                && call.End + 2 == line.Length
                && line[call.End] == ')'
            )
            {
                ScriptPayload.SetText(node.Payload, "Msg.Args", call.Arguments);
                return ScriptBlockShape.FromCodeText(call.Text);
            }

            // The same two shapes a DText head can carry, named or bare. Requiring the reference to
            // open the argument is what keeps this off every other answer: an inlined message is a
            // quoted literal by the time it reaches here.
            int namedAt = line.IndexOf("~'+", StringComparison.Ordinal);
            int reference =
                namedAt >= 0 ? namedAt + "~'+".Length
                : line.StartsWith("DAnswer(", StringComparison.Ordinal) ? "DAnswer(".Length
                : -1;

            if (
                reference >= 0
                && (line.AsSpan(reference).StartsWith("CT(\"") || line.AsSpan(reference).StartsWith("Format(CT(\""))
                && line.EndsWith(");", StringComparison.Ordinal)
            )
            {
                // The trailing ");" closes DAnswer; the reference's own paren is inside it.
                ScriptPayload.SetText(node.Payload, "Msg.Code", line[reference..^");".Length]);
                return string.Empty;
            }

            // DAnswer('name'); and DAnswer('main'); both carry no message.
            if (line.StartsWith("DAnswer('", StringComparison.Ordinal) && line.EndsWith("');", StringComparison.Ordinal))
                return string.Empty;

            if (line.Length > 0)
                diagnostics.Add(
                    $"TDialogAnswer '{answer.Command}' (#{node.Id}): the stored answer line is not a shape the compiler writes"
                );

            return string.Empty;
        }

        /// <summary>
        /// One Top node holding a whole emitted block. Verified rather than trusted: the inverse is run
        /// forward again and compared, so a block that would not reproduce is reported here instead of
        /// surfacing as a mismatch in the corpus sweep with no owner.
        /// </summary>
        private ScriptObject Opaque(string emitted, string level, string kind)
        {
            string? code = ScriptBlockShape.Deindent(emitted, level);
            if (code is null || !string.Equals(ScriptBlockShape.Reindent(code, level), emitted, StringComparison.Ordinal))
            {
                diagnostics.Add($"{kind}: this block does not reproduce when re-emitted and is kept verbatim");
                code ??= emitted;
            }

            var node = Add("Top", string.Empty);
            ScriptPayload.SetLines(node.Payload, "Code", code.Split("\r\n"));

            // The return value is deliberately ignored: false means the block stayed opaque, which is a
            // supported outcome rather than a fault. Reporting it would fill the problems panel on the
            // first real script.
            ScriptBlockDecomposer.TryDecompose(document, node, level, emitted);
            return node;
        }

        /// <summary>
        /// Two identifiers holding one text collapse on recompilation, because the extractor reuses by
        /// content. The direction that bites is an EARLIER row holding the same text as a referenced
        /// one — referenced or not: <c>ScriptTextExtractor.IdFor</c> returns the FIRST match in
        /// <c>previous</c>, and the table is seeded in ascending id order, so a stale row left behind by
        /// an edit silently steals the identifier. Zero of the 145 exact-name resolved shipped scripts
        /// have it.
        /// </summary>
        private void Collisions(ScriptTextInliner inliner)
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in document.Text)
            {
                if (seen.TryGetValue(entry.Text, out int first))
                {
                    if (inliner.Referenced.Contains(entry.Id))
                    {
                        diagnostics.Add(
                            $"identifier {entry.Id} holds the same text as {first.ToString(CultureInfo.InvariantCulture)}, "
                                + "which comes first in the table, so recompiling would reissue it in this one's place"
                        );
                    }

                    continue;
                }

                seen[entry.Text] = entry.Id;
            }
        }
    }
}
