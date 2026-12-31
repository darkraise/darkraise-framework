using System.Text.Json;

namespace Darkraise.Llm;

/// <summary>Content in a provider's own JSON.</summary>
/// <param name="Format">Which provider and message form it belongs to, such as <c>anthropic</c> or <c>openai-chat:deepseek</c>.</param>
/// <param name="Json">The JSON, as it was received.</param>
public sealed record ProviderContent(string Format, JsonElement Json);
