using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Http;
using Darkraise.Logging;

namespace Darkraise.Tests.Llm.Http;

internal sealed class TestOptions : LlmClientOptions
{
    public TestOptions()
    {
        ApiKey = Key;
        Model = "test-model";
    }

    public const string Key = "sk-test/9f+7Qx==";
}

// The smallest provider there can be, to test what all of them share. Its whole answer is {"text":"Hello","end":true}; a stream gives
// {"text":"Hel"}, {"text":"lo"} and {"end":true}.
internal sealed class TestCodec(ErrorReader errors) : IChatCodec
{
    public string Format => "test";

    public ChatStreamFormat StreamFormat { get; init; }

    public bool Streams { get; init; } = true;

    public bool SendsAfterEnd { get; init; } = true;

    public bool CanStream(ChatRequest request) => Streams;

    public WriteResult Write(ChatRequest request, string model, bool stream)
    {
        if (request.Options?.StopSequences.Count > 0)
            return WriteResult.Unsupported("The test provider has no stop sequences.");
        return new WriteResult(
            "chat",
            new JsonObject
            {
                ["model"] = model,
                ["prompt"] = request.Messages[^1].Text,
                ["stream"] = stream,
            },
            request.Options?.Seed is null ? [] : ["The test provider has no seed."],
            null
        );
    }

    public ChatResponse Read(JsonElement response)
    {
        if (JsonText.String(response, "text") is not { } text)
            return new ChatResponse { Error = new LlmError(LlmErrorKind.InvalidResponse, "There is no text.") };
        return new ChatResponse
        {
            Message = ChatMessage.Assistant(text),
            FinishReason = ChatFinishReason.Stop,
            Usage = new TokenUsage { InputTokens = 3, OutputTokens = text.Length },
        };
    }

    public IStreamAssembler CreateAssembler() => new Assembler(errors);

    private sealed class Assembler(ErrorReader errors) : IStreamAssembler
    {
        private readonly List<string> _texts = [];

        public bool IsComplete { get; private set; }

        public LlmError? Error { get; private set; }

        public void Add(string data, List<ChatUpdate> updates)
        {
            var item = JsonText.Parse(data);
            if (ErrorReader.HasError(item))
                Error = errors.Read(item);
            if (JsonText.String(item, "text") is { } text)
            {
                _texts.Add(text);
                updates.Add(new ChatUpdate { Text = text });
            }
            IsComplete |= JsonText.Member(item, "end", JsonValueKind.True) is not null;
        }

        public JsonElement Finish() =>
            _texts.Count == 0 && !IsComplete
                ? default
                : JsonBody.ToElement(new JsonObject { ["text"] = string.Concat(_texts), ["end"] = IsComplete });
    }
}

internal sealed class TestClient : IDisposable
{
    public static readonly LlmProvider Provider = new("test", new Uri("https://api.test/v1"))
    {
        Client = typeof(TestClient),
        NeedsKey = true,
        Headers = new Dictionary<string, string> { ["test-version"] = "2026-10-21", ["test-place"] = "here" },
    };

    public TestClient(HttpMessageHandler handler, Action<TestOptions>? configure = null, LlmProvider? provider = null)
    {
        var options = new TestOptions();
        configure?.Invoke(options);
        Transport = new LlmTransport(provider ?? Provider, options, (handler as ScriptedProvider)?.Clock, handler);
        Chat = new ChatPipeline(new TestCodec(Transport.Errors), Transport, options.Model);
    }

    public LlmTransport Transport { get; }

    public ChatPipeline Chat { get; }

    public static ChatRequest Request(ChatOptions? options = null) =>
        new() { Messages = [ChatMessage.User("Hello?")], Options = options };

    public ChatPipeline With(
        ChatStreamFormat format = ChatStreamFormat.ServerSentEvents,
        bool streams = true,
        bool sendsAfterEnd = true
    ) =>
        new(
            new TestCodec(Transport.Errors)
            {
                StreamFormat = format,
                Streams = streams,
                SendsAfterEnd = sendsAfterEnd,
            },
            Transport,
            "test-model"
        );

    public void Dispose() => Transport.Dispose();
}

internal sealed class RecordingLogger(LogLevel minimum = LogLevel.Debug) : ISimpleLogger
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines => _lines;

    public string CategoryName { get; init; } = "test";

    public bool IsEnabled(LogLevel level) => level >= minimum;

    public void Log(LogLevel level, string message, Exception? exception = null) => _lines.Add($"{level}: {message}{exception}");

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => _lines.Add(logEvent.RenderedMessage);
}
