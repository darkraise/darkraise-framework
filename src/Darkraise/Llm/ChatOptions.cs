using System.Text.Json.Nodes;

namespace Darkraise.Llm;

/// <summary>How a model is to answer. What is null is not sent, so the provider's default holds.</summary>
public sealed record ChatOptions
{
    /// <summary>The model, in place of the client's.</summary>
    public string? Model { get; init; }

    /// <summary>The instructions that stand before the conversation.</summary>
    public string? System { get; init; }

    /// <summary>The most tokens to generate, reasoning included.</summary>
    public int? MaxOutputTokens { get; init; }

    /// <summary>The randomness of the choice of tokens. Many hosted models refuse or ignore it.</summary>
    public double? Temperature { get; init; }

    /// <summary>Keeps the likeliest tokens that together reach this probability.</summary>
    public double? TopP { get; init; }

    /// <summary>Keeps this many of the likeliest tokens.</summary>
    public int? TopK { get; init; }

    /// <summary>Drops tokens whose probability is below this share of the likeliest one's.</summary>
    public double? MinP { get; init; }

    /// <summary>Makes tokens that were already used less likely; 1 changes nothing.</summary>
    public double? RepetitionPenalty { get; init; }

    /// <summary>Makes sampling repeatable where the provider can.</summary>
    public long? Seed { get; init; }

    /// <summary>Texts that end the answer.</summary>
    public IReadOnlyList<string> StopSequences { get; init; } = [];

    /// <summary>How much the model thinks before it answers.</summary>
    public ReasoningEffort? Reasoning { get; init; }

    /// <summary>Asks for a readable summary of the reasoning where the provider gives one only on request.</summary>
    public bool ShowReasoning { get; init; }

    /// <summary>The tools the model may call. <see cref="ChatSession"/> runs them; a client only reports the calls.</summary>
    public IReadOnlyList<ChatTool> Tools { get; init; } = [];

    /// <summary>Whether the model has to call a tool; null leaves it to the model.</summary>
    public ChatToolChoice? ToolChoice { get; init; }

    /// <summary>Whether one answer may hold several tool calls.</summary>
    public bool? ParallelToolCalls { get; init; }

    /// <summary>The JSON the answer has to be. <c>CompleteAsync&lt;T&gt;</c> sets it from a type.</summary>
    public ChatOutputFormat? OutputFormat { get; init; }

    /// <summary>Keeps the unchanged start of the prompt at the provider, which makes repeated calls cheaper.</summary>
    public PromptCache PromptCache { get; init; }

    /// <summary>
    /// Members merged into the JSON body as the last step: objects are merged, anything else replaces, and null removes a member.
    /// The way to every option that has no property here. Its names are those of the provider that receives the request.
    /// </summary>
    public JsonObject? ExtraBody { get; init; }

    /// <summary>A copy that no later change of the lists, the schema or the extra members reaches.</summary>
    internal ChatOptions Copy() =>
        this with
        {
            Tools = [.. Tools],
            StopSequences = [.. StopSequences],
            ExtraBody = (JsonObject?)ExtraBody?.DeepClone(),
            OutputFormat = OutputFormat is { } format ? format with { Schema = (JsonObject)format.Schema.DeepClone() } : null,
        };

    /// <summary>Whether the request says how tools are chosen. Providers refuse that in a request that has none.</summary>
    internal bool HasTools => Tools.Count > 0 || ExtraBody?["tools"] is not null;
}
