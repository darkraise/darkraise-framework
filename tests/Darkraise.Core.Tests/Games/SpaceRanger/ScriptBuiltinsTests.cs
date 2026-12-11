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
    public void ReadingTheSignatureChangesNothingAboutTheBuiltin()
    {
        var builtin = new ScriptBuiltin("Dist", 2, 2)
        {
            ReturnType = "int",
            Parameters = [new("a", "<Ship>", null, null, false)],
        };

        string first = builtin.Signature;
        string second = builtin.Signature;

        // Recomputed per read, so the two must agree and nothing else may have moved.
        Assert.Equal(first, second);
        Assert.Equal("int", builtin.ReturnType);
        Assert.Single(builtin.Parameters);
    }

    [Fact]
    public void TwoBuiltinsWithTheSameMetadataAreNotEqualRecords()
    {
        var first = new ScriptBuiltin("Dist", 2, 2) { ReturnType = "int", Parameters = [new("a", "<Ship>", null, null, false)] };
        var second = new ScriptBuiltin("Dist", 2, 2) { ReturnType = "int", Parameters = [new("a", "<Ship>", null, null, false)] };

        // Parameters is an interface reference, so the generated equality compares it by identity.
        // Pinned because it is surprising, and because nothing may be built on record equality here.
        Assert.NotEqual(first, second);
        Assert.Equal(first.Signature, second.Signature);

        // A builtin with no parameters uses the same empty array, so that pair does compare equal.
        Assert.Equal(new ScriptBuiltin("GRun", -1, -1), new ScriptBuiltin("GRun", -1, -1));
    }

    [Fact]
    public void EveryRegisteredBuiltinRendersASignature()
    {
        Assert.Equal(645, ScriptBuiltins.All.Count);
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
        Assert.Equal(570, ScriptBuiltins.All.Count(b => b.Parameters.Count > 0));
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
        var orphan = ScriptBuiltins.Find("ShipCanUseEq");

        Assert.NotNull(orphan);
        Assert.Null(orphan.DescriptionEn);
        Assert.Null(orphan.DescriptionRu);
        Assert.Null(orphan.ReturnType);
        Assert.Empty(orphan.Parameters);

        // Arity comes from the Pascal body, so it is known even when neither reference names the
        // arguments; with no parameter metadata the signature still renders, just empty-handed.
        Assert.True(orphan.ArityKnown);
        Assert.Equal("ShipCanUseEq()", orphan.Signature);
        Assert.Equal("2 arguments", ScriptBuiltins.ArityText(orphan));
    }

    [Fact]
    public void TheRussianListExtendsTheShapeCfgTxtStopsShortOf()
    {
        // cfg.txt names one argument for Hit; the Russian list documents three, and the registered
        // arity reaches three too. The shorter reference must not truncate the longer one.
        var hit = ScriptBuiltins.Find("Hit");

        Assert.NotNull(hit);
        Assert.Equal(3, hit.Parameters.Count);

        // cfg still wins where it speaks: only the argument it names carries a type.
        Assert.Equal("<Ship>", hit.Parameters[0].Type);
        Assert.Null(hit.Parameters[1].Type);
        Assert.Null(hit.Parameters[2].Type);

        // And the recovered arguments keep the text that documents them, in both languages.
        Assert.All(hit.Parameters, p => Assert.NotNull(p.DescriptionRu));
        Assert.All(hit.Parameters, p => Assert.NotNull(p.DescriptionEn));
    }

    [Fact]
    public void ACommentedOutRegistrationIsNotABuiltin()
    {
        // Both lines exist in aScriptFun.pas as `//va.Add(...)`, so the engine never exposes them.
        Assert.Null(ScriptBuiltins.Find("HaveCommunicator"));
        Assert.Null(ScriptBuiltins.Find("ScenarioState"));
    }

    [Fact]
    public void AGuardThatAppliesADefaultDoesNotMakeAnArgumentRequired()
    {
        // SF_MessageBox raises only on `High(av) < 1`; its `< 2`, `< 3` and `< 4` guards each apply
        // a default, which proves those arguments are optional rather than mandatory.
        var messageBox = ScriptBuiltins.Find("MessageBox");

        Assert.NotNull(messageBox);
        Assert.Equal(1, messageBox.MinArity);
        Assert.Equal(4, messageBox.MaxArity);
        Assert.Equal("1-4 arguments", ScriptBuiltins.ArityText(messageBox));

        // SF_Hit raises on nothing at all, yet reads av[3].
        var hit = ScriptBuiltins.Find("Hit");

        Assert.NotNull(hit);
        Assert.Equal(0, hit.MinArity);
        Assert.Equal(3, hit.MaxArity);
    }
}
