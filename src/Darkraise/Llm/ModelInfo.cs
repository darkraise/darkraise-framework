using System.Text.Json;

namespace Darkraise.Llm;

/// <summary>A model a provider offers.</summary>
/// <param name="Id">The id that <see cref="ChatOptions.Model"/> takes.</param>
/// <param name="Raw">The provider's own entry, with all it says about the model.</param>
public sealed record ModelInfo(string Id, JsonElement Raw)
{
    /// <summary>The name for people, or null.</summary>
    public string? DisplayName { get; init; }

    /// <summary>The most tokens of a prompt, or null when the provider does not say.</summary>
    public long? ContextLength { get; init; }

    /// <summary>The most tokens of an answer, or null when the provider does not say.</summary>
    public long? MaxOutputTokens { get; init; }
}
