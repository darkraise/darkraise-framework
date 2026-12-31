using System.Text.Json.Nodes;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

public sealed class ChatRequestsTests
{
    private static readonly ToolCallPart Paris = new("toolu_01", "get_weather", """{"location":"Paris"}""");
    private static readonly ToolCallPart London = new("toolu_02", "get_weather", """{"location":"London"}""");
    private static readonly ChatMessage Question = ChatMessage.User("What is the weather like?");
    private static readonly ChatMessage Calls = new(ChatRole.Assistant, [new TextPart("I'll check."), Paris, London]);

    [Theory]
    [InlineData("model-of-the-request", "model-of-the-client", "model-of-the-request")]
    [InlineData(null, "model-of-the-client", "model-of-the-client")]
    [InlineData("", "model-of-the-client", "model-of-the-client")]
    [InlineData("model-of-the-request", "", "model-of-the-request")]
    public void Validate_GivesTheModelOfTheRequestElseOfTheClient(string? requested, string client, string expected)
    {
        var request = new ChatRequest
        {
            Messages = [Question],
            Options = new ChatOptions { Model = requested },
        };

        Assert.Equal(expected, ChatRequests.Validate(request, client));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Validate_RefusesARequestWithoutAModel(string client)
    {
        AssertRefused(new ChatRequest { Messages = [Question] }, "names a model", client);
    }

    [Fact]
    public void Validate_RefusesNullAndNoMessage()
    {
        Assert.Throws<ArgumentNullException>(() => ChatRequests.Validate(null!, "model"));
        AssertRefused(Request(), "no message");
    }

    [Fact]
    public void Validate_RefusesALastMessageOfTheModel()
    {
        AssertRefused(Request(Question, ChatMessage.Assistant("The answer is (")), "last message is the model's");
        AssertRefused(Request(Question, Calls), "last message is the model's");
    }

    [Fact]
    public void Validate_TakesToolRoundsThatAreAnswered()
    {
        var second = new ChatMessage(ChatRole.Assistant, [Paris with { Id = "toolu_03" }]);

        var model = ChatRequests.Validate(
            Request(
                Question,
                Calls,
                ChatMessage.ToolResults(Result("toolu_01"), Result("toolu_02")),
                second,
                ChatMessage.ToolResults(Result("toolu_03")),
                ChatMessage.User("And tomorrow?")
            ),
            "model"
        );

        Assert.Equal("model", model);
    }

    [Fact]
    public void Validate_TakesTwoCallsWithOneId()
    {
        var calls = new ChatMessage(ChatRole.Assistant, [Paris with { Id = "" }, London with { Id = "" }]);

        ChatRequests.Validate(Request(Question, calls, ChatMessage.ToolResults(Result(""), Result(""))), "model");
    }

    [Theory]
    [InlineData("toolu_01")]
    [InlineData("toolu_01 toolu_09")]
    [InlineData("toolu_01 toolu_01")]
    [InlineData("toolu_01 toolu_02 toolu_03")]
    [InlineData("toolu_02 toolu_01")]
    [InlineData("")]
    public void Validate_RefusesResultsThatAreNotThoseOfTheCalls(string answered)
    {
        var results = new ChatMessage(
            ChatRole.Tool,
            [.. answered.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Result)]
        );

        AssertRefused(Request(Question, Calls, results), "one result for each tool call");
    }

    [Fact]
    public void Validate_RefusesToolMessagesWithoutCallsAndCallsWithoutResults()
    {
        var results = ChatMessage.ToolResults(Result("toolu_01"), Result("toolu_02"));

        AssertRefused(Request(results), "calls no tool");
        AssertRefused(Request(Question, Calls, results, results), "calls no tool");
        AssertRefused(Request(Question, Calls, Question), "does not hold their results");
        AssertRefused(Request(Question, Calls, ChatMessage.Assistant("Done."), Question), "does not hold their results");
    }

    [Fact]
    public void Validate_RefusesCallsAndResultsInMessagesOfAnotherRole()
    {
        var text = new ChatMessage(ChatRole.Tool, [Result("toolu_01"), Result("toolu_02"), new TextPart("Both are done.")]);

        AssertRefused(Request(Question, Calls, text), "nothing else");
        AssertRefused(Request(ChatMessage.User(Paris)), "not the model's");
        AssertRefused(Request(ChatMessage.User(Result("toolu_01"))), "no tool message");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_RefusesATokenLimitBelowOne(int limit)
    {
        AssertRefused(new ChatOptions { MaxOutputTokens = limit }, "MaxOutputTokens is below 1");
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Validate_RefusesNumbersThatAreNotFinite(double number)
    {
        AssertRefused(new ChatOptions { Temperature = number }, "Temperature is not a finite number");
        AssertRefused(new ChatOptions { TopP = number }, "TopP is not a finite number");
        AssertRefused(new ChatOptions { MinP = number }, "MinP is not a finite number");
        AssertRefused(new ChatOptions { RepetitionPenalty = number }, "RepetitionPenalty is not a finite number");
    }

    [Fact]
    public void Validate_RefusesTwoToolsWithOneNameAndAChoiceOfNone()
    {
        AssertRefused(new ChatOptions { Tools = [Tool("find"), Tool("find")] }, "Two tools are named 'find'");
        AssertRefused(
            new ChatOptions { Tools = [Tool("find")], ToolChoice = ChatToolChoice.ForTool("Find") },
            "The tool choice names 'Find'"
        );
    }

    [Fact]
    public void Validate_TakesOptionsThatAreInOrder()
    {
        var options = new ChatOptions
        {
            MaxOutputTokens = 1,
            Temperature = 0,
            TopP = 1,
            MinP = 0.05,
            RepetitionPenalty = 1.1,
            Tools = [Tool("find"), Tool("Find")],
            ToolChoice = ChatToolChoice.ForTool("Find"),
        };

        ChatRequests.Validate(new ChatRequest { Messages = [Question], Options = options }, "model");
        ChatRequests.Validate(
            new ChatRequest
            {
                Messages = [Question],
                Options = new ChatOptions { ToolChoice = ChatToolChoice.Auto },
            },
            "model"
        );
    }

    [Theory]
    [InlineData("toolu_01A09q90qw90lq917835lq9", true)]
    [InlineData("call-1", true)]
    [InlineData("", false)]
    [InlineData("functions.find:0", false)]
    [InlineData("найти", false)]
    [InlineData("call_1\n", false)]
    public void IsIdentifier_TakesWhatEveryProviderTakes(string text, bool expected)
    {
        Assert.Equal(expected, ChatRequests.IsIdentifier(text));
        Assert.True(ChatRequests.IsIdentifier(new string('a', 64)));
        Assert.False(ChatRequests.IsIdentifier(new string('a', 65)));
    }

    private static ChatRequest Request(params ChatMessage[] messages) => new() { Messages = messages };

    private static ToolResultPart Result(string id) => new(id, "get_weather", ToolOutput.FromText("15 degrees"));

    private static ChatTool Tool(string name) =>
        new(name, "Finds a term.", new JsonObject { ["type"] = "object" }, (_, _) =>
            Task.FromResult(ToolOutput.FromText("found"))
        );

    private static void AssertRefused(ChatOptions options, string reason) =>
        AssertRefused(new ChatRequest { Messages = [Question], Options = options }, reason);

    private static void AssertRefused(ChatRequest request, string reason, string clientModel = "model")
    {
        var refusal = Assert.Throws<ArgumentException>(() => ChatRequests.Validate(request, clientModel));

        Assert.Contains(reason, refusal.Message);
        Assert.Equal("request", refusal.ParamName);
    }
}
