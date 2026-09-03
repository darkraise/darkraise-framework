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
}
