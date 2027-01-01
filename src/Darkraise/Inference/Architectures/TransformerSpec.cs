using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Architectures;

/// <summary>
/// The network of a model with an encoder, whose layers normalize what they give after adding what they got. Behind it there is a
/// decoder, or a head that says something about the texts.
/// </summary>
internal sealed record TransformerSpec
{
    /// <summary>The name of the family.</summary>
    internal required string Architecture { get; init; }

    /// <summary>The columns of a row between two layers.</summary>
    internal required int Width { get; init; }

    internal required StackSpec Encoder { get; init; }

    /// <summary>The decoder; null for a model that only reads.</summary>
    internal StackSpec? Decoder { get; init; }

    /// <summary>What a model without a decoder gives; null for one with a decoder.</summary>
    internal HeadSpec? Head { get; init; }

    internal required Activation Activation { get; init; }

    /// <summary>What a layer norm adds to the variance.</summary>
    internal required float Epsilon { get; init; }

    /// <summary>The rows of the token table, which may be more than the vocabulary has tokens.</summary>
    internal required int TokenRows { get; init; }

    /// <summary>What the rows of the token table are multiplied with.</summary>
    internal required float EmbeddingScale { get; init; }

    /// <summary>The most tokens of a text on either side, each of which has a row of the position table.</summary>
    internal required int Positions { get; init; }

    /// <summary>The row of the position table that belongs to the first token.</summary>
    internal int FirstPosition { get; init; }
}

/// <summary>Equal layers, one after the other.</summary>
/// <param name="Layers">How many there are.</param>
/// <param name="Heads">The heads of each attention.</param>
/// <param name="FeedForward">The columns between the two products after the attention.</param>
internal sealed record StackSpec(int Layers, int Heads, int FeedForward);

/// <summary>What the rows behind an encoder are turned into.</summary>
internal enum HeadKind
{
    /// <summary>One label for a text, from the row of its first token.</summary>
    Text,

    /// <summary>A label for each word.</summary>
    Words,

    /// <summary>An edit for each word, and whether it is wrong.</summary>
    Edits,
}

/// <summary>The part of a model that gives labels.</summary>
/// <param name="Kind">What the labels are for.</param>
/// <param name="Labels">The labels, one for each column of its logits.</param>
internal sealed record HeadSpec(HeadKind Kind, IReadOnlyList<string> Labels);
