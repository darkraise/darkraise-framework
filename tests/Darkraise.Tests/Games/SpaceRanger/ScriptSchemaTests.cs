namespace Darkraise.Tests.Games.SpaceRanger;

using System.Collections.Generic;
using System.Linq;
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
        Assert.Equal(Enumerable.Range(1, 8), ScriptValueTables.Owner.Select(c => c.Value));
        Assert.Equal([1, 2, 3], ScriptValueTables.Economy.Select(c => c.Value));
        Assert.Equal(Enumerable.Range(1, 5), ScriptValueTables.Government.Select(c => c.Value));
        Assert.Equal(Enumerable.Range(1, 30), ScriptValueTables.ShipType.Select(c => c.Value));
    }

    [Fact]
    public void TheRaceAndOwnerBitsCarryEmblemsAndRussianNames()
    {
        Assert.Equal("Race/2EmMaloc", At(ScriptValueTables.Race, 1).Icon);
        Assert.Equal("Малоки", At(ScriptValueTables.Race, 1).LabelRu);
        Assert.Equal("Gaal", At(ScriptValueTables.Race, 5).LabelEn);

        Assert.Equal("Kling", At(ScriptValueTables.Owner, 6).LabelEn);
        Assert.Equal("Race/2EmNone", At(ScriptValueTables.Owner, 7).Icon);
        Assert.Equal("ByPlayer", At(ScriptValueTables.Owner, 8).Key);
        Assert.Null(At(ScriptValueTables.Owner, 8).Icon);
    }

    [Fact]
    public void TheShipTypeBitsFollowTheClanMajorOrderOfTheOriginalForm()
    {
        Assert.Equal("Ranger", At(ScriptValueTables.ShipType, 1).LabelEn);
        Assert.Equal("Diplomat", At(ScriptValueTables.ShipType, 6).LabelEn);
        Assert.Equal("K0 Blazer", At(ScriptValueTables.ShipType, 7).LabelEn);
        Assert.Equal("K5 Blazer", At(ScriptValueTables.ShipType, 12).LabelEn);
        Assert.Equal("K0 Keller", At(ScriptValueTables.ShipType, 13).LabelEn);
        Assert.Equal("K5 Keller", At(ScriptValueTables.ShipType, 18).LabelEn);
        Assert.Equal("K0 Terron", At(ScriptValueTables.ShipType, 19).LabelEn);
        Assert.Equal("K5 Terron", At(ScriptValueTables.ShipType, 24).LabelEn);
        Assert.Equal("Tranclucator", At(ScriptValueTables.ShipType, 25).LabelEn);
        Assert.Equal("Bit 26", At(ScriptValueTables.ShipType, 26).LabelEn);
        Assert.Equal("Bit 30", At(ScriptValueTables.ShipType, 30).LabelEn);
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
        Assert.Equal("DefGenerator", At(ScriptValueTables.EquipmentType, 6).LabelEn);
        Assert.Equal(Enumerable.Range(0, 18), ScriptValueTables.WeaponType.Select(c => c.Value));
        Assert.Equal("Photon gun", At(ScriptValueTables.WeaponType, 0).LabelEn);
        Assert.Equal("Eyes of Machpella", At(ScriptValueTables.WeaponType, 14).LabelEn);
        Assert.Equal("Weapon 18", At(ScriptValueTables.WeaponType, 17).LabelEn);
        Assert.Equal(Enumerable.Range(0, 10), ScriptValueTables.GoodsType.Select(c => c.Value));
        Assert.Equal("Protoplasm", At(ScriptValueTables.GoodsType, 9).LabelEn);
        Assert.Equal(Enumerable.Range(0, 31), ScriptValueTables.ArtifactType.Select(c => c.Value));
        Assert.Equal("ArtefactHull", At(ScriptValueTables.ArtifactType, 0).LabelEn);
        Assert.Equal("ArtefactTranclucator", At(ScriptValueTables.ArtifactType, 15).LabelEn);
        Assert.Equal("Artefact 30", At(ScriptValueTables.ArtifactType, 30).LabelEn);
    }

    [Fact]
    public void TheSmallValueTablesMatchTheirForms()
    {
        Assert.Equal(Enumerable.Range(0, 6), ScriptValueTables.Move.Select(c => c.Value));
        Assert.Equal("Landing", At(ScriptValueTables.Move, 4).LabelEn);
        Assert.Equal("Free", At(ScriptValueTables.Move, 5).LabelEn);

        Assert.Equal(Enumerable.Range(0, 7), ScriptValueTables.PlaceType.Select(c => c.Value));
        Assert.Equal("From group", At(ScriptValueTables.PlaceType, 5).LabelEn);
        Assert.Equal("Type 6", At(ScriptValueTables.PlaceType, 6).LabelEn);

        Assert.Equal(Enumerable.Range(0, 6), ScriptValueTables.EtherType.Select(c => c.Value));
        Assert.Equal("QuestCancel", At(ScriptValueTables.EtherType, 5).LabelEn);

        Assert.Equal(["Any", "Yes", "No"], ScriptValueTables.Weapon.Select(c => c.LabelEn));
        Assert.Equal(Enumerable.Range(0, 8), ScriptValueTables.CargoHook.Select(c => c.Value));
        Assert.Equal("Any", At(ScriptValueTables.CargoHook, 0).LabelEn);
        Assert.Equal("7", At(ScriptValueTables.CargoHook, 7).LabelEn);

        Assert.Equal(["War", "Bad", "Normal", "Good", "Best", "No change"], ScriptValueTables.Relation.Select(c => c.LabelEn));

        Assert.Equal(Enumerable.Range(0, 8), ScriptValueTables.OwnerIndex.Select(c => c.Value));
        Assert.Equal("None", At(ScriptValueTables.OwnerIndex, 6).LabelEn);
        Assert.Equal("PirateClan", At(ScriptValueTables.OwnerIndex, 7).Key);
    }
}
