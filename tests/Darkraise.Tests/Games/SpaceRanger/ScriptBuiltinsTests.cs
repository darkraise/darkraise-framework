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

    [Fact]
    public void EveryRegisteredBuiltinRendersASignature()
    {
        Assert.Equal(647, ScriptBuiltins.All.Count);
        foreach (var builtin in ScriptBuiltins.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(builtin.Signature), builtin.Name);
            Assert.Contains(builtin.Name + "(", builtin.Signature, StringComparison.Ordinal);
            Assert.EndsWith(")", builtin.Signature, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MostBuiltinsCarryARussianDescriptionAndSomeCarryTypes()
    {
        Assert.Equal(641, ScriptBuiltins.All.Count(b => b.DescriptionRu is not null));
        Assert.Equal(641, ScriptBuiltins.All.Count(b => b.DescriptionEn is not null));
        Assert.Equal(568, ScriptBuiltins.All.Count(b => b.Parameters.Count > 0));
        Assert.Equal(49, ScriptBuiltins.All.Count(b => b.Parameters.Any(p => p.Type is not null)));
        Assert.Equal(39, ScriptBuiltins.All.Count(b => b.ReturnType is not null));
        Assert.All(ScriptBuiltins.All, b => Assert.False(b.EnglishVerified));
    }

    [Fact]
    public void DistTakesTwoTypedParametersFromCfgTxt()
    {
        var dist = ScriptBuiltins.Find("Dist");

        Assert.NotNull(dist);
        Assert.Equal("int", dist.ReturnType);
        Assert.Equal(2, dist.Parameters.Count);
        Assert.Equal("a", dist.Parameters[0].Name);
        Assert.Equal("b", dist.Parameters[1].Name);
        Assert.All(dist.Parameters, p => Assert.Equal("<Ship,Place,Star,Planet>", p.Type));
        Assert.All(dist.Parameters, p => Assert.False(p.Optional));
        Assert.All(dist.Parameters, p => Assert.NotNull(p.DescriptionRu));
        Assert.All(dist.Parameters, p => Assert.NotNull(p.DescriptionEn));
        Assert.Equal("int Dist(<Ship,Place,Star,Planet> a, <Ship,Place,Star,Planet> b)", dist.Signature);
    }

    [Fact]
    public void ChangeStateTakesItsParametersFromTheRussianListWithTheOptionalBlockApplied()
    {
        var changeState = ScriptBuiltins.Find("ChangeState");

        Assert.NotNull(changeState);
        Assert.Null(changeState.ReturnType);
        Assert.Equal(2, changeState.Parameters.Count);
        Assert.All(changeState.Parameters, p => Assert.Null(p.Type));
        Assert.False(changeState.Parameters[0].Optional);
        Assert.True(changeState.Parameters[1].Optional);
        Assert.All(changeState.Parameters, p => Assert.NotNull(p.DescriptionRu));
        Assert.Equal("ChangeState(a, [b])", changeState.Signature);
    }

    [Fact]
    public void ShipMoneyMergesTheCfgTypesWithTheRussianText()
    {
        var shipMoney = ScriptBuiltins.Find("ShipMoney");

        Assert.NotNull(shipMoney);
        Assert.Equal("int ShipMoney(<Ship> a, [int b])", shipMoney.Signature);
    }

    [Fact]
    public void ABuiltinNeitherReferenceDescribesHasNullTextAndStillRendersASignature()
    {
        var orphan = ScriptBuiltins.Find("HaveCommunicator");

        Assert.NotNull(orphan);
        Assert.Null(orphan.DescriptionEn);
        Assert.Null(orphan.DescriptionRu);
        Assert.Null(orphan.ReturnType);
        Assert.Empty(orphan.Parameters);
        Assert.False(orphan.ArityKnown);
        Assert.Equal("HaveCommunicator()", orphan.Signature);
        Assert.Equal("arity unknown", ScriptBuiltins.ArityText(orphan));
    }
}
