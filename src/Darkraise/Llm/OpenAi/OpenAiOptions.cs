using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAi;

/// <summary>Settings of an <see cref="OpenAiClient"/>.</summary>
public sealed class OpenAiOptions : LlmClientOptions
{
    /// <summary>The organization, for a key that reaches several; or null.</summary>
    public string? Organization { get; set; }

    /// <summary>The project, for a key that reaches several; or null.</summary>
    public string? Project { get; set; }
}
