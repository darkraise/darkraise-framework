using Darkraise.Llm.Http;

namespace Darkraise.Llm.Ollama;

/// <summary>Settings of an <see cref="OllamaClient"/>. Without an address it is the server on this machine.</summary>
public sealed class OllamaOptions : LlmClientOptions
{
    /// <summary>The tokens the model sees at once, prompt and answer together; null for the server's default, which is often small.</summary>
    public int? ContextLength { get; set; }

    /// <summary>
    /// How long the model stays loaded after a call; null for the server's default,
    /// <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> for ever.
    /// </summary>
    public TimeSpan? KeepAlive { get; set; }
}
