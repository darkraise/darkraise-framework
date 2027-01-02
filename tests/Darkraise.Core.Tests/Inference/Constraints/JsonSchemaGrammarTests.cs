using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Inference.Constraints;
using Darkraise.Llm.Schemas;
using Darkraise.Tests.Llm.Schemas;
using static Darkraise.Tests.Inference.Constraints.Vocabulary;

namespace Darkraise.Tests.Inference.Constraints;

public sealed class JsonSchemaGrammarTests
{
    private const string Person =
        """{"type":"object","properties":{"name":{"type":"string"},"age":{"type":"integer"},"tags":{"type":"array","items":{"type":"string"}}},"required":["name"]}""";

    private const string Open =
        """{"properties":{"a":{"const":1},"ab":{"const":2},"é":{"const":3},"x\"":{"const":4}},"required":["ab"],"additionalProperties":{"type":"null"}}""";

    private const string Tree =
        """{"$ref":"#/$defs/a~1b%20c","$defs":{"a/b c":{"type":"object","properties":{"left":{"anyOf":[{"$ref":"#/$defs/a~1b c"},{"type":"null"}]}},"required":["left"]}}}""";

    [Theory]
    [InlineData(Person, """{"name":"A"}""")]
    [InlineData(Person, """{"name":"A","age":-1}""")]
    [InlineData(Person, """{"name": "A", "tags": ["x", "y"]}""")]
    [InlineData(Person, "\n\n{\n  \"name\": \"A\",\n  \"age\": 30,\n  \"tags\": [\n    \"x\"\n  ]\n}")]
    [InlineData(Open, """{"ab":2}""")]
    [InlineData(Open, """{"a":1,"ab":2,"é":3,"x\"":4,"":null,"abc":null,"b":null,"éé":null,"è":null,"я":null,"😀":null}""")]
    [InlineData("""{"type":"object"}""", """{"any":{"thing":[1,true]}}""")]
    [InlineData("""{"type":"object","properties":{}}""", "{}")]
    [InlineData("""{"type":"object","properties":{"a":true}}""", """{"a":[{"b":null}]}""")]
    [InlineData(Tree, """{"left":{"left":{"left":null}}}""")]
    [InlineData("""{"type":["string","null","boolean"]}""", "null")]
    [InlineData("""{"type":["string","null","boolean"]}""", "false")]
    [InlineData("{}", "[1, \"a\", {}]")]
    [InlineData("""{"type":"array","minItems":2,"maxItems":3}""", "[1,2]")]
    [InlineData("""{"type":"array","minItems":2,"maxItems":3}""", "[1,2,[]]")]
    [InlineData("""{"maxItems":0}""", "[ ]")]
    [InlineData("""{"maxItems":1}""", "[]")]
    [InlineData("""{"enum":["a\n\"\\","é😀",1.50,null,[1,{"b":[]}]]}""", """ "a\n\"\\" """)]
    [InlineData("""{"enum":["a\n\"\\","é😀",1.50,null,[1,{"b":[]}]]}""", "\"é😀\"")]
    [InlineData("""{"enum":["a\n\"\\","é😀",1.50,null,[1,{"b":[]}]]}""", "1.50")]
    [InlineData("""{"enum":["a\n\"\\","é😀",1.50,null,[1,{"b":[]}]]}""", "[1, {\"b\": []}]")]
    [InlineData("""{"enum":["a",1,2.0,null],"type":["integer","null"]}""", "2.0")]
    [InlineData("""{"const":"a","title":"t","description":"d"}""", "\"a\"")]
    [InlineData("""{"oneOf":[{"const":1},{"type":"string"}]}""", "\"1\"")]
    [InlineData("""{"minLength":2,"maxLength":3}""", "\"é😀\"")]
    [InlineData("""{"minLength":2,"maxLength":3}""", """ "\u00e9\uD83D\uDE00\n" """)]
    [InlineData("""{"type":"number"}""", "-0.5e+10")]
    [InlineData("""{"type":"number"}""", "0")]
    [InlineData("""{"type":"integer"}""", "-999999999999999999")]
    [InlineData("""{"type":"string","format":"uuid"}""", "\"0f8fad5b-D9CB-469f-a165-70867728950e\"")]
    [InlineData("""{"format":"date-time"}""", "\"2026-12-31T23:59:59.1234567+14:00\"")]
    [InlineData("""{"format":"date-time"}""", "\"2026-12-31T00:00:00Z\"")]
    [InlineData("""{"format":"date-time"}""", "\"0001-01-01T00:00:00Z\"")]
    [InlineData("""{"format":"date-time"}""", "\"0001-01-01T23:00:00-14:00\"")]
    [InlineData("""{"format":"date-time"}""", "\"9999-12-31T23:59:59.9999999Z\"")]
    [InlineData("""{"format":"date-time"}""", "\"9999-12-31T00:00:00+14:00\"")]
    [InlineData("""{"minimum":1e-40,"maximum":5}""", "1")]
    [InlineData("""{"minimum":-0.00000000000000000000000000000000001,"maximum":0.0}""", "0")]
    [InlineData("""{"minimum":120e-1,"maximum":0.0012e4}""", "12")]
    [InlineData("""{"format":"time"}""", "\"23:59:59.5\"")]
    public void AnAnswerThatFits_IsTaken(string schema, string answer) => Assert.True(Fits(Read(schema), answer.TrimEnd(' ')));

    [Theory]
    [InlineData(Person, """{"age":1}""")]
    [InlineData(Person, """{"age":1,"name":"A"}""")]
    [InlineData(Person, """{"name":"A",}""")]
    [InlineData(Person, """{"name":"A"},""")]
    [InlineData(Person, """{,"name":"A"}""")]
    [InlineData(Person, """{"name":"A","other":1}""")]
    [InlineData(Person, """{"name":"A"  }""")]
    [InlineData(Person, """{"name":"A" """)]
    [InlineData(Open, """{"ab":2,"a":null}""")]
    [InlineData(Open, """{"ab":2,"\u0061":null}""")]
    [InlineData(Open, """{"ab":2,"ab":null}""")]
    [InlineData(Open, """{"ab":2,"é":null}""")]
    [InlineData(Open, """{"ab":2,"abc":1}""")]
    [InlineData("""{"type":"object","properties":{}}""", """{"a":1}""")]
    [InlineData("""{"type":"object","properties":{"a":true},"additionalProperties":false}""", """{"b":1}""")]
    [InlineData(Tree, """{"left":{}}""")]
    [InlineData("""{"type":["string","null","boolean"]}""", "1")]
    [InlineData("""{"type":"array","minItems":2,"maxItems":3}""", "[1]")]
    [InlineData("""{"type":"array","minItems":2,"maxItems":3}""", "[1,2,3,4]")]
    [InlineData("""{"maxItems":0}""", "[1]")]
    [InlineData("""{"enum":["a",1,2.0,null],"type":["integer","null"]}""", "\"a\"")]
    [InlineData("""{"const":[1,2]}""", "[1]")]
    [InlineData("""{"minLength":2,"maxLength":3}""", "\"😀\"")]
    [InlineData("""{"minLength":2,"maxLength":3}""", "\"abcd\"")]
    [InlineData("""{"type":"string"}""", """ "\uD83D" """)]
    [InlineData("""{"type":"string"}""", """ "\uDE00" """)]
    [InlineData("""{"type":"string"}""", """ "\x" """)]
    [InlineData("""{"type":"number"}""", "01")]
    [InlineData("""{"type":"number"}""", "1.")]
    [InlineData("""{"type":"number"}""", "1e999")]
    [InlineData("""{"type":"integer"}""", "1.0")]
    [InlineData("""{"type":"integer"}""", "1000000000000000000")]
    [InlineData("""{"type":"string","format":"uuid"}""", "\"0f8fad5bd9cb-469f-a165-70867728950e\"")]
    [InlineData("""{"format":"date-time"}""", "\"2026-12-31T23:59:59\"")]
    [InlineData("""{"format":"date-time"}""", "\"2026-12-31T23:59:59+14:01\"")]
    [InlineData("""{"format":"time"}""", "\"24:00:00\"")]
    [InlineData("""{"format":"date-time"}""", "\"0001-01-01T00:00:00+14:00\"")]
    [InlineData("""{"format":"date-time"}""", "\"9999-12-31T23:59:59-14:00\"")]
    [InlineData("""{"minimum":1e-40,"maximum":5}""", "0")]
    [InlineData("""{"maximum":-1e-40}""", "0")]
    [InlineData("""{"minimum":1.00000000000000000000000000000000001}""", "1")]
    [InlineData("""{"type":"integer","enum":[1.0000000000000000000000000000000001,1]}""", "1.0000000000000000000000000000000001")]
    public void AnAnswerThatDoesNotFit_IsNotCompleted(string schema, string answer) =>
        Assert.False(Fits(Read(schema), answer.TrimEnd(' ')));

    [Theory]
    [InlineData(
        """{"type":"object","properties":{"a/b":{"type":"string","pattern":"x"}}}""",
        "#/properties/a~1b/pattern is a keyword"
    )]
    [InlineData("""{"items":{"anyOf":[{},{"not":{}}]}}""", "#/items/anyOf/1/not is a keyword")]
    [InlineData("""{"$ref":"#/$defs/a","$defs":{"a":{"allOf":[]}}}""", "#/$defs/a/allOf is a keyword")]
    [InlineData("""{"$schema":"x"}""", "#/$schema is a keyword")]
    [InlineData("""{"anyOf":[{}],"type":"object"}""", "#/type is not supported beside 'anyOf'")]
    [InlineData("""{"enum":["a"],"minLength":1}""", "#/minLength is not supported beside 'enum'")]
    [InlineData("""{"enum":["a"],"type":"integer"}""", "#/enum has no value of the type")]
    [InlineData("""{"enum":[]}""", "#/enum is no list with entries")]
    [InlineData("""{"anyOf":{}}""", "#/anyOf is no list with entries")]
    [InlineData("""{"anyOf":[false]}""", "#/anyOf/0 allows nothing")]
    [InlineData("""{"items":[{}]}""", "#/items is no schema")]
    [InlineData("""{"type":"text"}""", "#/type holds \"text\"")]
    [InlineData("""{"type":[]}""", "#/type is no list with entries")]
    [InlineData("""{"type":["string",1]}""", "#/type holds 1")]
    [InlineData("""{"type":"object","required":["a"]}""", "#/required holds \"a\"")]
    [InlineData("""{"properties":[]}""", "#/properties is no object")]
    [InlineData("""{"properties":{},"required":"a"}""", "#/required is no list")]
    [InlineData("""{"minItems":1.5}""", "#/minItems is no count")]
    [InlineData("""{"minItems":-1}""", "#/minItems is no count")]
    [InlineData("""{"minItems":1.0000000000000000000000000000000001}""", "#/minItems is no count")]
    [InlineData("""{"minLength":"1"}""", "#/minLength is no count")]
    [InlineData("""{"minItems":2,"maxItems":1}""", "#/maxItems is less than 'minItems'")]
    [InlineData("""{"type":"number","minimum":1}""", "#/minimum is supported for the type 'integer' alone")]
    [InlineData("""{"type":"integer","minimum":"1"}""", "#/minimum is no number")]
    [InlineData("""{"minimum":2,"maximum":1.9}""", "# allows no whole number")]
    [InlineData("""{"minimum":1e40}""", "# allows no whole number")]
    [InlineData("""{"minimum":1e99999999999999999999}""", "# allows no whole number")]
    [InlineData("""{"minimum":1e-99999999999999999999,"maximum":0.5}""", "# allows no whole number")]
    [InlineData("""{"properties":{"a":{"type":"string"},"\u0061":{"type":"integer"}}}""", "The JSON Schema cannot be read")]
    [InlineData("""{"enum":[{"a":1,"a":2}]}""", "The JSON Schema cannot be read")]
    [InlineData("""{"const":"\ud800"}""", "The JSON Schema cannot be read")]
    [InlineData("""{"enum":["\udc00"]}""", "The JSON Schema cannot be read")]
    [InlineData("""{"properties":{"\ud800":{}}}""", "The JSON Schema cannot be read")]
    [InlineData("""{"type":"\ud800"}""", "The JSON Schema cannot be read")]
    [InlineData("""{"title":"\ud800"}""", "The JSON Schema cannot be read")]
    [InlineData("""{"format":"email"}""", "#/format is \"email\"")]
    [InlineData("""{"format":"date","maxLength":3}""", "#/format is not supported beside")]
    [InlineData("""{"$ref":"other.json"}""", "#/$ref is \"other.json\"; only a path")]
    [InlineData("""{"$ref":"#/$defs/a"}""", "#/$ref is \"#/$defs/a\", which is not in the schema")]
    [InlineData("""{"$ref":"#/anyOf/1","anyOf":[{}]}""", "#/anyOf is not supported beside '$ref'")]
    [InlineData("""{"$ref":"#"}""", "needs itself again and again")]
    [InlineData("""{"properties":{"a":{"$ref":"#"}},"required":["a"]}""", "needs itself again and again")]
    [InlineData("""{"properties":{"a":{"maxLength":1000000000}}}""", "too large: with #/properties/a ")]
    [InlineData("""{"properties":{"a":{"minItems":1000000000}}}""", "too large: with #/properties/a ")]
    public void ASchemaThatCannotBeKept_IsRefusedWithItsPlace(string schema, string message) =>
        Assert.Contains(message, Assert.Throws<ArgumentException>(() => Read(schema)).Message, StringComparison.Ordinal);

    [Fact]
    public void TheSchemasOfTypedAnswers_AreAccepted()
    {
        OutputConstraint everything = OutputConstraint.FromJsonSchema(JsonSchemas.For(SchemaJson.Default.Everything));
        OutputConstraint.FromJsonSchema(JsonSchemas.For(WebSchemaJson.Default.Everything));
        OutputConstraint.FromJsonSchema(JsonSchemas.For(SchemaJson.Default.TwoOfOne));
        OutputConstraint.FromJsonSchema(JsonSchemas.For(SchemaJson.Default.WithNothing));
        OutputConstraint change = OutputConstraint.FromJsonSchema(JsonSchemas.For(SchemaJson.Default.Change));

        Finding finding = new("teh", "the", FindingKind.Spelling);
        Assert.True(Fits(change, JsonSerializer.Serialize(new Change(finding, [finding], [], null), SchemaJson.Default.Change)));
        Assert.True(
            Fits(
                change,
                JsonSerializer.Serialize(new Change(finding, [], [finding, finding], finding), SchemaJson.Default.Change)
            )
        );
        Assert.False(Fits(change, "{}"));
        Assert.False(Fits(everything, "{}"));
    }

    [Theory]
    [InlineData(0, 1_234)]
    [InlineData(-7, 7)]
    [InlineData(-1_050, -99)]
    [InlineData(95, 1_105)]
    [InlineData(1_199, 1_200)]
    [InlineData(0, 0)]
    [InlineData(-3, 0)]
    public void WholeNumbers_StayBetweenTheirLimits(int min, int max)
    {
        OutputConstraint both = OutputConstraint.FromJsonSchema(new() { ["minimum"] = min - 0.5, ["maximum"] = max });
        OutputConstraint atLeast = OutputConstraint.FromJsonSchema(new() { ["minimum"] = min });
        OutputConstraint atMost = OutputConstraint.FromJsonSchema(new() { ["maximum"] = max });
        for (int number = -1_300; number <= 1_300; number++)
        {
            string text = number.ToString(CultureInfo.InvariantCulture);
            Assert.Equal(number >= min && number <= max, Fits(both, text));
            Assert.Equal(number >= min, Fits(atLeast, text));
            Assert.Equal(number <= max, Fits(atMost, text));
        }

        Assert.True(Fits(atLeast, "999999999999999999"));
        Assert.True(Fits(atMost, "-999999999999999999"));
    }

    [Fact]
    public void LimitsOfAnySize_Hold()
    {
        Random random = new(20);
        for (int round = 0; round < 200; round++)
        {
            long a = Number();
            long b = Number();
            (long min, long max) = (Math.Min(a, b), Math.Max(a, b));
            OutputConstraint constraint = OutputConstraint.FromJsonSchema(new() { ["minimum"] = min, ["maximum"] = max });
            foreach (long number in new[] { min, max, min - 1, max + 1, Number(), Number(), Number(), (min + max) / 2 })
                Assert.Equal(number >= min && number <= max, Fits(constraint, number.ToString(CultureInfo.InvariantCulture)));
        }

        long Number() => random.NextInt64(1_000_000_000_000_000_000 >> random.Next(55)) * (random.Next(2) * 2 - 1);
    }

    [Fact]
    public void OnlyDaysOfTheCalendar_AreADate()
    {
        OutputConstraint date = Read("""{"type":"string","format":"date"}""");
        foreach (int year in new[] { 0, 1, 4, 96, 100, 400, 999, 1900, 2000, 2023, 2024, 2100, 9999 })
        {
            for (int month = 0; month <= 13; month++)
            {
                for (int day = 0; day <= 32; day++)
                {
                    string text = string.Create(CultureInfo.InvariantCulture, $"{year:0000}-{month:00}-{day:00}");
                    bool isDay = DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, default, out _);
                    if (isDay != Fits(date, $"\"{text}\""))
                        Assert.Fail($"{text} is taken otherwise.");
                }
            }
        }
    }

    [Fact]
    public void EveryCharacterButThoseThatNeedAnEscape_StandsForItself()
    {
        OutputConstraint any = Read("""{"type":"string"}""");
        // The names cut the other characters into ranges that end anywhere.
        OutputConstraint others = Read(
            """{"properties":{"aé":{"const":1},"aж":{"const":1},"a\uFFFD":{"const":1},"a😀":{"const":1}},"additionalProperties":{"const":2}}"""
        );
        HashSet<int> names = [0xE9, 0x436, 0xFFFD, 0x1F600];
        for (int codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
        {
            if (!Rune.TryCreate(codePoint, out Rune rune))
                continue;
            bool isPlain = codePoint >= 0x20 && codePoint is not ('"' or '\\');
            if (
                isPlain != Fits(any, $"\"{rune}\"")
                || (isPlain && !names.Contains(codePoint)) != Fits(others, $"{{\"a{rune}\":2}}")
            )
                Assert.Fail($"U+{codePoint:X4} is taken otherwise.");
        }

        foreach (
            byte[] broken in new byte[][]
            {
                [0x80],
                [0xC0, 0x80],
                [0xC1],
                [0xE0, 0x80],
                [0xED, 0xA0],
                [0xF0, 0x80],
                [0xF4, 0x90],
                [0xF5],
                [0xC3, (byte)'a'],
            }
        )
            Assert.False(Write(any, [(byte)'"', .. broken]).IsAllowed);
    }

    [Theory]
    [InlineData("""{"type":"array"}""", "[", "]")]
    [InlineData("""{"type":"array","items":{"$ref":"#"}}""", "[", "]")]
    // Each level can be either of two lists, which must not double the work.
    [InlineData("""{"anyOf":[{"items":{"$ref":"#"},"maxItems":5},{"items":{"$ref":"#"},"maxItems":6}]}""", "[", "]")]
    [InlineData(
        """{"properties":{"a":{"properties":{"b":{"anyOf":[{"$ref":"#"},{"type":"null"}]}},"required":["b"]}},"required":["a"]}""",
        """{"a":{"b":""",
        "}}"
    )]
    public void AnAnswer_IsNestedNoDeeperThanItCanBeRead(string schema, string open, string close)
    {
        OutputConstraint constraint = Read(schema);
        int levels = Grammar.MaxLevels / close.Length;
        string deepest = string.Concat(Enumerable.Repeat(open, levels));
        string middle = close.Length == 2 ? "null" : "";
        string answer = deepest + middle + string.Concat(Enumerable.Repeat(close, levels));

        Assert.True(Fits(constraint, answer));
        JsonElement.Parse(answer);
        Assert.False(Write(constraint, Encoding.UTF8.GetBytes(deepest + open[..1])).IsAllowed);
        Assert.ThrowsAny<JsonException>(() => JsonElement.Parse($"[{answer}]"));
    }

    [Fact]
    public void EveryMomentThatIsTaken_IsReadByDotNet()
    {
        OutputConstraint moment = Read("""{"format":"date-time"}""");
        int taken = 0;
        foreach (
            string day in new[]
            {
                "0001-01-01",
                "0001-01-02",
                "0001-02-01",
                "2024-02-29",
                "9999-11-30",
                "9999-12-30",
                "9999-12-31",
            }
        )
        {
            foreach (string time in new[] { "00:00:00", "13:59:59.9999999", "23:59:59" })
            {
                foreach (string offset in new[] { "Z", "+00:00", "-00:00", "+14:00", "-14:00" })
                {
                    string answer = $"\"{day}T{time}{offset}\"";
                    if (!Fits(moment, answer))
                    {
                        // Whatever is left out stands beside the first or the last moment that there is.
                        Assert.True(day is "0001-01-01" or "9999-12-31", answer);
                        continue;
                    }

                    taken++;
                    Assert.True(JsonElement.Parse(answer).TryGetDateTimeOffset(out _), answer);
                }
            }
        }

        Assert.True(taken >= 90, $"{taken} moments are taken.");
    }

    private static OutputConstraint Read(string schema) => OutputConstraint.FromJsonSchema((JsonObject)JsonNode.Parse(schema)!);
}
