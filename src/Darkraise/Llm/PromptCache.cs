namespace Darkraise.Llm;

/// <summary>How long a provider keeps the start of a prompt.</summary>
public enum PromptCache
{
    /// <summary>What the provider does by itself. Anthropic keeps nothing then; the others cache on their own.</summary>
    ProviderDefault,

    /// <summary>The provider's short time, minutes.</summary>
    Brief,

    /// <summary>The provider's long time, an hour or more. Writing to the cache can cost more then.</summary>
    Extended,
}
