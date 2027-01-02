using System.Text.Json.Nodes;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm.Sessions;

public sealed class TypedChatToolTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_MakesAStrictToolWithTheSchemaOfItsArguments()
    {
        var expected = JsonNode.Parse(
            """{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"},"unit":{"anyOf":[{"type":"string","enum":["celsius","fahrenheit"]},{"type":"null"}]}},"required":["location","unit"],"additionalProperties":false}"""
        );
        WeatherQuery? received = null;
        var tool = ChatTool.Create(
            "get_current_weather",
            "Get the current weather in a given location",
            SessionJson.Default.WeatherQuery,
            (query, _) =>
            {
                received = query;
                return Task.FromResult("22 degrees");
            }
        );

        var output = await tool.Handler(JsonText.Parse("""{"location":"Boston, MA","unit":"celsius"}"""), Token);

        Assert.True(tool.IsStrict);
        Assert.True(JsonNode.DeepEquals(expected, tool.InputSchema), tool.InputSchema.ToJsonString());
        Assert.Equal(new WeatherQuery("Boston, MA", TemperatureUnit.Celsius), received);
        Assert.False(output.IsError);
        Assert.Equal(new TextPart("22 degrees"), Assert.Single(output.Parts));
    }

    [Fact]
    public async Task Create_WritesATypedResultAsJsonInItsOwnScript()
    {
        var tool = ChatTool.Create(
            "get_current_weather",
            "Get the current weather in a given location",
            SessionJson.Default.WeatherQuery,
            SessionJson.Default.Weather,
            (query, _) => Task.FromResult(new Weather($"{query.Location}: снег", -4))
        );

        var output = await tool.Handler(JsonText.Parse("""{"location":"Москва"}"""), Token);

        Assert.Equal(new TextPart("""{"summary":"Москва: снег","degrees":-4}"""), Assert.Single(output.Parts));
    }

    [Theory]
    [InlineData("{}", "The arguments do not fit the schema: $.location is missing")]
    [InlineData("""{"location":7}""", "The arguments do not fit the schema: $.location is of type number, not string")]
    [InlineData(
        """{"location":"Boston","unit":"kelvin"}""",
        "The arguments do not fit the schema: $.unit is none of celsius, fahrenheit"
    )]
    public async Task Create_TellsTheModelWhatDoesNotFit(string arguments, string expected)
    {
        var tool = ChatTool.Create<WeatherQuery>(
            "get_current_weather",
            "Get the current weather in a given location",
            SessionJson.Default.WeatherQuery,
            (_, _) => throw new InvalidOperationException("The handler must not run.")
        );

        var output = await tool.Handler(JsonText.Parse(arguments), Token);

        Assert.True(output.IsError);
        Assert.Equal(new TextPart(expected), Assert.Single(output.Parts));
    }

    [Fact]
    public async Task Create_TellsTheModelThatAHandlerReturnedNoText()
    {
        var tool = ChatTool.Create("get", "", SessionJson.Default.WeatherQuery, (_, _) => Task.FromResult<string>(null!));

        var output = await tool.Handler(JsonText.Parse("""{"location":"Boston"}"""), Token);

        Assert.True(output.IsError);
        Assert.Equal(new TextPart("The tool returned no result."), Assert.Single(output.Parts));
    }

    [Fact]
    public async Task Create_MakesAToolThatIsNotStrictAndStillChecksItsArguments()
    {
        var text = ChatTool.Create("get", "", SessionJson.Default.WeatherQuery, (_, _) => Task.FromResult(""), isStrict: false);
        var typed = ChatTool.Create(
            "get",
            "",
            SessionJson.Default.WeatherQuery,
            SessionJson.Default.Weather,
            (_, _) => Task.FromResult(new Weather("", 0)),
            isStrict: false
        );

        Assert.Equal((false, false), (text.IsStrict, typed.IsStrict));
        Assert.True((await text.Handler(JsonText.Parse("{}"), Token)).IsError);
    }

    [Fact]
    public void Create_RefusesATypeWithoutASchemaAtOnce()
    {
        Assert.Throws<ArgumentException>(() =>
            ChatTool.Create("find", "Finds.", SessionJson.Default.DictionaryStringString, (_, _) => Task.FromResult(""))
        );
    }
}
