namespace Darkraise.Llm;

/// <summary>The vectors of a call.</summary>
/// <param name="Vectors">One for each text, in the order of the texts.</param>
/// <param name="Usage">What was used, or null when the provider did not say.</param>
public sealed record EmbeddingBatch(IReadOnlyList<ReadOnlyMemory<float>> Vectors, TokenUsage? Usage);
