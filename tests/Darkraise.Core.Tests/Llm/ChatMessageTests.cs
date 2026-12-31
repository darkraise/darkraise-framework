using System.Text.Json;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

public sealed class ChatMessageTests
{
    private static readonly ProviderContent Native = new(
        "anthropic",
        JsonElement.Parse("""[{"type":"text","text":"I'll check the current weather in San Francisco for you."}]""")
    );

    [Fact]
    public void Text_JoinsTheTextPartsAlone()
    {
        var message = new ChatMessage(
            ChatRole.Assistant,
            [
                new ReasoningPart("The user wants the weather."),
                new TextPart("I'll check "),
                new ToolCallPart("toolu_01", "get_weather", "{}"),
                new TextPart("the weather."),
            ]
        );

        Assert.Equal("I'll check the weather.", message.Text);
        Assert.Equal("", new ChatMessage(ChatRole.Assistant, []).Text);
    }

    [Fact]
    public void Factories_SetTheRoleAndTheParts()
    {
        var picture = new FilePart(new byte[] { 0x89, 0x50 }, "image/png");
        var result = new ToolResultPart("toolu_01", "get_weather", ToolOutput.FromText("15 degrees"));

        var question = ChatMessage.User(new TextPart("What is this?"), picture);

        Assert.Equal(ChatRole.User, ChatMessage.User("Hello").Role);
        Assert.Equal(ChatRole.User, question.Role);
        Assert.Same(picture, question.Parts[1]);
        Assert.Equal(ChatRole.Assistant, ChatMessage.Assistant("Hello").Role);
        Assert.Equal(ChatRole.Tool, ChatMessage.ToolResults(result).Role);
        Assert.Same(result, Assert.Single(ChatMessage.ToolResults(result).Parts));
    }

    [Fact]
    public void Copy_WithOtherPartsHasNoNative()
    {
        var message = ChatMessage.Assistant("I'll check.") with { Native = Native };

        var changed = message with { Parts = [new TextPart("Shorter.")] };

        Assert.Same(Native, message.Native);
        Assert.Same(Native, (message with { }).Native);
        Assert.Null(changed.Native);
        Assert.Equal("Shorter.", changed.Text);
        Assert.Same(Native, (message with { Parts = [], Native = Native }).Native);
    }

    [Fact]
    public void ANull_IsRefusedWhereItIsPassed()
    {
        Assert.Throws<ArgumentNullException>(() => ChatMessage.User((string)null!));
        Assert.Throws<ArgumentNullException>(() => ChatMessage.User((IReadOnlyList<ChatPart>)null!));
        Assert.Throws<ArgumentNullException>(() => ChatMessage.Assistant(null!));
        Assert.Throws<ArgumentNullException>(() => ChatMessage.ToolResults((IReadOnlyList<ToolResultPart>)null!));
        Assert.Throws<ArgumentNullException>(() => ChatToolChoice.ForTool(null!));
        Assert.Throws<ArgumentNullException>(() => new FilePart((Uri)null!, "image/png"));
        Assert.Throws<ArgumentNullException>(() => new FilePart(new Uri("https://example.com/a.png"), null!));
        Assert.Throws<ArgumentNullException>(() => new FilePart(new byte[] { 1 }, null!));
    }

    [Fact]
    public void FilePart_HasBytesOrAnAddress()
    {
        var address = new Uri("https://example.com/map.png");

        var linked = new FilePart(address, "image/png") { FileName = "map.png" };
        var sent = new FilePart(new byte[] { 1, 2, 3 }, "image/png");

        Assert.Equal(address, linked.Address);
        Assert.True(linked.Data.IsEmpty);
        Assert.Null(sent.Address);
        Assert.Equal(3, sent.Data.Length);
    }
}
