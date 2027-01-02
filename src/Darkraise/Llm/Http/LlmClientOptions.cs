using System.Net;
using Darkraise.Logging;

namespace Darkraise.Llm.Http;

/// <summary>What all clients of providers and servers share. They are read when the client is constructed.</summary>
public abstract class LlmClientOptions
{
    /// <summary>The API key. It is sent to the host of <see cref="BaseUrl"/> alone and is in no log, error or exception.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>The model of a chat request that names none.</summary>
    public string Model { get; set; } = "";

    /// <summary>The model of an embedding request that names none.</summary>
    public string EmbeddingModel { get; set; } = "";

    /// <summary>The address of the API with its version, such as <c>https://api.openai.com/v1</c>; null for the provider's own.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>
    /// How long the provider may be silent, before the first byte or between two; ten minutes by default. It does not bound the
    /// whole answer.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>When a request is sent again.</summary>
    public LlmRetryOptions Retry { get; set; } = new();

    /// <summary>Headers for every request, such as <c>anthropic-beta</c>.</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The proxy; null for the system's.</summary>
    public IWebProxy? Proxy { get; set; }

    /// <summary>
    /// The most bytes of one response; 64 MiB by default. An answer takes many times its bytes of memory while it is read.
    /// </summary>
    public long MaxResponseBytes { get; set; } = 64 * 1024 * 1024;

    /// <summary>Gets a line for each request, retry and failure, without keys, prompts or answers; null for none.</summary>
    public ISimpleLogger? Logger { get; set; }
}
