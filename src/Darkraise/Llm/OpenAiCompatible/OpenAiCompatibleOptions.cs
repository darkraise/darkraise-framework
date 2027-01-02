using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>Settings of an <see cref="OpenAiCompatibleClient"/>.</summary>
public sealed class OpenAiCompatibleOptions : LlmClientOptions
{
    /// <summary>The server. <see cref="LlmClientOptions.BaseUrl"/> replaces its address when it is set.</summary>
    public CompatibleServer Server { get; set; } = CompatibleServer.OpenAi;
}
