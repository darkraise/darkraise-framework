using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Inference.Constraints;
using Darkraise.Llm;
using static Darkraise.Tests.Inference.Constraints.Vocabulary;

namespace Darkraise.Tests.Inference.Constraints;

internal enum VisitKind
{
    None,
    Short,
    AllDay,
}

internal sealed record Visit(
    string City,
    string? Note,
    int? Days,
    bool IsPaid,
    VisitKind Kind,
    DateTime Start,
    VisitKind? Second,
    DateOnly? End
);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(Visit))]
internal sealed partial class VisitJson : JsonSerializerContext;

/// <summary>Calls whose arguments stand between tags of their own.</summary>
public sealed class TaggedParametersTests
{
    private const string End = "\n</parameter>\n";

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly JsonSerializerOptions Spread = new(Relaxed) { WriteIndented = true };

    [Theory]
    // A text.
    [InlineData("""{"type":"string"}""", "a\n", "\"a\\n\"")]
    [InlineData("""{"type":"string"}""", "", "\"\"")]
    [InlineData("""{"type":"string"}""", "True", "\"True\"")]
    [InlineData("""{"type":"string"}""", "null", "\"null\"")]
    [InlineData("""{"type":"string"}""", "a</parameter>\nb\n</parameter> c", "\"a</parameter>\\nb\\n</parameter> c\"")]
    [InlineData("""{"$ref":"#/$defs/text"}""", "é\"😀", "\"é\\\"😀\"")]
    // Certain texts.
    [InlineData("""{"enum":["red","a b"]}""", "a b", "\"a b\"")]
    [InlineData("""{"enum":["red","a b"]}""", "blue", null)]
    [InlineData("""{"enum":["red","a b"]}""", "\"red\"", null)]
    [InlineData("""{"oneOf":[{"const":"x"},{"const":""}]}""", "", "\"\"")]
    [InlineData("""{"type":"string","format":"date"}""", "2026-12-31", "\"2026-12-31\"")]
    [InlineData("""{"type":"string","format":"date"}""", "2026-02-30", null)]
    [InlineData("""{"type":"string","format":"date"}""", "null", null)]
    [InlineData("""{"format":"time"}""", "23:59:00", "\"23:59:00\"")]
    [InlineData("""{"format":"uuid"}""", "0f8fad5b-d9cb-469f-a165-70867728950e", "\"0f8fad5b-d9cb-469f-a165-70867728950e\"")]
    // Certain texts or null.
    [InlineData("""{"anyOf":[{"type":"string","enum":["None","a"]},{"type":"null"}]}""", "None", "\"None\"")]
    [InlineData("""{"anyOf":[{"type":"string","enum":["None","a"]},{"type":"null"}]}""", "null", "null")]
    [InlineData("""{"type":["string","null"],"enum":["a",null]}""", "None", "null")]
    [InlineData("""{"type":["string","null"],"enum":["a"]}""", "null", null)]
    [InlineData("""{"type":["string","null"],"format":"date"}""", "None", "null")]
    [InlineData("""{"type":["string","null"],"format":"date"}""", "2026-12-31", "\"2026-12-31\"")]
    // A text or null.
    [InlineData("""{"type":["string","null"]}""", "None", "null")]
    [InlineData("""{"type":["string","null"]}""", "null", "null")]
    [InlineData("""{"type":["string","null"]}""", "", "\"\"")]
    [InlineData("""{"type":["string","null"]}""", "12", "\"12\"")]
    [InlineData("""{"anyOf":[{"type":"string"},{"type":"null"}]}""", "True", "\"True\"")]
    // A text or something else.
    [InlineData("""{"type":["string","boolean"]}""", "True", "true")]
    [InlineData("""{"type":["string","boolean"]}""", "false", "false")]
    [InlineData("""{"type":["string","boolean"]}""", "None", "\"None\"")]
    [InlineData("""{"type":["string","integer"]}""", "True", "\"True\"")]
    [InlineData("""{"type":["string","integer"]}""", "1.5", "\"1.5\"")]
    [InlineData("""{"type":["string","integer"],"maximum":9}""", "9", "9")]
    [InlineData("""{"type":["string","integer"],"maximum":9}""", "10", "\"10\"")]
    [InlineData("""{"anyOf":[{"type":"string"},{"type":"array","items":{"type":"integer"}}]}""", "[1, 2]", "[1, 2]")]
    [InlineData(
        """{"anyOf":[{"type":"string"},{"type":"array","items":{"type":"integer"}}]}""",
        "[1, \"a\"]",
        "\"[1, \\\"a\\\"]\""
    )]
    [InlineData("{}", "False", "false")]
    [InlineData("{}", "None", "null")]
    [InlineData("true", "{\"a\": 1.50}", "{\"a\": 1.50}")]
    [InlineData("""{"description":"Any."}""", "\"a\"", "\"\\\"a\\\"\"")]
    [InlineData("{}", "[\"\\ud800\"]", "\"[\\\"\\\\ud800\\\"]\"")]
    [InlineData("{}", "{\"a\"", "\"{\\\"a\\\"\"")]
    // No text.
    [InlineData("""{"type":["integer","null"]}""", "null", "null")]
    [InlineData("""{"type":["integer","null"]}""", "None", null)]
    [InlineData("""{"type":["integer","null"]}""", "-3", "-3")]
    [InlineData("""{"type":"boolean"}""", "true", "true")]
    [InlineData("""{"type":"boolean"}""", "True", null)]
    [InlineData("""{"enum":[1,2.50]}""", "2.50", "2.50")]
    [InlineData("""{"type":"array","items":{"type":"string","maxLength":1}}""", "[\"a\", \"\\n\"]", "[\"a\", \"\\n\"]")]
    [InlineData("""{"type":"array","items":{"type":"string"}}""", "a", null)]
    public void A_value_is_held_to_its_schema_and_read_by_it(string schema, string written, string? read)
    {
        foreach (bool isStrict in new[] { true, false })
        {
            ToolGrammar grammar = Create(schema, isStrict);

            Assert.Empty(grammar.Loose);
            foreach ((string before, string? last) in new[] { ("", null), ("", "x"), ("y", "x") })
            {
                string call = Call(before.Length == 0 ? null : before, written, last);
                Assert.Equal(read is not null, Fits(grammar.Call, call));
                if (read is null)
                    continue;
                string expected =
                    (before.Length == 0 ? "" : "\"a\":\"y\",") + "\"b\":" + read + (last is null ? "" : ",\"c\":\"x\"");
                AssertSame($$"""{{{expected}}}""", grammar.Read(Encoding.UTF8.GetBytes(call)).Arguments);
            }
        }
    }

    [Theory]
    [InlineData("""{"type":"string","pattern":"^a"}""", "pattern", "b", "\"b\"")]
    [InlineData("""{"type":"number","multipleOf":5}""", "multipleOf", "7", "7")]
    [InlineData("""{"type":"number","multipleOf":5}""", "multipleOf", "seven", "\"seven\"")]
    [InlineData("""{"type":"number","minimum":5}""", "minimum", "4.5", "4.5")]
    [InlineData("""{"type":["string","null"],"maxLength":3}""", "maxLength", "12", "\"12\"")]
    [InlineData("""{"type":["string","null"],"maxLength":3}""", "maxLength", "None", "null")]
    [InlineData("""{"anyOf":[{"type":"integer"},{"minLength":1}]}""", "1/minLength", "12", "12")]
    [InlineData("""{"enum":["1","a",1,2]}""", "properties/b", "1", "\"1\"")]
    [InlineData("""{"enum":["1","a",1,2]}""", "properties/b", "2", "2")]
    [InlineData("""{"enum":["1","a",1,2]}""", "properties/b", "3", "\"3\"")]
    [InlineData("""{"anyOf":[{"enum":["a"]},{"type":"string"}]}""", "properties/b", "c", "\"c\"")]
    [InlineData("""{"enum":["a\n</parameter>\nb"]}""", "properties/b", "a", "\"a\"")]
    [InlineData("""{"type":"boolean","default":true}""", "default", "True", "true")]
    [InlineData("""{"type":"boolean","default":true}""", "default", "yes", "\"yes\"")]
    [InlineData("""{"$ref":"#/$defs/none"}""", "$ref", "1", "1")]
    [InlineData("""{"$ref":"#/properties/b"}""", "properties/b", "1", "\"1\"")]
    [InlineData("false", "properties/b", "1", "\"1\"")]
    [InlineData("7", "properties/b", "1", "1")]
    public void What_cannot_be_held_is_any_text_unless_the_tool_is_strict(
        string schema,
        string place,
        string written,
        string read
    )
    {
        ToolGrammar grammar = Create(schema, isStrict: false);
        ArgumentException error = Assert.Throws<ArgumentException>(() => Create(schema, isStrict: true));

        string warning = Assert.Single(grammar.Loose);
        foreach (string message in new[] { warning, error.Message })
        {
            Assert.Contains("'t'", message);
            Assert.Contains(place, message);
        }

        string call = Call(null, written, "x");
        Assert.True(Fits(grammar.Call, call));
        AssertSame($$"""{"b":{{read}},"c":"x"}""", grammar.Read(Encoding.UTF8.GetBytes(call)).Arguments);
    }

    [Theory]
    [InlineData("""{"type":"string"}""")]
    [InlineData("""{"type":["string","null"]}""")]
    [InlineData("""{"type":["string","integer"]}""")]
    [InlineData("""{"enum":["","a"]}""")]
    public void An_empty_text_may_have_one_line_break(string schema)
    {
        ToolGrammar grammar = Create(schema, isStrict: true);
        foreach (string last in new[] { "", $"<parameter=c>\n{End[1..]}", $"<parameter=c>\n{End}" })
        {
            foreach (string value in new[] { End, End[1..] })
            {
                string call = $"\n<function=t>\n<parameter=b>\n{value}{last}</function>\n";
                Assert.True(Fits(grammar.Call, call));
                AssertSame(
                    last.Length == 0 ? """{"b":""}""" : """{"b":"","c":""}""",
                    grammar.Read(Encoding.UTF8.GetBytes(call)).Arguments
                );
            }
        }
    }

    [Theory]
    [InlineData("\n<function=t>\n<parameter=b>\n1\n</parameter>\n</function>\n", true)]
    [InlineData("\n<function=t>\n<parameter=a>\nx\n</parameter>\n<parameter=b>\n1\n</parameter>\n</function>\n", true)]
    [InlineData("\n<function=t>\n<parameter=b>\n1\n</parameter>\n<parameter=a>\nx\n</parameter>\n</function>\n", false)]
    [InlineData("\n<function=t>\n<parameter=b>\n1\n</parameter>\n<parameter=b>\n1\n</parameter>\n</function>\n", false)]
    [InlineData("\n<function=t>\n<parameter=a>\nx\n</parameter>\n</function>\n", false)]
    [InlineData("\n<function=t>\n<parameter=b>1\n</parameter>\n</function>\n", false)]
    [InlineData("\n<function=t>\n<parameter=b>\n1\n</parameter>\n<parameter=d>\n1\n</parameter>\n</function>\n", false)]
    [InlineData("\n<function=u>\n</function>\n", true)]
    [InlineData("\n<function=u>\n<parameter=a>\nx\n</parameter>\n</function>\n", false)]
    [InlineData("\n<function=v>\n</function>\n", false)]
    [InlineData("\n<function=u>\n</function>", false)]
    [InlineData("<function=u>\n</function>\n", false)]
    public void Parameters_come_in_their_order_and_the_required_ones_have_to(string call, bool fits)
    {
        ToolGrammar grammar = ToolGrammar.Create(
            ToolCallForm.TaggedParameters,
            [
                Tool("t", """{"type":"integer"}""", isStrict: true),
                new ToolSchema("u", JsonElement.Parse("""{"type":"object"}"""), true),
            ]
        );

        Assert.Equal(fits, Fits(grammar.Call, call));
        if (fits && call.Contains("=u", StringComparison.Ordinal))
            Assert.Equal(new ToolCall("u", "{}"), grammar.Read(Encoding.UTF8.GetBytes(call)));
    }

    [Theory]
    [InlineData("""{"type":"object","not":{}}""", "#/not", true)]
    [InlineData("""{"type":"object","properties":[]}""", "#/properties", true)]
    [InlineData("""{"type":"object","properties":{},"required":["a"]}""", "#/required", true)]
    [InlineData("""{"type":"object","required":"a"}""", "#/required", true)]
    [InlineData("""{"type":"object","properties":{"a>":{}}}""", "'>'", false)]
    [InlineData("""{"type":"object","properties":{"a\n":{}}}""", "line break", false)]
    public void What_the_form_has_no_place_for_is_named(string schema, string reason, bool isHeldLoosely)
    {
        ToolSchema tool = new("t", JsonElement.Parse(schema), IsStrict: true);

        Assert.Contains(
            reason,
            Assert.Throws<ArgumentException>(() => ToolGrammar.Create(ToolCallForm.TaggedParameters, [tool])).Message
        );
        if (!isHeldLoosely)
        {
            Assert.Throws<ArgumentException>(() =>
                ToolGrammar.Create(ToolCallForm.TaggedParameters, [tool with { IsStrict = false }])
            );
            return;
        }

        ToolGrammar grammar = ToolGrammar.Create(ToolCallForm.TaggedParameters, [tool with { IsStrict = false }]);
        Assert.Contains(reason, Assert.Single(grammar.Loose));
        Assert.True(Fits(grammar.Call, "\n<function=t>\n</function>\n"));
    }

    [Fact]
    public void A_text_ends_at_the_first_end()
    {
        Random random = new(5);
        string[] parts = ["\n", "</parameter>", "\n</parameter>\n", "</parameter", "<", "x", "é", "\n</", "/parameter>\n", "😀"];
        ToolGrammar grammar = Create("""{"type":"string"}""", isStrict: true);
        int fitting = 0;
        for (int i = 0; i < 3_000; i++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(6)).Select(_ => parts[random.Next(parts.Length)]));
            if (random.Next(2) == 0)
                text += End;

            bool fits = Fits(grammar.Call, $"\n<function=t>\n<parameter=b>\n{text}</function>\n");

            Assert.Equal((IsFirstEnd($"\n{text}"), text), (fits, text));
            fitting += fits ? 1 : 0;
        }

        Assert.InRange(fitting, 300, 2_700);
        // Half a character is no text.
        Assert.False(Write(grammar.Call, [.. "\n<function=t>\n<parameter=b>\n"u8, 0xC3, (byte)'a']).IsAllowed);

        static bool IsFirstEnd(string text) =>
            text.IndexOf(End, StringComparison.Ordinal) is >= 0 and int start && start == text.Length - End.Length;
    }

    [Fact]
    public void Random_arguments_are_read_as_they_were_meant()
    {
        Random random = new(11);
        for (int i = 0; i < 1_000; i++)
        {
            JsonObject properties = [];
            JsonArray required = [];
            JsonObject arguments = [];
            StringBuilder call = new("\n<function=t>\n");
            foreach (string name in new[] { "city", "a b", "é", "</parameter" }[..random.Next(1, 5)])
            {
                (string schema, JsonNode? value, string written) = RandomValue(random);
                properties[name] = JsonNode.Parse(schema);
                bool isRequired = random.Next(2) == 0;
                if (isRequired)
                    required.Add((JsonNode)name);
                else if (random.Next(3) == 0)
                    continue;
                arguments[name] = value;
                string end = written.Length == 0 && random.Next(2) == 0 ? End[1..] : End;
                call.Append(CultureInfo.InvariantCulture, $"<parameter={name}>\n{written}{end}");
            }

            call.Append("</function>\n");
            JsonObject tool = new()
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = required,
            };
            ToolGrammar grammar = ToolGrammar.Create(
                ToolCallForm.TaggedParameters,
                [new ToolSchema("t", JsonElement.Parse(tool.ToJsonString()), IsStrict: false)]
            );

            Assert.True(Fits(grammar.Call, call.ToString()), $"{i}: {tool.ToJsonString()} {call}");
            AssertSame(arguments.ToJsonString(), grammar.Read(Encoding.UTF8.GetBytes(call.ToString())).Arguments);
        }
    }

    [Fact]
    public async Task A_typed_tool_gets_its_arguments()
    {
        List<Visit> visits = [];
        ChatTool tool = ChatTool.Create("t", "", VisitJson.Default.Visit, (visit, _) =>
        {
            visits.Add(visit);
            return Task.FromResult("ok");
        });
        ToolGrammar grammar = ToolGrammar.Create(
            ToolCallForm.TaggedParameters,
            [new ToolSchema("t", JsonElement.Parse(tool.InputSchema.ToJsonString()), tool.IsStrict)]
        );
        string[] full = ["Huế", "a\n", "3", "true", "None", "2026-12-31T08:00:00Z", "None", "2027-01-01"];
        string[] empty = ["12", "None", "null", "false", "AllDay", "2026-12-31T08:00:00Z", "null", "None"];

        foreach (string[] values in new[] { full, empty })
        {
            string call = Write(values);
            Assert.True(Fits(grammar.Call, call));
            JsonElement arguments = JsonElement.Parse(grammar.Read(Encoding.UTF8.GetBytes(call)).Arguments);
            await tool.Handler(arguments, TestContext.Current.CancellationToken);
        }

        DateTime start = new(2026, 12, 31, 8, 0, 0, DateTimeKind.Utc);
        Assert.True(tool.IsStrict);
        Assert.Empty(grammar.Loose);
        Assert.Equal(
            [
                new Visit("Huế", "a\n", 3, true, VisitKind.None, start, VisitKind.None, new DateOnly(2027, 1, 1)),
                new Visit("12", null, null, false, VisitKind.AllDay, start, null, null),
            ],
            visits
        );
        foreach ((int place, string wrong) in new[] { (2, "None"), (3, "True"), (4, "null"), (5, "today"), (6, "Long"), (7, "") })
            Assert.False(Fits(grammar.Call, Write([.. full[..place], wrong, .. full[(place + 1)..]])));

        static string Write(string[] values)
        {
            string[] names = ["City", "Note", "Days", "IsPaid", "Kind", "Start", "Second", "End"];
            return $"\n<function=t>\n{string.Concat(names.Zip(values, (name, value) => $"<parameter={name}>\n{value}{End}"))}</function>\n";
        }
    }

    [Fact]
    public void Branches_that_name_each_other_end_soon()
    {
        JsonObject definitions = new() { ["d0"] = new JsonObject { ["type"] = "integer" } };
        for (int i = 1; i <= 60; i++)
        {
            JsonObject Below() => new() { ["$ref"] = $"#/$defs/d{i - 1}" };
            definitions[$"d{i}"] = new JsonObject { ["anyOf"] = new JsonArray(Below(), Below()) };
        }

        JsonObject schema = new()
        {
            ["type"] = "object",
            ["$defs"] = definitions,
            ["properties"] = new JsonObject
            {
                ["b"] = JsonNode.Parse("""{"anyOf":[{"type":"string"},{"$ref":"#/$defs/d60"}]}"""),
            },
        };
        ToolGrammar grammar = ToolGrammar.Create(
            ToolCallForm.TaggedParameters,
            [new ToolSchema("t", JsonElement.Parse(schema.ToJsonString()), IsStrict: true)]
        );

        AssertSame("""{"b":"[]"}""", grammar.Read(Encoding.UTF8.GetBytes(Call(null, "[]", null))).Arguments);
        AssertSame("""{"b":7}""", grammar.Read(Encoding.UTF8.GetBytes(Call(null, "7", null))).Arguments);
    }

    [Theory]
    [InlineData("""{"$ref":"#/$defs/kind"}""", "name_7", "\"name_7\"")]
    [InlineData("""{"anyOf":[{"$ref":"#/$defs/kind"},{"type":"null"}]}""", "None", "null")]
    [InlineData("""{"type":"array","items":{"$ref":"#/$defs/kind"}}""", "[\"name_7\"]", "[\"name_7\"]")]
    public void What_parameters_share_counts_once(string schema, string written, string read)
    {
        string kinds = string.Join(',', Enumerable.Range(0, 40).Select(i => $"\"name_{i}\""));
        string properties = string.Join(',', Enumerable.Range(0, 40).Select(i => $"\"p{i}\":{schema}"));
        string tool = $$$$"""{"type":"object","properties":{{{{{properties}}}}},"$defs":{"kind":{"enum":[{{{{kinds}}}}]}}}""";

        ToolGrammar grammar = ToolGrammar.Create(
            ToolCallForm.TaggedParameters,
            [new ToolSchema("t", JsonElement.Parse(tool), IsStrict: true)]
        );

        string call = $"\n<function=t>\n<parameter=p3>\n{written}{End}<parameter=p39>\n{written}{End}</function>\n";
        Assert.True(Fits(grammar.Call, call));
        Assert.False(Fits(grammar.Call, call.Replace("name_7", "name_x").Replace("None", "none")));
        AssertSame($$"""{"p3":{{read}},"p39":{{read}}}""", grammar.Read(Encoding.UTF8.GetBytes(call)).Arguments);
    }

    [Fact]
    public void A_long_chain_of_references_is_followed_soon()
    {
        string[] steps = [.. Enumerable.Range(0, 1200).Select(i => $"{{\"$ref\":\"#/$defs/d{i}\"}}")];
        string definitions = string.Concat(steps.Select((step, i) => $",\"d{i + 1}\":{step}"));
        string properties = string.Join(',', Enumerable.Range(0, 100).Select(i => $"\"p{i}\":{{\"$ref\":\"#/$defs/any\"}}"));
        string tool =
            $$$$"""{"type":"object","properties":{{{{{properties}}}}},"$defs":{"d0":{"type":"integer"}{{{{definitions}}}},"any":{"anyOf":[{{{{string.Join(',', steps)}}}}]}}}""";

        ToolGrammar grammar = ToolGrammar.Create(
            ToolCallForm.TaggedParameters,
            [new ToolSchema("t", JsonElement.Parse(tool), IsStrict: true)]
        );

        Assert.True(Fits(grammar.Call, $"\n<function=t>\n<parameter=p99>\n7{End}</function>\n"));
        Assert.False(Fits(grammar.Call, $"\n<function=t>\n<parameter=p99>\nx{End}</function>\n"));
    }

    [Theory]
    [InlineData("""{"anyOf":[{"enum":[LIST]},{"type":"integer"}]}""", "1")]
    [InlineData("""{"required":[LIST]}""", "{\"a\":1}")]
    public void A_value_that_takes_too_long_to_check_stays_text(string item, string written)
    {
        string list = string.Join(',', Enumerable.Repeat(written == "1" ? "2" : "\"a\"", 20_000));
        string schema = $$"""{"type":"array","items":{{item.Replace("LIST", list)}}}""";
        ToolGrammar grammar = Create(schema, isStrict: false);

        AssertSame($$"""{"b":[{{written}}]}""", Read(written));
        string many = string.Join(',', Enumerable.Repeat(written, 2_000));
        Assert.Equal($"[{many}]", JsonElement.Parse(Read(many)).GetProperty("b").GetString());

        string Read(string items) => grammar.Read(Encoding.UTF8.GetBytes(Call(null, $"[{items}]", null))).Arguments;
    }

    private static ToolGrammar Create(string schema, bool isStrict) =>
        ToolGrammar.Create(ToolCallForm.TaggedParameters, [Tool("t", schema, isStrict)]);

    /// <summary>A tool with the schema for its member b, which has to be there, between two texts.</summary>
    private static ToolSchema Tool(string name, string schema, bool isStrict) =>
        new(
            name,
            JsonElement.Parse(
                """{"type":"object","properties":{"a":{"type":"string"},"b":"""
                    + schema
                    + ""","c":{"type":"string"}},"required":["b"],"additionalProperties":false,"$defs":{"text":{"type":"string"}}}"""
            ),
            isStrict
        );

    private static string Call(string? a, string b, string? c) =>
        "\n<function=t>\n"
        + (a is null ? "" : $"<parameter=a>\n{a}{End}")
        + $"<parameter=b>\n{b}{End}"
        + (c is null ? "" : $"<parameter=c>\n{c}{End}")
        + "</function>\n";

    /// <summary>Compares two objects with the order of their members and the spelling of their numbers.</summary>
    private static void AssertSame(string expected, string actual) => Assert.Equal(Normal(expected), Normal(actual));

    private static string Normal(string json) => JsonNode.Parse(json)!.ToJsonString(Relaxed);

    private static (string Schema, JsonNode? Value, string Written) RandomValue(Random random)
    {
        int number = random.Next(-50, 50);
        bool flag = random.Next(2) == 0;
        string plainFlag = flag ? "true" : "false";
        string anyFlag = random.Next(2) == 0 ? plainFlag : $"{flag}";
        string anyNull = random.Next(2) == 0 ? "null" : "None";
        JsonArray list = new(number, null, new JsonObject { ["é b"] = flag, ["text"] = "é\n\"" });
        string listed = random.Next(2) == 0 ? list.ToJsonString(Relaxed) : list.ToJsonString(Spread);
        string day = new DateOnly(2026, 1, 1).AddDays(random.Next(700)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        switch (random.Next(22))
        {
            case 0:
                return Text("""{"type":"string"}""", _ => false);
            case 1:
                return Text("""{"type":"string","pattern":"^a"}""", _ => false);
            case 2:
                return Text("""{"type":["string","null"]}""", IsNull);
            case 3:
                return Text("""{"type":["string","null"],"maxLength":3}""", IsNull);
            case 4:
                return ("""{"type":["string","null"]}""", null, anyNull);
            case 5:
                return Text("""{"type":["string","boolean","null"]}""", text => IsNull(text) || IsFlag(text));
            case 6:
                return ("""{"type":["string","boolean","null"]}""", flag, anyFlag);
            case 7:
                return ("""{"type":["string","boolean","null"]}""", null, anyNull);
            case 8:
                return Text("""{"type":["string","integer"]}""", text => KindOf(text) == JsonValueKind.Number);
            case 9:
                return ("""{"type":["string","integer"]}""", number, $"{number}");
            case 10:
                return Text("{}", IsOther);
            case 11:
                return ("{}", flag, anyFlag);
            case 12:
                return ("{}", list, listed);
            case 13:
                return ("{}", null, anyNull);
            case 14:
                return ("""{"enum":["None","a\nb",""]}""", flag ? "None" : "", flag ? "None" : "");
            case 15:
                return ("""{"enum":["None","a\nb",null]}""", flag ? "None" : null, flag ? "None" : "null");
            case 16:
                return ("""{"type":["string","null"],"format":"date"}""", flag ? day : null, flag ? day : anyNull);
            case 17:
                return ("""{"type":["integer","null"]}""", flag ? number : null, flag ? $"{number}" : "null");
            case 18:
                return ("""{"type":"boolean"}""", flag, plainFlag);
            case 19:
                return ("""{"type":"boolean","default":false}""", flag, anyFlag);
            case 20:
                return ("""{"type":"number","multipleOf":5}""", number, $"{number}");
            default:
                return ("""{"type":"array"}""", list, listed);
        }

        (string, JsonNode?, string) Text(string schema, Func<string, bool> isRead)
        {
            string[] parts =
            [
                "a",
                "é😀",
                "\n",
                "</parameter>",
                "</parameter",
                "<parameter=c>\n",
                "None",
                "null",
                "True",
                "12",
                " ",
                "\"",
                "{}",
                "</function>\n",
                "\t",
                "\u0001",
                "\\",
                "\r\n",
            ];
            while (true)
            {
                string text = string.Concat(Enumerable.Range(0, random.Next(5)).Select(_ => parts[random.Next(parts.Length)]));
                bool holdsEnd = $"\n{text}{End}".IndexOf(End, StringComparison.Ordinal) != text.Length + 1;
                if (!isRead(text) && (text.Length == 0 || !holdsEnd))
                    return (schema, text, text);
            }
        }

        static bool IsNull(string text) => text is "null" or "None";
        static bool IsFlag(string text) => text is "True" or "False" || KindOf(text) is JsonValueKind.True or JsonValueKind.False;
        static bool IsOther(string text) =>
            IsNull(text) || IsFlag(text) || KindOf(text) is not (JsonValueKind.Undefined or JsonValueKind.String);

        static JsonValueKind KindOf(string text)
        {
            try
            {
                return JsonElement.Parse(text).ValueKind;
            }
            catch (JsonException)
            {
                return JsonValueKind.Undefined;
            }
        }
    }
}
