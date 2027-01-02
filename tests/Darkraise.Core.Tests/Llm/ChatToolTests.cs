using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

public sealed class ChatToolTests
{
    [Fact]
    public async Task Constructor_KeepsWhatItIsGiven()
    {
        var schema = Schema();

        var tool = new ChatTool("get_weather", "Gets the weather.", schema, EchoAsync);
        var output = await tool.Handler(JsonElement.Parse("""{"location":"Paris"}"""), TestContext.Current.CancellationToken);

        Assert.Equal("get_weather", tool.Name);
        Assert.Equal("Gets the weather.", tool.Description);
        Assert.Same(schema, tool.InputSchema);
        Assert.False(tool.IsStrict);
        Assert.Equal(new TextPart("""{"location":"Paris"}"""), Assert.Single(output.Parts));
    }

    [Theory]
    [InlineData("")]
    [InlineData("get weather")]
    [InlineData("погода")]
    public void Constructor_RefusesANameThatNoProviderTakes(string name)
    {
        var refusal = Assert.Throws<ArgumentException>(() => new ChatTool(name, "Gets the weather.", Schema(), EchoAsync));

        Assert.Equal("name", refusal.ParamName);
    }

    [Theory]
    [InlineData("""{"type":"array"}""")]
    [InlineData("""{"type":["object","null"]}""")]
    [InlineData("""{"properties":{}}""")]
    public void Constructor_RefusesASchemaWithoutAnObjectAtItsRoot(string schema)
    {
        var refusal = Assert.Throws<ArgumentException>(() =>
            new ChatTool("get_weather", "Gets the weather.", JsonNode.Parse(schema)!.AsObject(), EchoAsync)
        );

        Assert.Equal("inputSchema", refusal.ParamName);
    }

    [Fact]
    public void Output_IsATextOrAnErrorTheModelReads()
    {
        var text = ToolOutput.FromText("15 degrees");
        var error = ToolOutput.FromError("The weather service is not available.");

        Assert.False(text.IsError);
        Assert.Equal(new TextPart("15 degrees"), Assert.Single(text.Parts));
        Assert.True(error.IsError);
        Assert.Equal(new TextPart("The weather service is not available."), Assert.Single(error.Parts));
    }

    private static JsonObject Schema() =>
        new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["location"] = new JsonObject { ["type"] = "string" } },
        };

    private static Task<ToolOutput> EchoAsync(JsonElement arguments, CancellationToken cancellationToken) =>
        Task.FromResult(ToolOutput.FromText(arguments.GetRawText()));
}
