using Darkraise.Llm.Http;

namespace Darkraise.Llm.Anthropic;

/// <summary>Settings of an <see cref="AnthropicClient"/>.</summary>
public sealed class AnthropicOptions : LlmClientOptions
{
    /// <summary>The API version. An older one also takes sampling options for some models.</summary>
    public string Version { get; set; } = "2026-10-21";

    /// <summary>The token limit of a request that sets none, because this API needs one; 32,000 by default.</summary>
    public int DefaultMaxOutputTokens { get; set; } = 32_000;
}
