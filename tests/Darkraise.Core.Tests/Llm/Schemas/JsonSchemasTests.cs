using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Llm;
using Darkraise.Llm.Schemas;

namespace Darkraise.Tests.Llm.Schemas;

public sealed class JsonSchemasTests
{
    private const string FindingSchema = """
        {"type":"object","properties":{"Wrong":{"type":"string","description":"The wrong words, exactly as in the text"},"Right":{"type":"string"},"Kind":{"type":"string","enum":["Spelling","Grammar"]}},"required":["Wrong","Right","Kind"],"additionalProperties":false}
        """;

    // The output format of the structured output guide, whose members and rules are those that Finding exports.
    private static readonly JsonObject Proofread = Parse(
        """
        {"type":"object","properties":{"errors":{"type":"array","items":{"type":"object","properties":{"wrong":{"type":"string"},"right":{"type":"string"},"note":{"type":["string","null"]}},"required":["wrong","right","note"],"additionalProperties":false}}},"required":["errors"],"additionalProperties":false}
        """
    );

    [Theory]
    [InlineData("Count", """{"type":"integer"}""")]
    [InlineData("Total", """{"type":["integer","null"]}""")]
    [InlineData("Share", """{"type":"number"}""")]
    [InlineData("Weight", """{"type":["number","null"]}""")]
    [InlineData("Price", """{"type":"number"}""")]
    [InlineData("IsNew", """{"type":"boolean"}""")]
    [InlineData("Text", """{"type":"string"}""")]
    [InlineData("Note", """{"type":["string","null"]}""")]
    [InlineData("At", """{"type":"string","format":"date-time"}""")]
    [InlineData("Day", """{"type":["string","null"],"format":"date"}""")]
    [InlineData("Time", """{"type":"string","format":"time"}""")]
    [InlineData("Id", """{"type":"string","format":"uuid"}""")]
    [InlineData("Link", """{"type":"string"}""")]
    [InlineData("Length", """{"type":"string"}""")]
    [InlineData("Data", """{"type":"string"}""")]
    [InlineData("Kind", """{"type":"string","enum":["Spelling","Grammar"]}""")]
    [InlineData("OtherKind", """{"anyOf":[{"type":"string","enum":["Spelling","Grammar"]},{"type":"null"}]}""")]
    [InlineData("First", FindingSchema)]
    [InlineData("Second", $$"""{"anyOf":[{{FindingSchema}},{"type":"null"}]}""")]
    [InlineData("Numbers", """{"type":"array","items":{"type":"integer"}}""")]
    [InlineData("Findings", $$"""{"anyOf":[{"type":"array","items":{{FindingSchema}}},{"type":"null"}]}""")]
    [InlineData(
        "Place",
        """{"type":"object","properties":{"Line":{"type":"integer"}},"required":["Line"],"additionalProperties":false}"""
    )]
    [InlineData(
        "OtherPlace",
        """{"anyOf":[{"type":"object","properties":{"Line":{"type":"integer"}},"required":["Line"],"additionalProperties":false},{"type":"null"}]}"""
    )]
    [InlineData("Style", """{"type":"string"}""")]
    [InlineData("Language", """{"type":"string","description":"One of en, ru"}""")]
    public void For_WritesTheClosedFormOfEachKindOfMember(string member, string expected)
    {
        AssertSame(Parse(expected), JsonSchemas.For(SchemaJson.Default.Everything)["properties"]![member]);
    }

    [Fact]
    public void For_RequiresEveryMemberAndAllowsNoOther()
    {
        var schema = JsonSchemas.For(SchemaJson.Default.Everything);

        Assert.Equal(["type", "properties", "required", "additionalProperties"], schema.Select(member => member.Key));
        AssertSame("object", schema["type"]);
        AssertSame(false, schema["additionalProperties"]);
        Assert.Equal(
            schema["properties"]!.AsObject().Select(member => member.Key),
            schema["required"]!.AsArray().Select(name => name!.GetValue<string>())
        );
    }

    [Theory]
    [InlineData("count", """{"type":"integer"}""")]
    [InlineData("total", """{"type":["integer","null"]}""")]
    [InlineData("share", """{"type":"number"}""")]
    [InlineData("weight", """{"type":["number","null"]}""")]
    [InlineData("price", """{"type":"number"}""")]
    [InlineData("numbers", """{"type":"array","items":{"type":"integer"}}""")]
    public void For_WritesANumberAloneWhereTheTypeAlsoReadsItFromText(string member, string expected)
    {
        AssertSame(Parse(expected), JsonSchemas.For(WebSchemaJson.Default.Everything)["properties"]![member]);
    }

    [Fact]
    public void For_WritesATypeInFullAtEachOfItsPlaces()
    {
        const string Findings = $$"""{"type":"array","items":{{FindingSchema}}}""";
        const string Correction =
            $$"""{"type":"object","properties":{"Findings":{{Findings}}},"required":["Findings"],"additionalProperties":false}""";

        AssertSame(
            Parse(
                $$$"""{"Before":{{{FindingSchema}}},"Added":{{{Findings}}},"Removed":{{{Findings}}},"After":{"anyOf":[{{{FindingSchema}}},{"type":"null"}]}}"""
            ),
            JsonSchemas.For(SchemaJson.Default.Change)["properties"]
        );
        AssertSame(
            Parse(
                $$$"""{"Before":{"anyOf":[{{{FindingSchema}}},{"type":"null"}]},"After":{{{FindingSchema}}},"Added":{"anyOf":[{{{Findings}}},{"type":"null"}]},"Removed":{{{Findings}}}}"""
            ),
            JsonSchemas.For(SchemaJson.Default.Replacement)["properties"]
        );
        AssertSame(
            Parse($$"""{"First":{{Correction}},"Second":{{Correction}}}"""),
            JsonSchemas.For(SchemaJson.Default.TwoOfOne)["properties"]
        );
    }

    [Fact]
    public void For_KeepsAListThatIsFilledWithoutASetter()
    {
        var schema = JsonSchemas.For(SchemaJson.Default.WithPopulated);
        var problem = JsonSchemas.Read(
            JsonText.Parse("""{"Names":["a","b"]}"""),
            SchemaJson.Default.WithPopulated,
            out var value
        );

        AssertSame(Parse("""{"Names":{"type":"array","items":{"type":"string"}}}"""), schema["properties"]);
        Assert.Null(problem);
        Assert.Equal(["a", "b"], value!.Names);
    }

    [Fact]
    public void For_TakesATypeWithoutMembersForAToolWithoutArguments()
    {
        AssertSame(
            Parse("""{"type":"object","properties":{},"required":[],"additionalProperties":false}"""),
            JsonSchemas.For(SchemaJson.Default.WithNothing)
        );
    }

    [Fact]
    public void For_LeavesOutListsThatAreOnlyRead()
    {
        AssertSame(new JsonArray("Title"), JsonSchemas.For(SchemaJson.Default.WithReadableList)["required"]);
    }

    [Fact]
    public void For_LeavesOutWhatAModelCannotFill()
    {
        var schema = JsonSchemas.For(SchemaJson.Default.WithComputed);

        AssertSame(Parse("""{"First":{"type":"string"}}"""), schema["properties"]);
        AssertSame(new JsonArray("First"), schema["required"]);
    }

    [Fact]
    public void For_KeepsAMemberThatOnlyTheConstructorSets()
    {
        AssertSame(Parse("""{"Value":{"type":"integer"}}"""), JsonSchemas.For(SchemaJson.Default.Percentage)["properties"]);
    }

    [Fact]
    public void For_WrapsARootThatIsNoObject()
    {
        AssertSame(
            Parse(
                $$$"""{"type":"object","properties":{"result":{"type":"array","items":{{{FindingSchema}}}}},"required":["result"],"additionalProperties":false}"""
            ),
            JsonSchemas.For(SchemaJson.Default.ListFinding)
        );
        Assert.NotNull(JsonSchemas.For(SchemaJson.Default.NullablePlace)["properties"]!["result"]!["anyOf"]);
    }

    [Fact]
    public void For_GivesEachCallerACopy()
    {
        JsonSchemas.For(SchemaJson.Default.ListFinding).Clear();

        Assert.NotNull(JsonSchemas.For(SchemaJson.Default.ListFinding)["properties"]);
    }

    public static TheoryData<JsonTypeInfo, string, string> UnfitTypes =>
        new()
        {
            { SchemaJson.Default.Tree, "Tree.Children[]", "recursive" },
            { SchemaJson.Default.WithoutSetter, "WithoutSetter.Findings", "setter" },
            { SchemaJson.Default.WithNothingToSet, "WithNothingToSet", "can be set" },
            { SchemaJson.Default.WithTuple, "WithTuple.Pair", "tuple" },
            { SchemaJson.Default.WithFlags, "WithFlags.Styles", "flags" },
            { SchemaJson.Default.WithDictionary, "WithDictionary.Terms", "dictionary" },
            { SchemaJson.Default.WithAnything, "WithAnything.Value", "any JSON" },
            { SchemaJson.Default.WithObject, "WithObject.Value", "any JSON" },
            { SchemaJson.Default.WithUntyped, "WithUntyped.Values[]", "any JSON" },
            { SchemaJson.Default.Drawing, "Drawing.Shape", "polymorphic" },
            { SchemaJson.Default.WithInterface, "WithInterface.Owner", "abstract" },
            { NumberedEnumJson.Default.Finding, "Finding.Kind", "UseStringEnumConverter" },
        };

    [Theory]
    [MemberData(nameof(UnfitTypes))]
    public void For_RefusesATypeThatNoProviderTakes(JsonTypeInfo type, string place, string reason)
    {
        var refusal = Assert.Throws<ArgumentException>(() => JsonSchemas.For(type));

        Assert.StartsWith($"{place} has no JSON Schema", refusal.Message);
        Assert.Contains(reason, refusal.Message);
    }

    [Theory]
    [InlineData("""{"errors":[]}""", null)]
    [InlineData("""{"errors":[{"wrong":"She go","right":"She goes","note":null}]}""", null)]
    [InlineData("""{"errors":[{"wrong":"She go","right":"She goes","note":"verb"}],"count":1}""", null)]
    [InlineData("""{"errors":[{"wrong":"She go","right":"She goes"}]}""", null)]
    [InlineData("""{"errors":[{"wrong":"a","right":"b"},{"wrong":"She go"}]}""", "$.errors[1].right is missing")]
    [InlineData("""{"errors":[{"wrong":null,"right":"b"}]}""", "$.errors[0].wrong is of type null, not string")]
    [InlineData("""{"errors":[{"wrong":"a","right":"b","note":7}]}""", "$.errors[0].note is of type number, not string or null")]
    [InlineData("""{"errors":{}}""", "$.errors is of type object, not array")]
    [InlineData("[]", "$ is of type array, not object")]
    [InlineData("true", "$ is of type boolean, not object")]
    public void FindMismatch_NamesTheFirstPlaceThatDoesNotFit(string json, string? expected)
    {
        Assert.Equal(expected, JsonSchemas.FindMismatch(JsonText.Parse(json), Proofread));
    }

    [Theory]
    [InlineData("""{"type":"string","enum":["Spelling","Grammar"]}""", "\"Style\"", "$ is none of Spelling, Grammar")]
    [InlineData("""{"type":"string","enum":["Spelling","Grammar"]}""", "\"Grammar\"", null)]
    [InlineData("""{"type":"integer"}""", "1.5", "$ is of type number, not integer")]
    [InlineData("""{"type":"integer"}""", "1e3", "$ is of type number, not integer")]
    [InlineData("""{"type":"integer"}""", "-12", null)]
    [InlineData("""{"type":"number"}""", "1.5", null)]
    [InlineData("""{"type":"boolean"}""", "false", null)]
    [InlineData("""{"type":"boolean"}""", "\"false\"", "$ is of type string, not boolean")]
    [InlineData("""{"anyOf":[{"type":"array","items":{"type":"integer"}},{"type":"null"}]}""", "null", null)]
    [InlineData(
        """{"anyOf":[{"type":"array","items":{"type":"integer"}},{"type":"null"}]}""",
        "[1,\"2\"]",
        "$[1] is of type string, not integer"
    )]
    public void FindMismatch_ChecksEachKindOfSchema(string schema, string json, string? expected)
    {
        Assert.Equal(expected, JsonSchemas.FindMismatch(JsonText.Parse(json), Parse(schema)));
    }

    [Theory]
    [InlineData("""{"result":[{"Wrong":"She go","Right":"She goes","Kind":"Grammar"}]}""")]
    [InlineData("""[{"Wrong":"She go","Right":"She goes","Kind":"Grammar"}]""")]
    public void Read_TakesAWrappedAndABareValue(string json)
    {
        var problem = JsonSchemas.Read(JsonText.Parse(json), SchemaJson.Default.ListFinding, out var findings);

        Assert.Null(problem);
        Assert.Equal(new Finding("She go", "She goes", FindingKind.Grammar), Assert.Single(findings!));
    }

    [Theory]
    [InlineData("""{"result":[{"Wrong":"She go"}]}""", "$.result[0].Right is missing")]
    [InlineData("""[{"Wrong":"She go"}]""", "$[0].Right is missing")]
    [InlineData("""{"findings":[]}""", "$ is of type object, not array")]
    [InlineData("""{"result":null}""", "$.result is of type null, not array")]
    public void Read_NamesThePlaceInTheJsonAsItWasWritten(string json, string expected)
    {
        Assert.Equal(expected, JsonSchemas.Read(JsonText.Parse(json), SchemaJson.Default.ListFinding, out var findings));
        Assert.Null(findings);
    }

    [Theory]
    [InlineData("""{"result":null}""", null)]
    [InlineData("null", null)]
    [InlineData("""{"result":{"Line":3}}""", 3)]
    [InlineData("""{"Line":3}""", 3)]
    public void Read_TakesNullForARootThatMayBeNull(string json, int? line)
    {
        Assert.Null(JsonSchemas.Read(JsonText.Parse(json), SchemaJson.Default.NullablePlace, out var place));
        Assert.Equal(line, place?.Line);
    }

    [Fact]
    public void Read_TakesAMissingMemberThatMayBeNullAsNull()
    {
        var problem = JsonSchemas.Read(
            JsonText.Parse("""{"Text":"a","Items":[{},{"Number":2}]}"""),
            SchemaJson.Default.WithRequired,
            out var value
        );

        Assert.Null(problem);
        Assert.Null(value!.Note);
        Assert.Equal([null, 2], value.Items.Select(item => item.Number));
    }

    [Fact]
    public void Read_NamesAMemberInAnotherCaseThatTheTypeWouldNotRead()
    {
        var problem = JsonSchemas.Read(
            JsonText.Parse("""{"Text":"a","note":"b","Items":[]}"""),
            SchemaJson.Default.WithRequired,
            out _
        );

        Assert.Equal("$.Note is missing; the answer has 'note'", problem);
    }

    [Fact]
    public void Read_KeepsAMemberThatTheTypeAlsoReadsInAnotherCase()
    {
        var problem = JsonSchemas.Read(
            JsonText.Parse("""{"text":"a","Note":"b","items":[]}"""),
            WebSchemaJson.Default.WithRequired,
            out var value
        );

        Assert.Null(problem);
        Assert.Equal("b", value!.Note);
    }

    [Fact]
    public void Read_GivesTheRefusalOfTheDeserializerAndOfTheTypeItself()
    {
        var tooLarge = JsonSchemas.Read(JsonText.Parse("""{"Value":99999999999}"""), SchemaJson.Default.Percentage, out _);
        var refused = JsonSchemas.Read(JsonText.Parse("""{"Value":101}"""), SchemaJson.Default.Percentage, out _);

        Assert.Contains("$.Value", tooLarge!);
        Assert.Contains("101", refused!);
    }

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    private static void AssertSame(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected {expected?.ToJsonString()}, got {actual?.ToJsonString()}");
}
