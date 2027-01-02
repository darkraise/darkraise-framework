using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Llm.Gemini;
using Darkraise.Llm.Http;
using Darkraise.Llm.OpenAi;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Tests.Llm.Http;

namespace Darkraise.Tests.Llm.Sessions;

// The streams of answers whose token limit came inside the arguments of a call.
public sealed class CutOffToolCallTests
{
    private const string Anthropic = """
        data: {"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","content":[],"model":"m","stop_reason":null,"usage":{"input_tokens":1,"output_tokens":1}}}

        data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":"I look."}}

        data: {"type":"content_block_stop","index":0}

        data: {"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"toolu_1","name":"get_current_weather","input":{}}}

        data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"location\":\"Bos"}}

        data: {"type":"message_delta","delta":{"stop_reason":"max_tokens","stop_sequence":null},"usage":{"output_tokens":9}}

        data: {"type":"message_stop"}


        """;

    private const string OpenAi = """
        data: {"type":"response.output_item.added","output_index":0,"item":{"type":"function_call","id":"fc_1","call_id":"call_1","name":"get_current_weather","arguments":""}}

        data: {"type":"response.function_call_arguments.delta","output_index":0,"delta":"{\"location\":\"Bos"}

        data: {"type":"response.incomplete","response":{"id":"resp_1","status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},"output":[]}}


        """;

    private const string Gemini = """
        data: {"event_type":"step.start","index":0,"step":{"type":"function_call","id":"a","name":"get_current_weather","arguments":{}}}

        data: {"event_type":"step.delta","index":0,"delta":{"type":"arguments_delta","arguments":"{\"location\":\"Bos"}}

        data: {"event_type":"step.stop","index":0}

        data: {"event_type":"interaction.completed","interaction":{"id":"v1_1","status":"incomplete"}}


        """;

    private const string Compatible = """
        data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"get_current_weather","arguments":"{\"location\":\"Bos"}}]}}]}

        data: {"choices":[{"index":0,"delta":{},"finish_reason":"length"}]}

        data: [DONE]


        """;

    [Theory]
    [InlineData("anthropic", Anthropic)]
    [InlineData("openai", OpenAi)]
    [InlineData("gemini", Gemini)]
    [InlineData("llamacpp", Compatible)]
    public async Task A_turn_whose_call_was_cut_off_is_an_error_and_not_an_answer(string name, string stream)
    {
        var provider = new ScriptedProvider().Stream(stream);
        using var client = Client(name, provider);
        var tool = ChatTool.Create<WeatherQuery>(
            "get_current_weather",
            "Get the current weather in a given location",
            SessionJson.Default.WeatherQuery,
            (_, _) => throw new InvalidOperationException("The tool must not run.")
        );
        var session = new ChatSession(client, new ChatSessionOptions { Chat = new ChatOptions { Tools = [tool] } });

        var answer = await session.SendAsync("How is the weather in Boston?", TestContext.Current.CancellationToken);

        Assert.Equal((name, LlmErrorKind.Truncated), (client.Provider, answer.Error?.Kind));
        Assert.Equal(ChatFinishReason.Length, answer.FinishReason);
        Assert.Empty(session.Messages);
        Assert.Single(provider.Sent);
    }

    private static IChatClient Client(string name, ScriptedProvider provider) =>
        name switch
        {
            "anthropic" => new AnthropicClient(With(new AnthropicOptions()), provider.Clock, provider),
            "openai" => new OpenAiClient(With(new OpenAiOptions()), provider.Clock, provider),
            "gemini" => new GeminiClient(With(new GeminiOptions()), provider.Clock, provider),
            _ => new OpenAiCompatibleClient(
                With(new OpenAiCompatibleOptions { Server = CompatibleServer.LlamaCpp }),
                provider.Clock,
                provider
            ),
        };

    private static TOptions With<TOptions>(TOptions options)
        where TOptions : LlmClientOptions
    {
        (options.ApiKey, options.Model) = ("key", "m");
        return options;
    }
}
