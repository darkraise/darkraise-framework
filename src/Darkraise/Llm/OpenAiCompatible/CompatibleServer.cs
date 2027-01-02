using System.Text.Json.Nodes;

namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>How a server speaks the Chat Completions dialect. Change one with <c>with</c> for a server that differs.</summary>
public sealed record CompatibleServer
{
    /// <summary>The short name, for logs and to know the server's own messages again.</summary>
    public required string Name { get; init; }

    /// <summary>The address up to the version.</summary>
    /// <exception cref="ArgumentException">It is no absolute http or https address, or has a query or a fragment.</exception>
    public required Uri BaseUrl
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!value.IsAbsoluteUri || (value.Scheme != Uri.UriSchemeHttp && value.Scheme != Uri.UriSchemeHttps))
                throw new ArgumentException($"{nameof(BaseUrl)} is no absolute http or https address.", nameof(value));
            if (value.Query.Length > 0 || value.Fragment.Length > 0)
                throw new ArgumentException($"{nameof(BaseUrl)} has a query or a fragment.", nameof(value));
            field = value;
        }
    }

    /// <summary>The member that limits the output.</summary>
    public string MaxTokensField { get; init; } = "max_tokens";

    /// <summary>How the server is held to a JSON Schema.</summary>
    public StructuredOutputSupport StructuredOutput { get; init; } = StructuredOutputSupport.JsonSchema;

    /// <summary>
    /// Whether the server is asked with <c>strict</c> to hold an answer to its schema. Set it to false for a model that takes a schema
    /// only as a hint; the answer is checked against it either way.
    /// </summary>
    public bool StrictSchemas { get; init; } = true;

    /// <summary>Whether a request with a schema may be streamed.</summary>
    public bool StreamsStructuredOutput { get; init; } = true;

    /// <summary>Whether usage in a stream has to be asked for with <c>stream_options</c>.</summary>
    public bool AsksForStreamUsage { get; init; } = true;

    /// <summary>Members of the model's message that have to be sent back, beside its content and tool calls.</summary>
    public IReadOnlyList<string> ReplayedFields { get; init; } = [];

    /// <summary>
    /// The member with the reasoning that every message of the model has to have in a request with tools, also one that had none; or
    /// null.
    /// </summary>
    public string? RequiredReasoningField { get; init; }

    /// <summary>
    /// How many ASCII letters and digits the id of a tool call has to have, for a server that takes no other form; or null. An id that
    /// came from the server itself is sent back as it is.
    /// </summary>
    public int? ToolCallIdLength { get; init; }

    /// <summary>The reasoning levels the server knows; empty for all.</summary>
    public IReadOnlyList<ReasoningEffort> ReasoningEfforts { get; init; } = [];

    /// <summary>What turns reasoning off, in place of <c>"reasoning_effort":"none"</c>; or null.</summary>
    public JsonObject? ReasoningOffBody { get; init; }

    /// <summary>What a request with a schema also needs, or null.</summary>
    public JsonObject? StructuredOutputBody { get; init; }

    /// <summary>The name of <see cref="ChatOptions.Seed"/>; null where the server has none.</summary>
    public string? SeedField { get; init; } = "seed";

    /// <summary>The name of <see cref="ChatOptions.TopK"/>; null where the server has none.</summary>
    public string? TopKField { get; init; }

    /// <summary>The name of <see cref="ChatOptions.MinP"/>; null where the server has none.</summary>
    public string? MinPField { get; init; }

    /// <summary>The name of <see cref="ChatOptions.RepetitionPenalty"/>; null where the server has none.</summary>
    public string? RepetitionPenaltyField { get; init; }

    /// <summary>The name of <see cref="EmbeddingOptions.Dimensions"/>.</summary>
    public string DimensionsField { get; init; } = "dimensions";

    /// <summary>Whether a tool may ask with <c>strict</c> to be held to its schema.</summary>
    public bool StrictTools { get; init; } = true;

    /// <summary>OpenAI's own Chat Completions API, for older models; <c>OpenAiClient</c> is the full one.</summary>
    /// <remarks>
    /// Newer models, <c>gpt-5.4-nano</c> among them, refuse tools together with a reasoning level here. <c>OpenAiClient</c> takes both.
    /// </remarks>
    public static CompatibleServer OpenAi { get; } =
        new()
        {
            Name = "openai",
            BaseUrl = new Uri("https://api.openai.com/v1"),
            MaxTokensField = "max_completion_tokens",
        };

    /// <summary>OpenRouter.</summary>
    public static CompatibleServer OpenRouter { get; } =
        new()
        {
            Name = "openrouter",
            BaseUrl = new Uri("https://openrouter.ai/api/v1"),
            // Without it a request can go to a provider that ignores the schema.
            StructuredOutputBody = new JsonObject { ["provider"] = new JsonObject { ["require_parameters"] = true } },
            AsksForStreamUsage = false,
            ReplayedFields = ["reasoning_details"],
            TopKField = "top_k",
            MinPField = "min_p",
            RepetitionPenaltyField = "repetition_penalty",
        };

    /// <summary>DeepSeek.</summary>
    public static CompatibleServer DeepSeek { get; } =
        new()
        {
            Name = "deepseek",
            BaseUrl = new Uri("https://api.deepseek.com"),
            StructuredOutput = StructuredOutputSupport.JsonObject,
            AsksForStreamUsage = false,
            ReplayedFields = ["reasoning_content"],
            RequiredReasoningField = "reasoning_content",
            ReasoningEfforts = [ReasoningEffort.None, ReasoningEffort.Low, ReasoningEffort.High, ReasoningEffort.Maximum],
            SeedField = null,
            // Only its beta address knows the member.
            StrictTools = false,
        };

    /// <summary>Groq.</summary>
    /// <remarks>
    /// Only some of its models are held to a schema, such as <c>openai/gpt-oss-20b</c> and <c>openai/gpt-oss-120b</c>. One that takes a
    /// schema as a hint needs <see cref="StrictSchemas"/> set to false, and any other one <see cref="StructuredOutput"/> set to
    /// <see cref="StructuredOutputSupport.JsonObject"/>.
    /// </remarks>
    public static CompatibleServer Groq { get; } =
        new()
        {
            Name = "groq",
            BaseUrl = new Uri("https://api.groq.com/openai/v1"),
            MaxTokensField = "max_completion_tokens",
            StreamsStructuredOutput = false,
            AsksForStreamUsage = false,
        };

    /// <summary>Mistral.</summary>
    public static CompatibleServer Mistral { get; } =
        new()
        {
            Name = "mistral",
            BaseUrl = new Uri("https://api.mistral.ai/v1"),
            AsksForStreamUsage = false,
            // What its models up to version 11 of the tokenizer take; the later ones take any id.
            ToolCallIdLength = 9,
            SeedField = "random_seed",
            DimensionsField = "output_dimension",
        };

    /// <summary>vLLM on this machine.</summary>
    public static CompatibleServer Vllm { get; } =
        new()
        {
            Name = "vllm",
            BaseUrl = new Uri("http://localhost:8000/v1"),
            MaxTokensField = "max_completion_tokens",
            ReplayedFields = ["reasoning"],
            ReasoningOffBody = new JsonObject { ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false } },
            TopKField = "top_k",
            MinPField = "min_p",
            RepetitionPenaltyField = "repetition_penalty",
        };

    /// <summary>LM Studio on this machine.</summary>
    public static CompatibleServer LmStudio { get; } =
        new()
        {
            Name = "lmstudio",
            BaseUrl = new Uri("http://localhost:1234/v1"),
            TopKField = "top_k",
            RepetitionPenaltyField = "repeat_penalty",
        };

    /// <summary>The server of llama.cpp on this machine.</summary>
    public static CompatibleServer LlamaCpp { get; } =
        new()
        {
            Name = "llamacpp",
            BaseUrl = new Uri("http://localhost:9931/v1"),
            ReplayedFields = ["reasoning_content"],
            TopKField = "top_k",
            MinPField = "min_p",
            RepetitionPenaltyField = "repeat_penalty",
        };

    /// <summary>Any other server, with the most common habits. Its name is the host with the port.</summary>
    /// <param name="baseUrl">The address up to the version, such as <c>http://localhost:11434/v1</c>.</param>
    /// <exception cref="ArgumentException">It is no absolute http or https address, or has a query or a fragment.</exception>
    public static CompatibleServer At(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var address)
            ? new CompatibleServer { BaseUrl = address, Name = address.Authority }
            : throw new ArgumentException("The address of the server is not absolute.", nameof(baseUrl));
}
