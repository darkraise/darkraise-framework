using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

public sealed class ChatResponseTests
{
    [Fact]
    public void Response_GivesTheTextAndTheCallsOfItsMessage()
    {
        var call = new ToolCallPart("toolu_01", "get_weather", "{}");
        var response = new ChatResponse
        {
            Message = new ChatMessage(ChatRole.Assistant, [new TextPart("I'll check."), call]),
            FinishReason = ChatFinishReason.ToolCalls,
        };

        Assert.True(response.IsSuccessful);
        Assert.Equal("I'll check.", response.Text);
        Assert.Same(call, Assert.Single(response.ToolCalls));
    }

    [Fact]
    public void Response_WithAnErrorIsNoSuccessAlsoWhenAPartArrived()
    {
        var error = new LlmError(LlmErrorKind.Interrupted, "The answer broke off.");
        var empty = new ChatResponse { Error = error };
        var partial = new ChatResponse<string> { Error = error, Message = ChatMessage.Assistant("Once upon") };

        Assert.False(empty.IsSuccessful);
        Assert.Equal("", empty.Text);
        Assert.Empty(empty.ToolCalls);
        Assert.False(partial.IsSuccessful);
        Assert.Equal("Once upon", partial.Text);
    }

    [Theory]
    [InlineData(LlmErrorKind.InvalidRequest, false)]
    [InlineData(LlmErrorKind.Unsupported, false)]
    [InlineData(LlmErrorKind.Authentication, false)]
    [InlineData(LlmErrorKind.PermissionDenied, false)]
    [InlineData(LlmErrorKind.NotFound, false)]
    [InlineData(LlmErrorKind.Billing, false)]
    [InlineData(LlmErrorKind.ContextTooLong, false)]
    [InlineData(LlmErrorKind.RateLimited, true)]
    [InlineData(LlmErrorKind.Overloaded, true)]
    [InlineData(LlmErrorKind.ServerError, true)]
    [InlineData(LlmErrorKind.Timeout, true)]
    [InlineData(LlmErrorKind.Connection, true)]
    [InlineData(LlmErrorKind.Interrupted, true)]
    [InlineData(LlmErrorKind.InvalidResponse, false)]
    [InlineData(LlmErrorKind.Refused, false)]
    [InlineData(LlmErrorKind.Truncated, false)]
    [InlineData(LlmErrorKind.InvalidOutput, false)]
    [InlineData(LlmErrorKind.ToolLimit, false)]
    public void Error_IsTransientWhenTheSameRequestMaySucceedLater(LlmErrorKind kind, bool expected)
    {
        Assert.Equal(expected, new LlmError(kind, "message").IsTransient);
    }
}
