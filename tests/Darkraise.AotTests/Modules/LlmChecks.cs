using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Llm.Gemini;
using Darkraise.Llm.Ollama;
using Darkraise.Llm.OpenAi;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Llm.Schemas;
using Darkraise.Tests.Llm.Anthropic;
using Darkraise.Tests.Llm.Gemini;
using Darkraise.Tests.Llm.Ollama;
using Darkraise.Tests.Llm.OpenAi;
using Darkraise.Tests.Llm.OpenAiCompatible;

namespace Darkraise.AotTests.Modules;

internal enum LlmSlipKind
{
    Spelling,
    Grammar,
}

// One description stands on the parameter of the constructor, the other on the property.
internal sealed record LlmSlip([Description("The wrong words")] string Wrong, string Right, LlmSlipKind Kind);

internal sealed record LlmReport([property: Description("The whole text, corrected")] string Text, List<LlmSlip>? Slips);

internal sealed record LlmPlace(string Location);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, UseStringEnumConverter = true)]
[JsonSerializable(typeof(LlmReport))]
[JsonSerializable(typeof(LlmPlace))]
internal sealed partial class LlmChecksContext : JsonSerializerContext;

internal static class LlmChecks
{
    private const string Key = "sk-check/4711+x==";
    private const string Model = "check-model";
    private const string EventStream = "text/event-stream";

    // An LlmReport as it stands inside a JSON string, in two pieces.
    private const string AnswerStart = """{\"text\":\"He goes.\",\"slips\":[{\"wrong\":\"go\",""";
    private const string AnswerEnd = """\"right\":\"goes\",\"kind\":\"Grammar\"}]}""";
    private const string Answer = AnswerStart + AnswerEnd;

    private const string ReportSchema = """
        {
          "type": "object",
          "properties": {
            "text": { "type": "string", "description": "The whole text, corrected" },
            "slips": {
              "anyOf": [
                {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "wrong": { "type": "string", "description": "The wrong words" },
                      "right": { "type": "string" },
                      "kind": { "type": "string", "enum": ["Spelling", "Grammar"] }
                    },
                    "required": ["wrong", "right", "kind"],
                    "additionalProperties": false
                  }
                },
                { "type": "null" }
              ]
            }
          },
          "required": ["text", "slips"],
          "additionalProperties": false
        }
        """;

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Llm/Schemas", "a schema keeps descriptions, an enum and a nullable list", Schema));
        checks.Add(new("Llm", "a session runs a typed tool", Session));
        checks.Add(new("Llm/Http", "a call is repeated, and an error hides the key", Transport));
        checks.Add(new("Llm/Anthropic", "a stream becomes a typed value", AnthropicStream));
        checks.Add(new("Llm/OpenAi", "a stream becomes a typed value", OpenAiStream));
        checks.Add(new("Llm/OpenAiCompatible", "a stream becomes a typed value", CompatibleStream));
        checks.Add(new("Llm/Gemini", "a stream becomes a typed value", GeminiStream));
        checks.Add(new("Llm/Ollama", "a stream becomes a typed value", OllamaStream));
    }

    private static void Schema(CheckContext context)
    {
        JsonObject schema = JsonSchemas.For(LlmChecksContext.Default.LlmReport);

        context.Require(JsonNode.DeepEquals(JsonNode.Parse(ReportSchema), schema), $"the schema is {schema.ToJsonString()}");
    }

    private static void Session(CheckContext context)
    {
        using var stub = new Stub().Add(AnthropicDocFixtures.A21, EventStream).Add(AnthropicDocFixtures.A20, EventStream);
        using var client = Anthropic(stub);
        string? place = null;
        var tool = ChatTool.Create("get_weather", "Gets the weather.", LlmChecksContext.Default.LlmPlace, (arguments, _) =>
            Task.FromResult($"15 degrees in {place = arguments.Location}")
        );
        var session = new ChatSession(client, new ChatSessionOptions { Chat = new ChatOptions { Tools = [tool] } });

        var response = session.SendAsync("What is the weather like in San Francisco?").GetAwaiter().GetResult();

        context.Require(response.IsSuccessful, $"the turn failed: {response.Error?.Message}");
        context.Require(place == "San Francisco, CA", $"the tool was asked for '{place}'");
        context.Require(response.Text == "Hello!", $"the turn ended with '{response.Text}'");
        context.Require(
            stub.Bodies.Count == 2 && stub.Bodies[1].Contains("15 degrees in San Francisco, CA", StringComparison.Ordinal),
            $"the result did not go back: {string.Join('\n', stub.Bodies)}"
        );
    }

    private static void Transport(CheckContext context)
    {
        var refusal = $$$"""{"error":{"message":"The key {{{Key}}} is wrong.","type":"authentication_error"}}""";
        using var stub = new Stub()
            .Add(OfficialFixtures.F_OR_1, "application/json", HttpStatusCode.TooManyRequests)
            .Add(OfficialFixtures.F_CHAT_S1, EventStream)
            .Add(refusal, "application/json", HttpStatusCode.Unauthorized);
        using var client = Compatible(stub);

        var repeated = client.CompleteAsync("Hello!").GetAwaiter().GetResult();
        var refused = client.CompleteAsync("Hello!").GetAwaiter().GetResult();

        context.Require(repeated.Text == "Hello", $"the answer is '{repeated.Text}', the error {repeated.Error}");
        context.Require(stub.Bodies.Count == 3, $"{stub.Bodies.Count} requests, expected 3");
        context.Require(refused.Error?.Kind == LlmErrorKind.Authentication, $"the error is {refused.Error}");
        context.Require(
            refused.Error?.Message == "The key [REDACTED] is wrong."
                && refused.Error.Body?.Contains(Key, StringComparison.Ordinal) == false,
            $"the error holds the key: {refused.Error}"
        );
    }

    private static void AnthropicStream(CheckContext context)
    {
        var stream = AnthropicDocFixtures
            .A20.Replace("\"text\": \"Hello\"", $"\"text\": \"{AnswerStart}\"", StringComparison.Ordinal)
            .Replace("\"text\": \"!\"", $"\"text\": \"{AnswerEnd}\"", StringComparison.Ordinal);
        ReadsAReport(context, Anthropic, stream);
    }

    private static void OpenAiStream(CheckContext context)
    {
        var stream = OpenAiSse.Of(
            OpenAiComposedFixtures.TextDelta(0, AnswerStart),
            OpenAiComposedFixtures.TextDelta(0, AnswerEnd),
            OpenAiComposedFixtures.Ended("completed", OpenAiComposedFixtures.Message(Answer))
        );
        ReadsAReport(
            context,
            stub => new OpenAiClient(new OpenAiOptions { ApiKey = Key, Model = Model }, clock: null, stub),
            stream
        );
    }

    private static void CompatibleStream(CheckContext context) =>
        ReadsAReport(
            context,
            Compatible,
            ConstructedFixtures.F_LCPP_S1.Replace("\"Hello\"", $"\"{Answer}\"", StringComparison.Ordinal)
        );

    private static void GeminiStream(CheckContext context) =>
        ReadsAReport(
            context,
            stub => new GeminiClient(new GeminiOptions { ApiKey = Key, Model = Model }, clock: null, stub),
            GeminiComposedFixtures.Saying(Answer)
        );

    private static void OllamaStream(CheckContext context) =>
        ReadsAReport(
            context,
            stub => new OllamaClient(new OllamaOptions { Model = Model }, clock: null, stub),
            OllamaConstructedFixtures.F_OLL_S3.Replace("\"There are 3.\"", $"\"{Answer}\"", StringComparison.Ordinal),
            "application/x-ndjson"
        );

    private static AnthropicClient Anthropic(Stub stub) =>
        new(new AnthropicOptions { ApiKey = Key, Model = Model }, clock: null, stub);

    private static OpenAiCompatibleClient Compatible(Stub stub)
    {
        var options = new OpenAiCompatibleOptions
        {
            ApiKey = Key,
            Model = Model,
            Server = CompatibleServer.LlamaCpp,
        };
        options.Retry.BaseDelay = TimeSpan.Zero;
        return new OpenAiCompatibleClient(options, clock: null, stub);
    }

    private static void ReadsAReport(
        CheckContext context,
        Func<Stub, IChatClient> create,
        string stream,
        string mediaType = EventStream
    )
    {
        using var stub = new Stub().Add(stream, mediaType);
        using var client = create(stub);

        var response = client.CompleteAsync("He go.", LlmChecksContext.Default.LlmReport).GetAwaiter().GetResult();

        context.Require(response.IsSuccessful, $"the call failed: {response.Error}");
        context.Require(
            response.Value is { Text: "He goes.", Slips: [{ Wrong: "go", Right: "goes", Kind: LlmSlipKind.Grammar }] },
            $"the value is {response.Value}"
        );
        context.Require(
            stub.Bodies is [var body] && body.Contains("The wrong words", StringComparison.Ordinal),
            $"the request has no description: {string.Join('\n', stub.Bodies)}"
        );
    }

    private sealed class Stub : HttpMessageHandler
    {
        private readonly Queue<(string Body, string MediaType, HttpStatusCode Status)> _answers = [];

        public List<string> Bodies { get; } = [];

        public Stub Add(string body, string mediaType, HttpStatusCode status = HttpStatusCode.OK)
        {
            _answers.Enqueue((body, mediaType, status));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var (body, mediaType, status) = _answers.Dequeue();
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            return new HttpResponseMessage(status) { Content = content };
        }
    }
}
