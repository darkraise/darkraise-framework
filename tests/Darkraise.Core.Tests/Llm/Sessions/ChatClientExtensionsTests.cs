using System.Text.Json.Nodes;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm.Sessions;

public sealed class ChatClientExtensionsTests
{
    private const string Prompt = "List the errors in this paragraph: She go to school.";
    private const string Fitting = """{"result":[{"wrong":"She go","right":"She goes","note":null}]}""";
    private const string Unfitting = """[{"wrong":"She go"}]""";

    private static readonly TokenUsage FirstUsage = new() { InputTokens = 90, OutputTokens = 12 };
    private static readonly TokenUsage SecondUsage = new() { InputTokens = 130, OutputTokens = 20 };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ShortForms_SendOneTextWithTheOptions()
    {
        var options = new ChatOptions { System = "Answer in one word." };
        using var client = new ScriptedChatClient().Answer("Hello").Answer("Hello");

        var whole = await client.CompleteAsync("Say hello.", options, Token);
        var pieces = await client.StreamAsync("Say hello.", options, Token).ToListAsync(Token);

        Assert.Equal("Hello", whole.Text);
        Assert.Equal("Hello", string.Concat(pieces.Select(update => update.Text)));
        Assert.All(client.Requests, request => Assert.Same(options, request.Options));
        Assert.All(client.Requests, request => Assert.Equal("Say hello.", Assert.Single(request.Messages).Text));
    }

    [Fact]
    public async Task TypedAnswer_IsAskedForWithTheSchemaOfItsType()
    {
        using var client = new ScriptedChatClient().Answer(Fitting, FirstUsage);

        var answer = await client.CompleteAsync(
            Prompt,
            SessionJson.Default.ListCorrection,
            new ChatOptions { System = "Be strict." },
            Token
        );

        Assert.True(answer.IsSuccessful);
        Assert.Equal(new Correction("She go", "She goes", null), Assert.Single(answer.Value));
        Assert.Equal(FirstUsage, answer.Usage);
        Assert.Equal(Fitting, answer.Text);
        var options = Assert.Single(client.Requests).Options!;
        Assert.Equal("Be strict.", options.System);
        Assert.Equal("List1", options.OutputFormat!.Name);
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse(
                    """{"type":"object","properties":{"result":{"type":"array","items":{"type":"object","properties":{"wrong":{"type":"string"},"right":{"type":"string"},"note":{"type":["string","null"]}},"required":["wrong","right","note"],"additionalProperties":false}}},"required":["result"],"additionalProperties":false}"""
                ),
                options.OutputFormat.Schema
            )
        );
    }

    [Theory]
    [InlineData("```json\n{\"wrong\":\"a\",\"right\":\"b\",\"note\":\"c\"}\n```")]
    [InlineData("\n```\n{\"wrong\":\"a\",\"right\":\"b\",\"note\":\"c\"}```\n")]
    [InlineData("  {\"wrong\":\"a\",\"right\":\"b\",\"note\":\"c\"}  ")]
    public async Task TypedAnswer_IsReadFromAFenceToo(string text)
    {
        using var client = new ScriptedChatClient().Answer(text);

        var answer = await client.CompleteAsync(Prompt, SessionJson.Default.Correction, cancellationToken: Token);

        Assert.Equal(new Correction("a", "b", "c"), answer.Value);
    }

    [Theory]
    [InlineData(Unfitting, "$[0].right is missing")]
    [InlineData("""{"result":[{"wrong":"a","wrong":"b"}]}""", "wrong")]
    [InlineData("Here are the errors:", "'H' is an invalid start of a value")]
    public async Task TypedAnswer_ThatDoesNotFitIsCorrectedOnce(string wrong, string problem)
    {
        var native = new ProviderContent("scripted", JsonText.Parse("[]"));
        using var client = new ScriptedChatClient()
            .Answer(new ChatResponse { Message = ChatMessage.Assistant(wrong) with { Native = native }, Usage = FirstUsage })
            .Answer(Fitting, SecondUsage);

        var answer = await client.CompleteAsync(Prompt, SessionJson.Default.ListCorrection, cancellationToken: Token);

        Assert.Single(answer.Value!);
        Assert.Equal(FirstUsage + SecondUsage, answer.Usage);
        var messages = client.Requests[1].Messages;
        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.User], messages.Select(message => message.Role));
        Assert.Equal(Prompt, messages[0].Text);
        Assert.Same(native, messages[1].Native);
        Assert.StartsWith("That is not the JSON that was asked for: ", messages[2].Text);
        Assert.Contains(problem, messages[2].Text);
        Assert.EndsWith(". Answer again with the whole JSON value alone.", messages[2].Text);
        Assert.NotNull(client.Requests[1].Options!.OutputFormat);
    }

    [Fact]
    public async Task TypedAnswer_ThatDoesNotFitTwiceIsAFailure()
    {
        using var client = new ScriptedChatClient()
            .Answer("Sorry.", FirstUsage)
            .Answer(
                new ChatResponse
                {
                    Message = ChatMessage.Assistant(Unfitting),
                    Usage = SecondUsage,
                    RequestId = "req_2",
                }
            );

        var answer = await client.CompleteAsync(Prompt, SessionJson.Default.ListCorrection, cancellationToken: Token);

        Assert.False(answer.IsSuccessful);
        Assert.Equal(LlmErrorKind.InvalidOutput, answer.Error!.Kind);
        Assert.Contains("$[0].right is missing", answer.Error.Message);
        Assert.Equal("req_2", answer.Error.RequestId);
        Assert.Equal(Unfitting, answer.Text);
        Assert.Null(answer.Value);
        Assert.Equal(FirstUsage + SecondUsage, answer.Usage);
        Assert.Equal(2, client.Requests.Count);
    }

    [Fact]
    public async Task TypedAnswer_IsAskedForAgainAsItWasWhenThereIsNothingToCorrect()
    {
        ScriptedChatClient[] clients =
        [
            new ScriptedChatClient().Answer(" \n"),
            new ScriptedChatClient().Fail(LlmErrorKind.InvalidOutput, "The schema could not be enforced."),
            new ScriptedChatClient().Answer(
                new ChatResponse
                {
                    Message = new ChatMessage(
                        ChatRole.Assistant,
                        [new TextPart("Searching."), new ToolCallPart("call_1", "search", "{}")]
                    ),
                    FinishReason = ChatFinishReason.ToolCalls,
                }
            ),
        ];

        foreach (var client in clients)
        {
            var answer = await client
                .Answer(Fitting)
                .CompleteAsync(Prompt, SessionJson.Default.ListCorrection, cancellationToken: Token);

            Assert.True(answer.IsSuccessful);
            Assert.Equal(Prompt, Assert.Single(client.Requests[1].Messages).Text);
        }
    }

    [Theory]
    [InlineData(LlmErrorKind.Refused)]
    [InlineData(LlmErrorKind.RateLimited)]
    public async Task TypedAnswer_KeepsAFailureOfTheClient(LlmErrorKind kind)
    {
        using var client = new ScriptedChatClient().Fail(kind);

        var answer = await client.CompleteAsync(Prompt, SessionJson.Default.ListCorrection, cancellationToken: Token);

        Assert.Equal(kind, answer.Error!.Kind);
        Assert.Single(client.Requests);
    }

    [Fact]
    public async Task TypedAnswer_ThatWasCutOffIsTruncated()
    {
        using var client = new ScriptedChatClient().Answer(
            new ChatResponse
            {
                Message = ChatMessage.Assistant("""{"result":[{"wrong":"She g"""),
                FinishReason = ChatFinishReason.Length,
                RawFinishReason = "length",
                Model = "gpt-6-luna",
                Warnings = ["No seed."],
            }
        );

        var answer = await client.CompleteAsync(Prompt, SessionJson.Default.ListCorrection, cancellationToken: Token);

        Assert.Equal(LlmErrorKind.Truncated, answer.Error!.Kind);
        Assert.Equal(ChatFinishReason.Length, answer.FinishReason);
        Assert.Equal("length", answer.RawFinishReason);
        Assert.Equal("gpt-6-luna", answer.Model);
        Assert.Equal(["No seed."], answer.Warnings);
        Assert.Single(client.Requests);
    }

    [Fact]
    public async Task TypedAnswer_RefusesWhatCannotGoTogether()
    {
        using var client = new ScriptedChatClient();
        var tool = ChatTool.Create("find", "Finds.", SessionJson.Default.WeatherQuery, (_, _) => Task.FromResult(""));
        ChatOptions[] wrong =
        [
            new() { Tools = [tool] },
            new() { OutputFormat = new("mine", new JsonObject { ["type"] = "object" }) },
        ];

        foreach (var options in wrong)
            await Assert.ThrowsAsync<ArgumentException>(() =>
                client.CompleteAsync(Prompt, SessionJson.Default.ListCorrection, options, Token)
            );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.CompleteAsync(Prompt, SessionJson.Default.DictionaryStringString, cancellationToken: Token)
        );
        Assert.Empty(client.Requests);
    }
}
