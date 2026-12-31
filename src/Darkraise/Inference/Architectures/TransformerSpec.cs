using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Architectures;

/// <summary>
/// The network of a model with an encoder and a decoder, whose layers normalize what they give after adding what they got.
/// </summary>
internal sealed record TransformerSpec
{
    /// <summary>The name of the family.</summary>
    internal required string Architecture { get; init; }

    /// <summary>The columns of a row between two layers.</summary>
    internal required int Width { get; init; }

    internal required StackSpec Encoder { get; init; }

    internal required StackSpec Decoder { get; init; }

    internal required Activation Activation { get; init; }

    /// <summary>What a layer norm adds to the variance.</summary>
    internal required float Epsilon { get; init; }

    /// <summary>The rows of the token table, which may be more than the vocabulary has tokens.</summary>
    internal required int TokenRows { get; init; }

    /// <summary>What the rows of the token table are multiplied with.</summary>
    internal required float EmbeddingScale { get; init; }

    /// <summary>The rows of the position table, which are the most tokens of a text on either side.</summary>
    internal required int Positions { get; init; }
}

/// <summary>Equal layers, one after the other.</summary>
/// <param name="Layers">How many there are.</param>
/// <param name="Heads">The heads of each attention.</param>
/// <param name="FeedForward">The columns between the two products after the attention.</param>
internal sealed record StackSpec(int Layers, int Heads, int FeedForward);
