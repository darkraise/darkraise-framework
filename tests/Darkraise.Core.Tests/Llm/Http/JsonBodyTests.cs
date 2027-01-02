using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Http;

namespace Darkraise.Tests.Llm.Http;

public sealed class JsonBodyTests
{
    [Theory]
    [InlineData("", "{}")]
    [InlineData(" \n", "{}")]
    [InlineData("""{"a":1}""", """{"a":1}""")]
    [InlineData("[1]", """{"INVALID_JSON":"[1]"}""")]
    [InlineData("null", """{"INVALID_JSON":"null"}""")]
    [InlineData("""{"a":""", """{"INVALID_JSON":"{\"a\":"}""")]
    public void Arguments_are_always_an_object(string arguments, string expected)
    {
        Assert.Equal(expected, JsonBody.ToText(JsonBody.ToArguments(arguments)));
    }

    [Theory]
    [InlineData("""{"b":2}""", """{"a":{"x":1,"y":[1,null]},"b":2}""")]
    [InlineData("""{"a":{"x":null,"z":{"q":true}}}""", """{"a":{"y":[1,null],"z":{"q":true}}}""")]
    [InlineData("""{"a":{"y":[2]}}""", """{"a":{"x":1,"y":[2]}}""")]
    [InlineData("""{"a":null,"none":null}""", "{}")]
    [InlineData("""{"a":5}""", """{"a":5}""")]
    [InlineData("""{"c":{"d":null,"e":1}}""", """{"a":{"x":1,"y":[1,null]},"c":{"e":1}}""")]
    public void Extra_objects_are_merged_null_removes_and_anything_else_replaces(string extra, string expected)
    {
        var added = JsonNode.Parse(extra)!.AsObject();

        // Twice, because the options of a caller serve many calls.
        for (var i = 0; i < 2; i++)
        {
            var body = JsonNode.Parse("""{"a":{"x":1,"y":[1,null]}}""")!.AsObject();
            Assert.Equal(expected, Encoding.UTF8.GetString(JsonBody.Write(body, added)));
        }
        Assert.Equal(extra, added.ToJsonString());
    }

    [Fact]
    public void Letters_are_written_as_they_are_and_files_as_base64()
    {
        var body = new JsonObject
        {
            ["text"] = "Привет \"<b>\"\n",
            ["data"] = JsonBody.ToBase64(new byte[] { 0xFB, 0xEF, 0xFF }),
        };

        Assert.Equal("""{"text":"Привет \"<b>\"\n","data":"++//"}""", Encoding.UTF8.GetString(JsonBody.Write(body)));
    }

    [Theory]
    [InlineData("""{"type":"thinking","signature":"Eq+/=","n":1.50}""")]
    [InlineData("""[{"a":null},"b",true]""")]
    [InlineData("\"text\"")]
    public void What_a_provider_sent_goes_back_equal(string json)
    {
        var element = JsonText.Parse(json);

        var written = JsonBody.Write(new JsonObject { ["content"] = JsonBody.ToNode(element) });

        Assert.True(JsonElement.DeepEquals(element, JsonText.Parse(written).GetProperty("content")));
        Assert.Null(JsonBody.ToNode(JsonText.Parse("null")));
    }

    [Fact]
    public void An_object_from_a_stream_becomes_an_element()
    {
        var element = JsonBody.ToElement(new JsonObject { ["text"] = "рейнджер", ["n"] = 3 });

        Assert.Equal(("рейнджер", 3), (JsonText.String(element, "text"), JsonText.Long(element, "n")));
    }

    [Fact]
    public void The_schema_stands_behind_the_instructions()
    {
        var format = new ChatOutputFormat("answer", new JsonObject { ["type"] = "object", ["description"] = "Ответ" });
        const string Request =
            "Answer with one JSON value that fits this JSON Schema, and with nothing else:\n{\"type\":\"object\",\"description\":\"Ответ\"}";

        Assert.Equal(Request, SchemaPrompt.Append(null, format));
        Assert.Equal($"Be brief.\n\n{Request}", SchemaPrompt.Append("Be brief.", format));
    }
}
