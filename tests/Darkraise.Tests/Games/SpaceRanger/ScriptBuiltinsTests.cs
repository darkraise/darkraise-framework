namespace Darkraise.Tests.Games.SpaceRanger;

using Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

public sealed class ScriptBuiltinsTests
{
    [Fact]
    public void ANewBuiltinHasNoMetadataAndAnEmptySignature()
    {
        var builtin = new ScriptBuiltin("GRun", -1, -1);

        Assert.Null(builtin.ReturnType);
        Assert.Null(builtin.DescriptionEn);
        Assert.Null(builtin.DescriptionRu);
        Assert.False(builtin.EnglishVerified);
        Assert.Empty(builtin.Parameters);
        Assert.Equal("GRun()", builtin.Signature);
    }

    [Fact]
    public void ATypedBuiltinRendersItsReturnTypeAndTypedParameters()
    {
        var builtin = new ScriptBuiltin("Dist", 2, 2)
        {
            ReturnType = "int",
            Parameters =
            [
                new("a", "<Ship,Place,Star,Planet>", "the first object", "первый объект", false),
                new("b", "<Ship,Place,Star,Planet>", "the second object", "второй объект", false),
            ],
        };

        Assert.Equal("int Dist(<Ship,Place,Star,Planet> a, <Ship,Place,Star,Planet> b)", builtin.Signature);
    }

    [Fact]
    public void AnOptionalParameterIsBracketedAndAnUntypedOneShowsItsNameAlone()
    {
        var builtin = new ScriptBuiltin("ChangeState", 1, 2)
        {
            Parameters = [new("a", null, null, null, false), new("b", null, null, null, true)],
        };

        Assert.Equal("ChangeState(a, [b])", builtin.Signature);
    }

    [Fact]
    public void AnEmptyTypeIsTreatedAsNoTypeAndAnEmptyReturnTypeIsOmitted()
    {
        var builtin = new ScriptBuiltin("Rnd", 2, 3)
        {
            ReturnType = "",
            Parameters = [new("min", "", null, null, false), new("max", "", null, null, false)],
        };

        Assert.Equal("Rnd(min, max)", builtin.Signature);
    }

    [Fact]
    public void MetadataDoesNotDisturbTheExistingArityMembers()
    {
        var builtin = new ScriptBuiltin("ShipMoney", 1, 2)
        {
            ReturnType = "int",
            DescriptionEn = "Returns or sets a ship's current money",
            DescriptionRu = "возвращает или устанавливает текущее количество денег корабля",
            EnglishVerified = true,
            Parameters = [new("a", "<Ship>", "the ship", "корабль", false), new("b", "int", "the amount", "количество", true)],
        };

        Assert.True(builtin.ArityKnown);
        Assert.False(builtin.ArityIsFixed);
        Assert.Equal("1-2 arguments", ScriptBuiltins.ArityText(builtin));
        Assert.True(builtin.EnglishVerified);
        Assert.Equal("int ShipMoney(<Ship> a, [int b])", builtin.Signature);
    }

    [Fact]
    public void TwoBuiltinsWithTheSameMetadataStayEqualAfterReadingTheSignature()
    {
        var first = new ScriptBuiltin("Dist", 2, 2) { ReturnType = "int", Parameters = [new("a", "<Ship>", null, null, false)] };
        var second = new ScriptBuiltin("Dist", 2, 2) { ReturnType = "int", Parameters = [new("a", "<Ship>", null, null, false)] };

        _ = first.Signature;

        Assert.Equal(first.ReturnType, second.ReturnType);
        Assert.Equal(first.Signature, second.Signature);
    }
}
