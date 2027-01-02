using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Inference.Constraints;
using static Darkraise.Tests.Inference.Constraints.Vocabulary;

namespace Darkraise.Tests.Inference.Constraints;

public sealed class ToolGrammarTests
{
    private const string Person = """{"type":"object","properties":{"name":{"type":"string"}},"required":["name"]}""";

    [Theory]
    [InlineData("TaggedJson", "\n{\"name\": \"a\", \"arguments\": {\"name\": \"x\"}}\n", true)]
    [InlineData("TaggedJson", "\n{\"name\":\"b-1\",\"arguments\":{}}\n", true)]
    [InlineData("TaggedJson", "{\"name\": \"a\", \"arguments\": {\"name\": \"x\"}}", false)]
    [InlineData("TaggedJson", "\n{\"name\": \"b-1\", \"parameters\": {}}\n", false)]
    [InlineData("TaggedJson", "\n{\"type\": \"function\", \"name\": \"b-1\", \"arguments\": {}}\n", false)]
    [InlineData("TaggedJson", "\n{\"name\": \"a\", \"arguments\": {}}\n", false)]
    [InlineData("TaggedJson", "\n{\"name\": \"c\", \"arguments\": {}}\n", false)]
    [InlineData("BareJson", "{\"name\": \"b-1\", \"parameters\": {}}", true)]
    [InlineData("BareJson", "\n\t{ \"type\" : \"function\" , \"name\" : \"b-1\" , \"parameters\" : {} }", true)]
    [InlineData("BareJson", "{\"type\": \"tool\", \"name\": \"b-1\", \"parameters\": {}}", false)]
    [InlineData("BareJson", "```json\n{\"name\": \"b-1\", \"parameters\": {}}", false)]
    [InlineData("BareJson", "{\"name\": \"b-1\", \"parameters\": {}}\n", false)]
    [InlineData("Prompted", "{\"name\": \"b-1\", \"parameters\": {}}", true)]
    [InlineData("Prompted", "```json\n{\"name\": \"b-1\", \"parameters\": {}}", true)]
    [InlineData("Prompted", "```tool_code\n\n{\"name\": \"b-1\", \"parameters\": {}}", true)]
    [InlineData("Prompted", " ```\n{\"name\": \"b-1\", \"parameters\": {}}", true)]
    [InlineData("Prompted", "```python\n{\"name\": \"b-1\", \"parameters\": {}}", false)]
    [InlineData("Prompted", "{\"type\": \"function\", \"name\": \"b-1\", \"parameters\": {}}", false)]
    [InlineData("Prompted", "{\"type\": \"function\", \"function\": {\"name\": \"b-1\", \"parameters\": {}}}", true)]
    [InlineData(
        "Prompted",
        "```json\n{\n\"type\" : \"function\" ,\n\"function\" : { \"name\": \"b-1\", \"parameters\": {} } }",
        true
    )]
    [InlineData("Prompted", "{\"type\": \"function\", \"function\": {\"name\": \"b-1\", \"parameters\": {}}", false)]
    [InlineData("Prompted", "{\"function\": {\"name\": \"b-1\", \"parameters\": {}}}", false)]
    [InlineData("BareJson", "{\"type\": \"function\", \"function\": {\"name\": \"b-1\", \"parameters\": {}}}", false)]
    public void A_call_has_the_form_of_its_model(string form, string call, bool fits) =>
        Assert.Equal(fits, Fits(Create(Enum.Parse<ToolCallForm>(form), Tool("a", Person), Tool("b-1", "{}")).Call, call));

    [Theory]
    [InlineData("BareJson", "{\"name\":", true)]
    [InlineData("BareJson", " {\n\"type\": \"function\", \"name\" : \"any tool\"", true)]
    [InlineData("BareJson", "{\"name\"", false)]
    [InlineData("BareJson", "{\"names\":", false)]
    [InlineData("BareJson", "a {\"name\":", false)]
    [InlineData("BareJson", "```\n{\"name\":", false)]
    [InlineData("Prompted", "```json\n{\"name\":", true)]
    [InlineData("Prompted", "```json {\"name\":", false)]
    [InlineData("Prompted", "{\"type\": \"function\", \"function\": {\"name\":", true)]
    [InlineData("Prompted", "{\"type\": \"function\", \"function\":", false)]
    [InlineData("Prompted", "{\"type\": \"function\", \"name\":", false)]
    public void The_opening_tells_where_a_call_begins(string form, string text, bool isCall) =>
        Assert.Equal(isCall, Fits(Create(Enum.Parse<ToolCallForm>(form), Tool("a", "{}")).Opening!, text));

    [Fact]
    public void The_arguments_count_as_a_level_of_the_call()
    {
        string list = string.Concat(Enumerable.Repeat('[', 62)) + string.Concat(Enumerable.Repeat(']', 62));
        ToolGrammar grammar = Create(ToolCallForm.BareJson, Tool("a", "{}"));

        Assert.True(Fits(grammar.Call, $$$"""{"name": "a", "parameters": {"x": {{{list}}}}}"""));
        Assert.False(Fits(grammar.Call, $$$"""{"name": "a", "parameters": {"x": [{{{list}}}]}}"""));

        // So does the wrapper.
        grammar = Create(ToolCallForm.Prompted, Tool("a", "{}"));
        Assert.True(Fits(grammar.Call, $$$"""{"name": "a", "parameters": {"x": {{{list}}}}}"""));
        Assert.False(
            Fits(grammar.Call, $$$$"""{"type": "function", "function": {"name": "a", "parameters": {"x": {{{{list}}}}}}}""")
        );
    }

    [Fact]
    public void A_schema_that_is_not_supported_is_held_to_an_object_unless_the_tool_is_strict()
    {
        const string odd = """{"type":"object","properties":{"a":{"pattern":"x"}}}""";

        ToolGrammar grammar = Create(ToolCallForm.BareJson, Tool("a", odd), Tool("b", Person));
        ArgumentException error = Assert.Throws<ArgumentException>(() =>
            Create(ToolCallForm.BareJson, Tool("b", Person), Tool("a", odd) with { IsStrict = true })
        );

        Assert.Contains("'a'", Assert.Single(grammar.Loose));
        Assert.True(Fits(grammar.Call, """{"name": "a", "parameters": {"a": [1], "b": {}}}"""));
        Assert.False(Fits(grammar.Call, """{"name": "a", "parameters": []}"""));
        Assert.False(Fits(grammar.Call, """{"name": "b", "parameters": {}}"""));
        Assert.Contains("'a'", error.Message);
        Assert.Contains("pattern", error.Message);
    }

    [Fact]
    public void Random_calls_are_held_as_a_plain_reader_checks_them()
    {
        Random random = new(7);
        string[] names = ["a", "ab", "b"];
        int fitting = 0;
        for (int i = 0; i < 300; i++)
        {
            ToolCallForm form = (ToolCallForm)random.Next(3);
            string member = form == ToolCallForm.TaggedJson ? "arguments" : "parameters";
            ToolSchema[] tools = [.. names[..2].Select(name => Tool(name, RandomSchema(random, 2).ToJsonString()))];
            ToolGrammar grammar = Create(form, tools);
            for (int j = 0; j < 20; j++)
            {
                string name = names[random.Next(3)],
                    arguments = RandomObject(random, 2).ToJsonString();
                string json = $$"""{"name": "{{name}}", "{{member}}": {{arguments}}}""";
                string call = form == ToolCallForm.TaggedJson ? $"\n{json}\n" : json;
                JsonElement value = JsonElement.Parse(arguments);
                bool expected = tools.Any(tool => tool.Name == name && SchemaCheck.Fits(value, tool.Schema, tool.Schema));

                Assert.Equal((expected, $"{i} {j}"), (Fits(grammar.Call, call), $"{i} {j}"));
                if (!expected)
                    continue;
                fitting++;
                Assert.Equal(new ToolCall(name, arguments), grammar.Read(Encoding.UTF8.GetBytes(call)));
            }
        }

        Assert.InRange(fitting, 300, 5000);
    }

    [Theory]
    [InlineData("TaggedJson")]
    [InlineData("TaggedParameters")]
    public void Who_gives_up_waits_for_no_grammar(string form)
    {
        using CancellationTokenSource stop = new();
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            ToolGrammar.Create(Enum.Parse<ToolCallForm>(form), [Tool("a", Person)], stop.Token)
        );
    }

    private static ToolGrammar Create(ToolCallForm form, params ToolSchema[] tools) => ToolGrammar.Create(form, tools);

    private static ToolSchema Tool(string name, string schema)
    {
        JsonObject json = JsonNode.Parse(schema)!.AsObject();
        json.TryAdd("type", "object");
        return new ToolSchema(name, JsonElement.Parse(json.ToJsonString()), IsStrict: false);
    }

    private static JsonObject RandomSchema(Random random, int levels)
    {
        JsonObject properties = [];
        JsonArray required = [];
        foreach (string name in new[] { "x", "y" })
        {
            // The members that a schema does not name come last, so only the second one can be such.
            if (name == "y" && random.Next(3) == 0)
                continue;
            properties[name] =
                levels > 0 && random.Next(3) == 0
                    ? RandomSchema(random, levels - 1)
                    : random.Next(4) switch
                    {
                        0 => new JsonObject { ["type"] = "integer", ["minimum"] = 2 },
                        1 => new JsonObject { ["enum"] = new JsonArray("p", "q") },
                        2 => new JsonObject { ["type"] = new JsonArray("string", "null") },
                        _ => new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject { ["type"] = "boolean" },
                        },
                    };
            if (random.Next(3) == 0)
                required.Add((JsonNode)name);
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required,
            ["additionalProperties"] = random.Next(2) == 0,
        };
    }

    private static JsonObject RandomObject(Random random, int levels)
    {
        JsonObject value = [];
        foreach (string name in new[] { "x", "y" })
        {
            if (random.Next(3) == 0)
                continue;
            value[name] =
                levels > 0 && random.Next(3) == 0
                    ? RandomObject(random, levels - 1)
                    : random.Next(4) switch
                    {
                        0 => random.Next(5),
                        1 => random.Next(2) == 0 ? "p" : "r",
                        2 => null,
                        _ => new JsonArray(random.Next(2) == 0),
                    };
        }

        return value;
    }
}
