namespace Darkraise.Inference;

/// <summary>What the files of a model say. (<c>Darkraise.Llm.ModelInfo</c> is an entry of a provider's list.)</summary>
/// <param name="Name">The model's own name, or that of its file or folder.</param>
/// <param name="Architecture">The kind of network, such as <c>marian</c>.</param>
/// <param name="Parameters">The number of weights.</param>
/// <param name="LayerCount">The layers, an encoder's and a decoder's together.</param>
/// <param name="ContextLength">The most tokens that a text may have.</param>
/// <param name="WeightTypes">The number formats of the weights, such as <c>I8Row, F32</c>.</param>
/// <param name="HasChatTemplate">Whether the model says how a conversation is written.</param>
public sealed record LocalModelInfo(
    string Name,
    string Architecture,
    long Parameters,
    int LayerCount,
    int ContextLength,
    string WeightTypes,
    bool HasChatTemplate
)
{
    /// <summary>
    /// Whether a translator's model was trained to keep markers in a text. Without them a text is cut at its tags and values, and
    /// the pieces are translated alone, which gives worse sentences.
    /// </summary>
    public bool KnowsMarkers { get; init; }
}

/// <summary>How far the loading of a model is.</summary>
/// <param name="LoadedBytes">The bytes of weights that are ready.</param>
/// <param name="TotalBytes">The bytes of all weights.</param>
public readonly record struct ModelLoadProgress(long LoadedBytes, long TotalBytes);
