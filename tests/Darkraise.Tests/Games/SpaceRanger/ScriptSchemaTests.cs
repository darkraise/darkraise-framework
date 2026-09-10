namespace Darkraise.Tests.Games.SpaceRanger;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema;
using Xunit;

/// <summary>
/// The declarative half of the script editor: what an integer field MEANS (a choice table, a bit
/// table, an open catalog) and what it DEPENDS on (a sibling that picks the option table or the
/// object type a reference may point at).
/// </summary>
public class ScriptSchemaTests
{
    [Fact]
    public void ShipAndGroupSectionsRunInTheOwnersOrder()
    {
        foreach (string type in new[] { "TStarShip", "TGroup" })
        {
            var sections = ScriptSchema
                .ObjectTypes.Single(t => t.Type == type)
                .Fields.Where(f => !f.Hidden)
                .Select(f => f.Section ?? "")
                .Distinct()
                .ToArray();

            Assert.Equal(new[] { "", "Owner", "Type", "Configuration", "Status" }, sections);
        }
    }

    [Fact]
    public void ShipLeadsWithIsPlayerThenCount()
    {
        // Neither belongs to a group: one says what KIND of entry this is, the other how many ships
        // it spawns. They are the two rows a modder reads before any section.
        var top = ScriptSchema
            .ObjectTypes.Single(t => t.Type == "TStarShip")
            .Fields.Where(f => string.IsNullOrEmpty(f.Section))
            .Select(f => f.Key)
            .ToArray();

        Assert.Equal(new[] { "Player", "Count" }, top);
    }

    [Fact]
    public void GroupLeadsWithIncludePlayerAlone()
    {
        // A group has no plain Count — its ship count is the CntShipMin/Max range, which the owner
        // placed in Configuration, so exactly one row sits above the first section.
        var top = ScriptSchema
            .ObjectTypes.Single(t => t.Type == "TGroup")
            .Fields.Where(f => string.IsNullOrEmpty(f.Section))
            .Select(f => f.Key)
            .ToArray();

        Assert.Equal(new[] { "AddPlayer" }, top);
    }

    [Fact]
    public void GroupPutsShipsDialogAndSearchDistanceInConfiguration()
    {
        foreach (string key in new[] { "CntShipMin", "CntShipMax", "Dialog", "DistSearch" })
            Assert.Equal("Configuration", Field("TGroup", key).Section);
    }

    [Fact]
    public void EveryShipAndGroupPropertyTakesItsOwnRow()
    {
        // RowWith chains two DIFFERENT properties onto one row; the owner wants one property per row.
        // PairWith is untouched: it draws a single min-max range as one "A to B" row.
        foreach (string type in new[] { "TStarShip", "TGroup" })
        {
            var chained = ScriptSchema
                .ObjectTypes.Single(t => t.Type == type)
                .Fields.Where(f => f.RowWith is not null)
                .Select(f => f.Key)
                .ToArray();

            Assert.Empty(chained);
        }
    }

    [Fact]
    public void NoHelpTextCitesRScript()
    {
        // The owner reads these strings in the app. RScript is the reference tool this schema was
        // reverse-engineered from, not something the reader has open — naming it explains nothing
        // and dates the copy. Code comments may still cite it; help text may not.
        var offenders = ScriptSchema
            .ObjectTypes.SelectMany(t => t.Fields.Select(f => (t.Type, f.Key, f.Help)))
            .Where(x => x.Help is not null && x.Help.Contains("RScript", StringComparison.Ordinal))
            .Select(x => $"{x.Type}.{x.Key}")
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void EmptySpaceHelpExplainsHullCapacity()
    {
        string help = Field("TStarShip", "EmptySpace").Help!;

        Assert.Contains("hull", help, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("not documented", help, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AttackCountIsHiddenBecauseItIsDerived()
    {
        var field = Field("TState", "Attack.Count");

        Assert.True(field.Hidden);
        Assert.True(field.ReadOnly);
    }

    [Fact]
    public void AChoiceCarriesAValueAKeyAndBothLabels()
    {
        var choice = new ScriptChoice(3, "Fei", "Fei", "Фэяне", "Race/2EmFei");

        Assert.Equal(3, choice.Value);
        Assert.Equal("Fei", choice.Key);
        Assert.Equal("Fei", choice.LabelEn);
        Assert.Equal("Фэяне", choice.LabelRu);
        Assert.Equal("Race/2EmFei", choice.Icon);
        Assert.Null((choice with { LabelRu = null }).LabelRu);
    }

    [Fact]
    public void AFieldCarriesItsChoicesBitsAndCategory()
    {
        var table = new List<ScriptChoice> { new(0, "Free", "Free", null, null) };

        var choice = new ScriptField("Place.Type", "Type", ScriptFieldKind.Choice) { Choices = table };
        var flags = new ScriptField("Race", "Race", ScriptFieldKind.Flags) { Bits = table };
        var catalog = new ScriptField("Useless", "Useless item", ScriptFieldKind.Catalog) { Category = "useless" };

        Assert.Same(table, choice.Choices);
        Assert.Same(table, flags.Bits);
        Assert.Equal("useless", catalog.Category);
    }

    [Fact]
    public void AFieldCarriesItsDependenciesAndSection()
    {
        var byClass = new Dictionary<int, IReadOnlyList<ScriptChoice>> { [0] = [new(0, "FuelTanks", "FuelTanks", null, null)] };

        var field = new ScriptField("Item.Type", "Item type", ScriptFieldKind.Choice)
        {
            OptionsBy = "Class",
            ChoicesBy = byClass,
            RefTypeBy = new Dictionary<int, string> { [1] = "TPlace" },
            Section = "Cargo",
        };

        Assert.Equal("Class", field.OptionsBy);
        Assert.Single(field.ChoicesBy!);
        Assert.Equal("TPlace", field.RefTypeBy![1]);
        Assert.Equal("Cargo", field.Section);
    }

    [Fact]
    public void AFieldWithNoExtrasLeavesEveryNewMemberNull()
    {
        var field = new ScriptField("Count", "Count", ScriptFieldKind.Int);

        Assert.Null(field.Choices);
        Assert.Null(field.Bits);
        Assert.Null(field.Category);
        Assert.Null(field.OptionsBy);
        Assert.Null(field.ChoicesBy);
        Assert.Null(field.RefTypeBy);
        Assert.Null(field.Section);
    }

    private static ScriptChoice At(IReadOnlyList<ScriptChoice> table, int value) => Assert.Single(table, c => c.Value == value);

    [Fact]
    public void EveryTableIsUniqueByValueAndByKey()
    {
        var tables = new Dictionary<string, IReadOnlyList<ScriptChoice>>
        {
            ["Race"] = ScriptValueTables.Race,
            ["Owner"] = ScriptValueTables.Owner,
            ["OwnerIndex"] = ScriptValueTables.OwnerIndex,
            ["Economy"] = ScriptValueTables.Economy,
            ["Government"] = ScriptValueTables.Government,
            ["ShipType"] = ScriptValueTables.ShipType,
            ["ItemClass"] = ScriptValueTables.ItemClass,
            ["EquipmentType"] = ScriptValueTables.EquipmentType,
            ["WeaponType"] = ScriptValueTables.WeaponType,
            ["GoodsType"] = ScriptValueTables.GoodsType,
            ["ArtifactType"] = ScriptValueTables.ArtifactType,
            ["Move"] = ScriptValueTables.Move,
            ["PlaceType"] = ScriptValueTables.PlaceType,
            ["EtherType"] = ScriptValueTables.EtherType,
            ["Weapon"] = ScriptValueTables.Weapon,
            ["CargoHook"] = ScriptValueTables.CargoHook,
            ["Relation"] = ScriptValueTables.Relation,
        };

        foreach ((string name, var table) in tables)
        {
            Assert.NotEmpty(table);
            Assert.Equal(table.Count, table.Select(c => c.Value).Distinct().Count());
            Assert.Equal(table.Count, table.Select(c => c.Key).Distinct().Count());
            Assert.All(table, c => Assert.False(string.IsNullOrWhiteSpace(c.LabelEn), $"{name} value {c.Value}"));
        }
    }

    [Fact]
    public void TheBitTablesStartAtOneBecauseBitZeroIsTheUseFlag()
    {
        foreach (
            var table in new[]
            {
                ScriptValueTables.Race,
                ScriptValueTables.Owner,
                ScriptValueTables.Economy,
                ScriptValueTables.Government,
                ScriptValueTables.ShipType,
            }
        )
        {
            Assert.All(table, c => Assert.InRange(c.Value, 1, 31));
        }

        Assert.Equal([1, 2, 3, 4, 5], ScriptValueTables.Race.Select(c => c.Value));
        Assert.Equal(Enumerable.Range(1, 9), ScriptValueTables.Owner.Select(c => c.Value));
        Assert.Equal([1, 2, 3], ScriptValueTables.Economy.Select(c => c.Value));
        Assert.Equal(Enumerable.Range(1, 5), ScriptValueTables.Government.Select(c => c.Value));
        Assert.Equal(Enumerable.Range(1, 31), ScriptValueTables.ShipType.Select(c => c.Value));
    }

    [Fact]
    public void TheRaceAndOwnerBitsCarryEmblemsAndRussianNames()
    {
        Assert.Equal("Race/2EmMaloc", At(ScriptValueTables.Race, 1).Icon);
        Assert.Equal("Малоки", At(ScriptValueTables.Race, 1).LabelRu);
        Assert.Equal("Gaals", At(ScriptValueTables.Race, 5).LabelEn);

        Assert.Equal("Dominators", At(ScriptValueTables.Owner, 6).LabelEn);
        Assert.Equal("Race/2EmNone", At(ScriptValueTables.Owner, 7).Icon);
        // RScript 4.15f's layout, not the 2004 one: PirateClan on 8, ByPlayer on 9. The old table
        // put ByPlayer on 8 and so read every PiratePlanet in the corpus as "As player".
        Assert.Equal("PirateClan", At(ScriptValueTables.Owner, 8).Key);
        Assert.Equal("Pirates", At(ScriptValueTables.Owner, 8).LabelEn);
        Assert.Equal("Race/PirateClan", At(ScriptValueTables.Owner, 8).Icon);
        Assert.Equal("ByPlayer", At(ScriptValueTables.Owner, 9).Key);
        Assert.Null(At(ScriptValueTables.Owner, 9).Icon);
    }

    [Fact]
    public void TheShipTypeBitsFollowTheClanMajorOrderOfTheOriginalForm()
    {
        Assert.Equal("Ranger", At(ScriptValueTables.ShipType, 1).LabelEn);
        Assert.Equal("Diplomat", At(ScriptValueTables.ShipType, 6).LabelEn);
        Assert.Equal("K0 Blazer", At(ScriptValueTables.ShipType, 7).LabelEn);
        Assert.Equal("K5 Shtip", At(ScriptValueTables.ShipType, 12).LabelEn);
        Assert.Equal("K0 Keller", At(ScriptValueTables.ShipType, 13).LabelEn);
        Assert.Equal("K5 Shtip", At(ScriptValueTables.ShipType, 18).LabelEn);
        Assert.Equal("K0 Terron", At(ScriptValueTables.ShipType, 19).LabelEn);
        Assert.Equal("K5 Shtip", At(ScriptValueTables.ShipType, 24).LabelEn);
        Assert.Equal("Tranclucator", At(ScriptValueTables.ShipType, 25).LabelEn);

        // Bits 26-31 are RScript 4.15f's K6/K7 pairs, in series order. They were unnamed for as long
        // as nothing could say what they meant; the tool's own forms and Lang.dat's
        // ShipType.Dominator tables both do.
        Assert.Equal("K6 Bertor", At(ScriptValueTables.ShipType, 26).LabelEn);
        Assert.Equal("K7 Klig", At(ScriptValueTables.ShipType, 27).LabelEn);
        Assert.Equal("KellerK6", At(ScriptValueTables.ShipType, 28).Key);
        Assert.Equal("TerronK6", At(ScriptValueTables.ShipType, 30).Key);
        Assert.Equal("TerronK7", At(ScriptValueTables.ShipType, 31).Key);

        // The mask's last usable bit: bit 0 is the Use flag, so 31 members is the ceiling and 4.15f
        // spends every one of them.
        Assert.DoesNotContain(ScriptValueTables.ShipType, c => c.Value > 31);
    }

    [Fact]
    public void TheItemTypeTableIsChosenByClass()
    {
        Assert.Equal([0, 1, 2, 3], ScriptValueTables.ItemTypeByClass.Keys.Order());
        Assert.Same(ScriptValueTables.EquipmentType, ScriptValueTables.ItemTypeByClass[0]);
        Assert.Same(ScriptValueTables.WeaponType, ScriptValueTables.ItemTypeByClass[1]);
        Assert.Same(ScriptValueTables.GoodsType, ScriptValueTables.ItemTypeByClass[2]);
        Assert.Same(ScriptValueTables.ArtifactType, ScriptValueTables.ItemTypeByClass[3]);

        Assert.Equal(Enumerable.Range(0, 6), ScriptValueTables.ItemClass.Select(c => c.Value));
        Assert.Equal("Unknown", At(ScriptValueTables.ItemClass, 5).LabelEn);
        Assert.Equal(Enumerable.Range(0, 7), ScriptValueTables.EquipmentType.Select(c => c.Value));
        Assert.Equal("Shield generator", At(ScriptValueTables.EquipmentType, 6).LabelEn);
        Assert.Equal(Enumerable.Range(0, 18), ScriptValueTables.WeaponType.Select(c => c.Value));
        Assert.Equal("Industrial Laser", At(ScriptValueTables.WeaponType, 0).LabelEn);
        Assert.Equal("Torpedo Tube", At(ScriptValueTables.WeaponType, 14).LabelEn);
        Assert.Equal("Lirecron", At(ScriptValueTables.WeaponType, 17).LabelEn);
        Assert.Equal(Enumerable.Range(0, 10), ScriptValueTables.GoodsType.Select(c => c.Value));
        Assert.Equal("Protoplasm", At(ScriptValueTables.GoodsType, 9).LabelEn);
        Assert.Equal(Enumerable.Range(0, 31), ScriptValueTables.ArtifactType.Select(c => c.Value));
        Assert.Equal("Iron Zoopie", At(ScriptValueTables.ArtifactType, 0).LabelEn);
        Assert.Equal("Tranclucator", At(ScriptValueTables.ArtifactType, 15).LabelEn);
        Assert.Equal("a'Egis", At(ScriptValueTables.ArtifactType, 30).LabelEn);
    }

    [Fact]
    public void TheSmallValueTablesMatchTheirForms()
    {
        Assert.Equal(Enumerable.Range(0, 6), ScriptValueTables.Move.Select(c => c.Value));
        Assert.Equal("Landing", At(ScriptValueTables.Move, 4).LabelEn);
        Assert.Equal("Free", At(ScriptValueTables.Move, 5).LabelEn);

        Assert.Equal(Enumerable.Range(0, 7), ScriptValueTables.PlaceType.Select(c => c.Value));
        Assert.Equal("From group", At(ScriptValueTables.PlaceType, 5).LabelEn);
        Assert.Equal("From coordinates", At(ScriptValueTables.PlaceType, 6).LabelEn);

        Assert.Equal(Enumerable.Range(0, 6), ScriptValueTables.EtherType.Select(c => c.Value));
        Assert.Equal("QuestCancel", At(ScriptValueTables.EtherType, 5).LabelEn);

        Assert.Equal(["Any", "Yes", "No"], ScriptValueTables.Weapon.Select(c => c.LabelEn));
        Assert.Equal(Enumerable.Range(0, 8), ScriptValueTables.CargoHook.Select(c => c.Value));
        Assert.Equal("Any", At(ScriptValueTables.CargoHook, 0).LabelEn);
        Assert.Equal("7", At(ScriptValueTables.CargoHook, 7).LabelEn);

        Assert.Equal(
            ["Hostile", "Poor", "Normal", "Good", "Excellent", "No change"],
            ScriptValueTables.Relation.Select(c => c.LabelEn)
        );

        Assert.Equal(Enumerable.Range(0, 8), ScriptValueTables.OwnerIndex.Select(c => c.Value));
        Assert.Equal("Unknown", At(ScriptValueTables.OwnerIndex, 6).LabelEn);
        Assert.Equal("PirateClan", At(ScriptValueTables.OwnerIndex, 7).Key);
    }

    private static ScriptField Field(string type, string key) =>
        Assert.Single(ScriptSchema.ForType(type)!.Fields, f => f.Key == key);

    private static ScriptField LinkField(string type, string key) =>
        Assert.Single(ScriptSchema.ForLinkType(type)!.Fields, f => f.Key == key);

    [Fact]
    public void ThePlanetMasksAreFlagsAndSitUnderSections()
    {
        Assert.Same(ScriptValueTables.Race, Field("TPlanet", "Race").Bits);
        Assert.Same(ScriptValueTables.Owner, Field("TPlanet", "Owner").Bits);
        Assert.Same(ScriptValueTables.Economy, Field("TPlanet", "Economy").Bits);
        Assert.Same(ScriptValueTables.Government, Field("TPlanet", "Goverment").Bits);

        foreach (string key in new[] { "Race", "Owner", "Economy", "Goverment" })
        {
            Assert.Equal(ScriptFieldKind.Flags, Field("TPlanet", key).Kind);
            Assert.Equal("Population", Field("TPlanet", key).Section);
        }

        Assert.Equal("Population", Field("TPlanet", "RangeMin").Section);
        Assert.Equal("Dialog", Field("TPlanet", "Dialog").Section);
    }

    [Fact]
    public void ShipsAndGroupsShareTheOwnerAndTypeMasksAndTheirFiveSections()
    {
        foreach (string type in new[] { "TStarShip", "TGroup" })
        {
            Assert.Equal(ScriptFieldKind.Flags, Field(type, "Owner").Kind);
            Assert.Same(ScriptValueTables.Owner, Field(type, "Owner").Bits);
            Assert.Equal(ScriptFieldKind.Choice, Field(type, "Weapon").Kind);
            Assert.Same(ScriptValueTables.Weapon, Field(type, "Weapon").Choices);
            Assert.Same(ScriptValueTables.CargoHook, Field(type, "CargoHook").Choices);
            Assert.Equal("Status", Field(type, "StatusPirateMax").Section);
            // Everything that describes the ships the entry spawns sits in one Configuration section,
            // so a modder reads the fleet's setup as one part rather than as Fleet plus Behaviour.
            Assert.Equal("Configuration", Field(type, "StrengthMin").Section);
            Assert.Equal("Configuration", Field(type, "EmptySpace").Section);

            // The Owner mask keeps a section of its own; the TYPE mask and Ruins share one. Ruins is a
            // separate Text field, not a bit of the mask, so this is a layout move and nothing else.
            Assert.Equal("Owner", Field(type, "Owner").Section);
            Assert.Equal("Type", Field(type, "Ruins").Section);
            Assert.Equal(ScriptFieldKind.Text, Field(type, "Ruins").Kind);
        }

        Assert.Same(ScriptValueTables.ShipType, Field("TStarShip", "Ship.Type").Bits);
        Assert.Same(ScriptValueTables.ShipType, Field("TGroup", "Group.Type").Bits);
        Assert.Equal("Type", Field("TStarShip", "Ship.Type").Section);
        Assert.Equal("Type", Field("TGroup", "Group.Type").Section);

        // Rows 65 and 67: the caption is the thing itself, not the storage.
        Assert.Equal("Type", Field("TStarShip", "Ship.Type").Label);
        Assert.Equal("Type", Field("TGroup", "Group.Type").Label);

        // Rows 66 and 68: the player flag leads its class, and says what it means.
        Assert.Equal("Include Player", Field("TGroup", "AddPlayer").Label);
        Assert.Equal("Is Player", Field("TStarShip", "Player").Label);
        Assert.Equal("AddPlayer", ScriptSchema.ForType("TGroup")!.Fields[0].Key);
        Assert.Equal("Player", ScriptSchema.ForType("TStarShip")!.Fields[0].Key);
        Assert.Null(Field("TGroup", "AddPlayer").Section);
        Assert.Null(Field("TStarShip", "Player").Section);

        // Paired positive: the KEYS did not move. A relabel that renamed a key would be a payload
        // change, and every one of the assertions above would still read the same.
        Assert.Equal(
            ["AddPlayer", "Owner", "Group.Type", "Ruins", "Weapon"],
            ScriptSchema.ForType("TGroup")!.Fields.Take(5).Select(f => f.Key)
        );
    }

    [Fact]
    public void TheItemPagesBecomePresenceRules()
    {
        Assert.Same(ScriptValueTables.ItemClass, Field("TItem", "Class").Choices);

        var type = Field("TItem", "Item.Type");
        Assert.Equal(ScriptFieldKind.Choice, type.Kind);
        Assert.Equal("Class", type.OptionsBy);
        Assert.Same(ScriptValueTables.ItemTypeByClass, type.ChoicesBy);
        Assert.Equal("Class", type.PresentWhen);
        Assert.Equal([0, 1, 2, 3], type.PresentWhenValues);

        Assert.Equal([0, 1, 2], Field("TItem", "Size").PresentWhenValues);
        Assert.Equal([0, 1], Field("TItem", "Level").PresentWhenValues);
        Assert.Equal([1], Field("TItem", "Radius").PresentWhenValues);
        Assert.Equal([0, 1, 3], Field("TItem", "Owner").PresentWhenValues);
        Assert.Same(ScriptValueTables.OwnerIndex, Field("TItem", "Owner").Choices);

        var useless = Field("TItem", "Useless");
        Assert.Equal(ScriptFieldKind.Catalog, useless.Kind);
        Assert.Equal("useless", useless.Category);
        Assert.Equal([4], useless.PresentWhenValues);
        Assert.All(
            new[] { "Item.Type", "Size", "Level", "Radius", "Owner", "Useless" },
            key => Assert.Equal("Class", Field("TItem", key).PresentWhen)
        );
    }

    [Fact]
    public void MovementPicksBothTheTargetListAndItsObjectType()
    {
        Assert.Same(ScriptValueTables.Move, Field("TState", "Move").Choices);

        var target = Field("TState", "MoveObj");
        Assert.Equal("Move", target.PresentWhen);
        Assert.Equal([1, 2, 3, 4], target.PresentWhenValues);
        Assert.Equal("TPlace", target.RefTypeBy![1]);
        Assert.Equal(4, target.RefTypeBy!.Count);
        Assert.Equal("TGroup", target.RefTypeBy[2]);
        Assert.Equal("TStar", target.RefTypeBy[3]);
        Assert.Equal("TPlanet", target.RefTypeBy[4]);

        Assert.Same(ScriptValueTables.EtherType, Field("TState", "EType").Choices);
        Assert.Same(ScriptValueTables.EtherType, Field("TEther", "Ether.Type").Choices);
    }

    [Fact]
    public void PlacesNameTheirTypeAndWhatEachTypePointsAt()
    {
        Assert.Same(ScriptValueTables.PlaceType, Field("TPlace", "Place.Type").Choices);

        var fields = ScriptSchema.ForType("TPlace")!.Fields;
        var reference = Assert.Single(fields, f => f.Key == "Obj1" && f.Kind == ScriptFieldKind.ObjectRef);
        Assert.Equal("Place.Type", reference.PresentWhen);
        Assert.Equal([1, 2, 3, 4, 5], reference.PresentWhenValues);
        Assert.Equal("TPlanet", reference.RefTypeBy![1]);
        Assert.Equal("TPlanet", reference.RefTypeBy[2]);
        Assert.Equal("TStar", reference.RefTypeBy[3]);
        Assert.Equal("TItem", reference.RefTypeBy[4]);
        Assert.Equal("TGroup", reference.RefTypeBy[5]);
        Assert.False(reference.RefTypeBy.ContainsKey(6));

        // Type 6 reuses both keys for its coordinates: text the game reads as a number or as the name
        // of a variable holding one, so the field is a catalog over the document's variables.
        var x = Assert.Single(fields, f => f.Key == "Obj1" && f.Kind == ScriptFieldKind.Catalog);
        var y = Assert.Single(fields, f => f.Key == "Obj2");
        foreach (var (field, label) in new[] { (x, "X"), (y, "Y") })
        {
            Assert.Equal(label, field.Label);
            Assert.Equal(ScriptFieldKind.Catalog, field.Kind);
            Assert.Equal(ScriptSchema.VariableCategory, field.Category);
            Assert.Equal("Place.Type", field.PresentWhen);
            Assert.Equal([6], field.PresentWhenValues);
        }
    }

    [Fact]
    public void GroupRelationsAreChoices()
    {
        Assert.Same(ScriptValueTables.Relation, LinkField("TGroupLink", "Rel1").Choices);
        Assert.Same(ScriptValueTables.Relation, LinkField("TGroupLink", "Rel2").Choices);
        Assert.Equal(ScriptFieldKind.Choice, LinkField("TGroupLink", "Rel2").Kind);
    }

    [Fact]
    public void EveryChoiceAndFlagsFieldHasATable()
    {
        var all = ScriptSchema.ObjectTypes.Concat(ScriptSchema.LinkTypes).SelectMany(s => s.Fields.Select(f => (s.Type, f)));

        foreach ((string type, var field) in all)
        {
            if (field.Kind == ScriptFieldKind.Choice)
                Assert.True(field.Choices is not null || field.ChoicesBy is not null, $"{type}.{field.Key}");
            if (field.Kind == ScriptFieldKind.Flags)
                Assert.True(field.Bits is not null, $"{type}.{field.Key}");
            if (field.Kind == ScriptFieldKind.Catalog)
                Assert.False(string.IsNullOrEmpty(field.Category), $"{type}.{field.Key}");
            if (field.ChoicesBy is not null)
                Assert.NotNull(field.OptionsBy);
            if (field.RefTypeBy is not null)
                Assert.Equal(ScriptFieldKind.ObjectRef, field.Kind);
        }
    }

    /// <summary>
    /// A field without help leaves its row's glyph with an empty tooltip, which looks broken. Two
    /// sentences at most.
    /// <para>
    /// The cap was 200 because the help lived in a two-LINE strip under the card, and 200 was what
    /// fitted. P3 replaced that strip with a per-row tooltip, which wraps to its own width, so the
    /// old number no longer measures anything. 240 is what two sentences take when the second one
    /// has to explain a stored value the row cannot show — the Msg/Answer case, where hiding the
    /// read-only block moved its explanation onto the editable row. It is still a cap, and still
    /// two sentences: the point is that help is read at a glance, not that it fits 36 pixels.
    /// </para>
    /// </summary>
    [Fact]
    public void EveryFieldCarriesHelpAModderCanRead()
    {
        var all = ScriptSchema.ObjectTypes.Concat(ScriptSchema.LinkTypes).SelectMany(s => s.Fields.Select(f => (s.Type, f)));

        foreach ((string type, var field) in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(field.Help), $"{type}.{field.Key} has no help");
            Assert.True(field.Help.Length <= 240, $"{type}.{field.Key} help is {field.Help.Length} chars");
            Assert.EndsWith(".", field.Help);
        }
    }

    /// <summary>A row partner must be a real sibling in the same section, and never a Max half that
    /// its Min already consumed — or the row it names could be empty. A partner may still be absent
    /// under some selector value (a movement of None has no target); the leader then stands alone.</summary>
    [Fact]
    public void RowPartnersAreSiblingsInTheSameSection()
    {
        foreach (var schema in ScriptSchema.ObjectTypes.Concat(ScriptSchema.LinkTypes))
        {
            var consumed = schema.Fields.Where(f => f.PairWith is not null).Select(f => f.PairWith!).ToHashSet();
            foreach (var field in schema.Fields.Where(f => f.RowWith is not null))
            {
                var partner = Assert.Single(schema.Fields, f => f.Key == field.RowWith);
                Assert.Equal(field.Section, partner.Section);
                Assert.DoesNotContain(partner.Key, consumed);
                Assert.NotEqual(field.Key, partner.Key);
            }
        }

        // Ship and group carry no RowWith at all now: the owner asked for one property per row, so
        // the chains that put Weapon beside Speed and the three ratings on one line are gone.
        Assert.Null(Field("TGroup", "Weapon").RowWith);
        Assert.Null(Field("TGroup", "StatusWarriorMin").RowWith);
        // X and Y each hold a text box AND a picker; two of those on one 520px row squeeze the first
        // box to nothing, so they stack.
        Assert.Null(Assert.Single(ScriptSchema.ForType("TPlace")!.Fields, f => f.Label == "X").RowWith);
    }

    [Fact]
    public void TheTypesThisPlanDoesNotTouchKeepTheirKinds()
    {
        Assert.Equal(ScriptFieldKind.Enum, Field("TVar", "Var.Type").Kind);
        Assert.Equal(ScriptFieldKind.Int, Field("TStar", "Constellation").Kind);
        Assert.Equal(ScriptFieldKind.Int, Field("TState", "Attack.Count").Kind);
        Assert.Equal(ScriptFieldKind.Int, Field("TStarShip", "Count").Kind);
        Assert.Equal(ScriptFieldKind.Float, Field("TPlace", "Angle").Kind);
        Assert.Equal(ScriptFieldKind.Int, LinkField("TStarLink", "DistMin").Kind);
    }

    /// <summary>
    /// P3 rows 37/47/49/56. The message slot's carried expressions, the dialog ordinals and a code
    /// node's line count are all maintained by something other than the person editing — so they
    /// leave the dialog. They do NOT leave the schema: the writer emits every one of them, and a
    /// field deleted here is a payload key dropped on the next save.
    /// </summary>
    [Fact]
    public void TheCarriedFieldsAreHiddenAndStillDeclared()
    {
        foreach (string type in new[] { "TDialogMsg", "TDialogAnswer" })
        {
            Assert.True(Field(type, "Msg.Code").Hidden);
            Assert.True(Field(type, "Msg.Args").Hidden);
            Assert.True(Field(type, type == "TDialogMsg" ? "DMsg.Num" : "AMsg.Num").Hidden);

            // Still declared, and still read-only: hiding is presentation, not deletion.
            Assert.True(Field(type, "Msg.Code").ReadOnly);
        }

        foreach (string type in new[] { "Top", "Tif", "Twhile" })
        {
            Assert.True(Field(type, "Total.Lines").Hidden);
            Assert.Equal(ScriptFieldKind.Int, Field(type, "Total.Lines").Kind);
        }

        // Paired positive: the fields a modder DOES edit are not hidden, so the assertions above are
        // not passing because Hidden defaults to true.
        Assert.False(Field("TDialogMsg", "Msg").Hidden);
        Assert.False(Field("Top", "Code").Hidden);
        Assert.False(Field("TGroup", "Owner").Hidden);
    }

    /// <summary>
    /// P3 row 43. An Unknown variable's Init is never compiled — ScriptCompiler.ToScrVar's default
    /// arm builds a ScrVar with no value at all — so offering the row invites a modder to type
    /// something the game will never read. The selector is a string Enum, which IsPresent's integer
    /// path cannot express: it reads the sibling with ScriptPayload.Int and would see 0 for every
    /// type name alike.
    /// </summary>
    [Fact]
    public void AVariablesInitialValueIsAbsentForAnUnknownType()
    {
        var init = Field("TVar", "Init");
        Assert.Equal("Var.Type", init.PresentWhen);
        Assert.Equal(["Int", "Dword", "Str", "Float", "Array"], init.PresentWhenText);
        Assert.Null(init.PresentWhenValues);

        var payload = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (string type in new[] { "Int", "Dword", "Str", "Float", "Array" })
        {
            ScriptPayload.SetText(payload, "Var.Type", type);
            Assert.True(ScriptSchema.IsPresent(init, payload), type);
        }

        ScriptPayload.SetText(payload, "Var.Type", "Unknown");
        Assert.False(ScriptSchema.IsPresent(init, payload));
    }

    [Fact]
    public void ATextPresenceRuleDoesNotDisturbTheIntegerOnes()
    {
        // The two rules are independent: a field with only PresentWhenValues keeps reading its
        // sibling as an integer, and a field with neither is unconditionally present.
        var byInt = Field("TItem", "Level");
        Assert.Null(byInt.PresentWhenText);

        var payload = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        ScriptPayload.SetInt(payload, "Class", 1);
        Assert.True(ScriptSchema.IsPresent(byInt, payload));
        ScriptPayload.SetInt(payload, "Class", 4);
        Assert.False(ScriptSchema.IsPresent(byInt, payload));

        Assert.True(ScriptSchema.IsPresent(Field("TVar", "Global"), payload));
    }

    /// <summary>
    /// P3 row 71. Level is a technology level, 1 to 8 — a number box invited 0 and 99, neither of
    /// which the game means anything by. The STORED value does not change: WriteScalar routes Int
    /// and Choice through the same ScriptPayload.SetInt. TheItemPagesBecomePresenceRules already
    /// pins PresentWhenValues and a Choice retype does not disturb it, so this is a new test rather
    /// than an edit to that one.
    /// </summary>
    [Fact]
    public void AnItemsLevelIsPickedFromTheTechnologyLadder()
    {
        var level = Field("TItem", "Level");
        Assert.Equal(ScriptFieldKind.Choice, level.Kind);
        Assert.Same(ScriptValueTables.TechLevel, level.Choices);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], ScriptValueTables.TechLevel.Select(c => c.Value));
        Assert.All(
            ScriptValueTables.TechLevel,
            c => Assert.Equal(c.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), c.LabelEn)
        );

        // Unchanged by the retype: which classes offer the row at all.
        Assert.Equal("Class", level.PresentWhen);
        Assert.Equal([0, 1], level.PresentWhenValues);

        // Paired positive: Size beside it is still a plain integer, so the retype was targeted.
        Assert.Equal(ScriptFieldKind.Int, Field("TItem", "Size").Kind);
    }
}
