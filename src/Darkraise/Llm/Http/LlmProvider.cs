namespace Darkraise.Llm.Http;

/// <summary>What the transport has to know of a provider.</summary>
/// <param name="Name">The short name, for logs.</param>
/// <param name="BaseUrl">The address of the API with its version, for options that name none.</param>
internal sealed record LlmProvider(string Name, Uri BaseUrl)
{
    /// <summary>The public class of the client, which is the object that a call after its disposal names.</summary>
    internal required Type Client { get; init; }

    /// <summary>Whether a client without a key is a mistake.</summary>
    internal bool NeedsKey { get; init; }

    /// <summary>The header that takes the key as it is; null for <c>Authorization: Bearer</c>.</summary>
    internal string? KeyHeader { get; init; }

    /// <summary>What every request to the provider carries, such as the version of its API. The options' own headers win.</summary>
    internal IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
}
