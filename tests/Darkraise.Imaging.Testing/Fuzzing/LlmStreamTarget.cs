using System.Net;
using System.Text;
using System.Text.Json;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Llm.Gemini;
using Darkraise.Llm.Http;
using Darkraise.Llm.Ollama;
using Darkraise.Llm.OpenAi;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Tests.Llm.Anthropic;
using Darkraise.Tests.Llm.Gemini;
using Darkraise.Tests.Llm.Ollama;
using Darkraise.Tests.Llm.OpenAi;
using Darkraise.Tests.Llm.OpenAiCompatible;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>llm-stream</c> target: two selector bytes, then what a provider of chat models answers. The first byte picks
/// the provider and whether the answer is a stream, one whole JSON value or the body of an error; the second is the most
/// bytes that one read returns, 0 for no limit. The client of the provider reads the answer twice, whole and in such pieces.
/// </summary>
/// <remarks>
/// A client puts every failure into its response, so each exception is a finding. These are findings too: two readings that
/// differ, a reading that does not end with its response, and a stream that is a success without the end mark of its provider.
/// </remarks>
public static class LlmStreamTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the client.</summary>
    public const int MaxInputBytes = 1_048_576;

    private const long HeapCeiling = 1L << 30;

    private const string Model = "fuzz-model";
    private const string Key = "sk-fuzz/9f+7Qx==";

    private enum Provider
    {
        Anthropic,
        OpenAi,
        OpenAiCompatible,
        Gemini,
        Ollama,
    }

    private enum Answer
    {
        Stream,
        Whole,
        Error,
    }

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "llm-stream",
            ["Darkraise.Llm", "Darkraise.Net.Sse"],
            [
                "src/Darkraise/Llm",
                "src/Darkraise/Net/Http/RestClient.cs",
                "src/Darkraise/Net/Http/RestStreamResponse.cs",
                "src/Darkraise/Net/Sse/SseReader.cs",
                "src/Darkraise/Net/Sse/ServerSentEvent.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/LlmStreamTarget.cs",
                // Its SplitReadStream.
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlPacketsTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(0, 0, 0, HeapCeiling),
            "llm-stream.dict",
            false,
            Run,
            _ => false
        );

    /// <summary>The seeds, by their names: a stream, a whole answer and an error of each provider.</summary>
    internal static Dictionary<string, byte[]> Seeds() =>
        new()
        {
            ["anthropic-stream"] = Seed(Provider.Anthropic, Answer.Stream, AnthropicDocFixtures.A21),
            ["anthropic-whole"] = Seed(Provider.Anthropic, Answer.Whole, AnthropicDocFixtures.A12),
            ["anthropic-error"] = Seed(Provider.Anthropic, Answer.Error, AnthropicDocFixtures.A26),
            ["openai-stream"] = Seed(Provider.OpenAi, Answer.Stream, OpenAiComposedFixtures.Turn),
            ["openai-whole"] = Seed(Provider.OpenAi, Answer.Whole, OpenAiComposedFixtures.TurnResponse),
            ["openai-error"] = Seed(Provider.OpenAi, Answer.Error, OpenAiComposedFixtures.F_ERR_1),
            ["compatible-stream"] = Seed(Provider.OpenAiCompatible, Answer.Stream, ConstructedFixtures.F_CHAT_S2),
            ["compatible-whole"] = Seed(Provider.OpenAiCompatible, Answer.Whole, OfficialFixtures.F_OR_2),
            ["compatible-error"] = Seed(Provider.OpenAiCompatible, Answer.Error, ConstructedFixtures.F_MIS_2),
            ["gemini-stream"] = Seed(Provider.Gemini, Answer.Stream, GeminiComposedFixtures.Turn),
            ["gemini-whole"] = Seed(Provider.Gemini, Answer.Whole, GeminiComposedFixtures.TurnResponse),
            ["gemini-error"] = Seed(Provider.Gemini, Answer.Error, GeminiDocFixtures.G19),
            ["ollama-stream"] = Seed(Provider.Ollama, Answer.Stream, OllamaConstructedFixtures.F_OLL_S3 + "\n"),
            ["ollama-whole"] = Seed(Provider.Ollama, Answer.Whole, OllamaDocFixtures.F_OLL_1),
            ["ollama-error"] = Seed(Provider.Ollama, Answer.Error, OllamaDocFixtures.F_OLL_E1),
        };

    private static byte[] Seed(Provider provider, Answer answer, string body) =>
        [(byte)((int)answer * Enum.GetValues<Provider>().Length + (int)provider), 7, .. Encoding.UTF8.GetBytes(body)];

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length > MaxInputBytes)
            return;
        context.MarkIdentifyDone();
        var provider = (Provider)(input.Span[0] % Enum.GetValues<Provider>().Length);
        var answer = (Answer)(input.Span[0] / Enum.GetValues<Provider>().Length % Enum.GetValues<Answer>().Length);
        int chunk = input.Span[1] == 0 ? int.MaxValue : input.Span[1];
        // The body completes every read at once, so the awaits below finish on the oracle's thread.
        RunAsync(provider, answer, input[2..].ToArray(), chunk, context.CancellationToken).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(Provider provider, Answer answer, byte[] body, int chunk, CancellationToken cancellation)
    {
        List<string> whole = await ReadAsync(provider, answer, body, int.MaxValue, cancellation);
        List<string> pieces = await ReadAsync(provider, answer, body, chunk, cancellation);
        int same = whole.Zip(pieces).TakeWhile(pair => pair.First == pair.Second).Count();
        if (same < Math.Max(whole.Count, pieces.Count))
        {
            throw new InvalidOperationException(
                $"The answer gives '{whole.ElementAtOrDefault(same)}' in one piece and '{pieces.ElementAtOrDefault(same)}' in pieces "
                    + $"of at most {chunk} bytes."
            );
        }
    }

    // What the client gave, in the order in which it came.
    private static async Task<List<string>> ReadAsync(
        Provider provider,
        Answer answer,
        byte[] body,
        int chunk,
        CancellationToken cancellation
    )
    {
        var given = new List<string>();
        ChatResponse? response = null;
        using IChatClient client = Client(provider, new Handler(body, chunk, answer, provider));
        await foreach (ChatUpdate update in client.StreamAsync("Hello!", cancellationToken: cancellation))
        {
            if (response is not null)
                throw new InvalidOperationException("Something follows the response.");
            response = update.Response;
            if (response is null)
                given.Add(update.ToString());
        }

        if (response is null)
            throw new InvalidOperationException("The stream ended without its response.");
        if (response.IsSuccessful && answer == Answer.Stream && !await HasEndAsync(provider, body, cancellation))
            throw new InvalidOperationException("A stream without its end mark became an answer.");
        Describe(response, given);
        return given;
    }

    private static void Describe(ChatResponse response, List<string> given)
    {
        given.Add($"{response.FinishReason} {response.RawFinishReason} {response.Model} {response.RequestId} {response.Usage}");
        given.Add($"{response.Error}");
        given.Add(response.Raw?.GetRawText() ?? "");
        given.Add(response.Message?.Native?.Json.GetRawText() ?? "");
        given.AddRange(response.Message?.Parts.Select(part => part.ToString()) ?? []);
    }

    // Looks for the end mark in the events themselves, whatever the client made of them.
    private static async Task<bool> HasEndAsync(Provider provider, byte[] body, CancellationToken cancellation)
    {
        ChatStreamFormat format = provider == Provider.Ollama ? ChatStreamFormat.JsonLines : ChatStreamFormat.ServerSentEvents;
        await foreach (string data in ChatStreamReader.ReadAsync(new MemoryStream(body), format, MaxInputBytes, cancellation))
        {
            using JsonDocument item = JsonDocument.Parse(data);
            if (IsEnd(provider, item.RootElement))
                return true;
        }

        return false;
    }

    private static bool IsEnd(Provider provider, JsonElement item) =>
        provider switch
        {
            Provider.Anthropic => JsonText.String(item, "type") == "message_stop",
            Provider.OpenAi => JsonText.String(item, "type") is "response.completed" or "response.incomplete",
            Provider.OpenAiCompatible => JsonText.Member(item, "choices", JsonValueKind.Array) is { } choices
                && choices.EnumerateArray().Any(choice => JsonText.String(choice, "finish_reason") is { Length: > 0 }),
            Provider.Gemini => JsonText.String(item, "event_type") == "interaction.completed",
            _ => JsonText.Member(item, "done", JsonValueKind.True) is not null,
        };

    private static IChatClient Client(Provider provider, HttpMessageHandler handler) =>
        provider switch
        {
            Provider.Anthropic => new AnthropicClient(With(new AnthropicOptions()), null, handler),
            Provider.OpenAi => new OpenAiClient(With(new OpenAiOptions()), null, handler),
            Provider.OpenAiCompatible => new OpenAiCompatibleClient(
                With(new OpenAiCompatibleOptions { Server = Server() }),
                null,
                handler
            ),
            Provider.Gemini => new GeminiClient(With(new GeminiOptions()), null, handler),
            _ => new OllamaClient(With(new OllamaOptions()), null, handler),
        };

    // Asks for every member that any of the known servers wants back.
    private static CompatibleServer Server() =>
        new()
        {
            Name = "fuzz",
            BaseUrl = new Uri("http://fuzz.test/v1"),
            ReplayedFields = ["reasoning", "reasoning_content", "reasoning_details"],
        };

    private static TOptions With<TOptions>(TOptions options)
        where TOptions : LlmClientOptions
    {
        options.ApiKey = Key;
        options.Model = Model;
        options.Retry.MaxRetries = 0;
        return options;
    }

    private sealed class Handler(byte[] body, int chunk, Answer answer, Provider provider) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string type =
                answer != Answer.Stream ? "application/json"
                : provider == Provider.Ollama ? "application/x-ndjson"
                : "text/event-stream";
            var content = new StreamContent(new SplitReadStream(new MemoryStream(body), chunk));
            content.Headers.TryAddWithoutValidation("Content-Type", type);
            HttpStatusCode status = answer == Answer.Error ? HttpStatusCode.BadRequest : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(status) { Content = content, RequestMessage = request });
        }
    }
}
