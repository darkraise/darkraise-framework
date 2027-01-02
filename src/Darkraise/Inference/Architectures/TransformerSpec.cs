using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Architectures;

/// <summary>
/// The network of a model. One with an encoder has layers that normalize what they give after adding what they got, and behind
/// them a decoder, or a head that says something about the texts or makes vectors of them. A language model is a decoder alone,
/// whose layers normalize what they get.
/// </summary>
internal sealed record TransformerSpec
{
    /// <summary>The name of the family.</summary>
    internal required string Architecture { get; init; }

    /// <summary>The columns of a row between two layers.</summary>
    internal required int Width { get; init; }

    /// <summary>The encoder; null for a language model.</summary>
    internal StackSpec? Encoder { get; init; }

    /// <summary>The decoder; null for a model that only reads.</summary>
    internal StackSpec? Decoder { get; init; }

    /// <summary>How the decoder of a language model makes its queries, keys and values; null for every other model.</summary>
    internal LanguageSpec? Language { get; init; }

    /// <summary>What a model gives that writes no text; null for a translator and for a language model.</summary>
    internal HeadSpec? Head { get; init; }

    internal required Activation Activation { get; init; }

    /// <summary>What a norm adds to the variance, or to the mean of the squares.</summary>
    internal required float Epsilon { get; init; }

    /// <summary>The rows of the token table, which may be more than the vocabulary has tokens.</summary>
    internal required int TokenRows { get; init; }

    /// <summary>What the rows of the token table are multiplied with.</summary>
    internal required float EmbeddingScale { get; init; }

    /// <summary>
    /// The most tokens of a text on either side, each of which has a row of the position table; for a language model the most of a
    /// prompt and its answer together.
    /// </summary>
    internal required int Positions { get; init; }

    /// <summary>The row of the position table that belongs to the first token.</summary>
    internal int FirstPosition { get; init; }
}

/// <summary>Equal layers, one after the other.</summary>
/// <param name="Layers">How many there are.</param>
/// <param name="Heads">The heads of each attention.</param>
/// <param name="FeedForward">The columns between the two products after the attention.</param>
internal sealed record StackSpec(int Layers, int Heads, int FeedForward);

/// <summary>Where a language model normalizes the queries and the keys of each head.</summary>
internal enum HeadNorm
{
    None,
    BeforeRotation,
    AfterRotation,
}

/// <summary>What the decoder of a language model has beside its <see cref="StackSpec"/>.</summary>
/// <param name="KeyValueHeads">The heads of keys and values, which several heads of the queries can share.</param>
/// <param name="HeadWidth">The columns of a head. All heads together can have more or less than a row between two layers.</param>
/// <param name="HeadNorm">Where the queries and keys are normalized.</param>
/// <param name="HasBiases">Whether the products that make queries, keys and values add something.</param>
/// <param name="AttentionScale">What the products of queries and keys are multiplied with.</param>
/// <param name="Layers">The layers, as many as the <see cref="StackSpec"/> has.</param>
internal sealed record LanguageSpec(
    int KeyValueHeads,
    int HeadWidth,
    HeadNorm HeadNorm,
    bool HasBiases,
    float AttentionScale,
    IReadOnlyList<LayerSpec> Layers
)
{
    /// <summary>Whether what the attention and the feed-forward part give is normalized before it is added.</summary>
    internal bool NormsAfterParts { get; init; }

    /// <summary>Whether what the attention finds is multiplied with a gate that the token opens.</summary>
    internal bool HasGate { get; init; }

    /// <summary>Whether a token sees what follows it too. Such a model cannot continue a text.</summary>
    internal bool SeesBothSides { get; init; }

    /// <summary>What the recurrent layers are like; null without any.</summary>
    internal RecurrentSpec? Recurrent { get; init; }
}

/// <summary>What the recurrent layers of a language model have in common: a convolution and the gated delta rule.</summary>
/// <param name="KeyHeads">The heads of the queries and keys.</param>
/// <param name="ValueHeads">The heads of the values, a multiple of the others.</param>
/// <param name="HeadWidth">The columns of one head.</param>
/// <param name="Taps">The rows that the convolution looks at, a token's own included.</param>
/// <param name="Sharing">Which value heads have the same key head.</param>
internal sealed record RecurrentSpec(int KeyHeads, int ValueHeads, int HeadWidth, int Taps, HeadSharing Sharing)
{
    /// <summary>The columns of the keys, and as many of the queries.</summary>
    internal int KeyColumns => KeyHeads * HeadWidth;

    internal int ValueColumns => ValueHeads * HeadWidth;

    /// <summary>The columns of the convolution: queries, keys and values.</summary>
    internal int Channels => 2 * KeyColumns + ValueColumns;
}

/// <summary>What a layer of a language model looks back with.</summary>
internal enum LayerKind
{
    /// <summary>The keys and values of all tokens before.</summary>
    Attention,

    /// <summary>A state of a fixed size, which the tokens before have changed one after the other.</summary>
    Recurrent,
}

/// <summary>What a layer of a language model has for itself.</summary>
/// <param name="Frequencies">
/// How far each pair of columns of a head is turned from one position to the next; empty for a recurrent layer. Columns behind the
/// last pair are not turned.
/// </param>
/// <param name="Window">The most tokens that one sees, its own included; 0 for the whole text.</param>
internal sealed record LayerSpec(IReadOnlyList<float> Frequencies, int Window)
{
    internal LayerKind Kind { get; init; }
}

/// <summary>What the rows behind an encoder are turned into.</summary>
internal enum HeadKind
{
    /// <summary>One label for a text, from the row of its first token.</summary>
    Text,

    /// <summary>A label for each word.</summary>
    Words,

    /// <summary>An edit for each word, and whether it is wrong.</summary>
    Edits,

    /// <summary>A vector for a text.</summary>
    Vectors,
}

/// <summary>The part of a model that gives labels, or that makes vectors.</summary>
/// <param name="Kind">What it gives.</param>
/// <param name="Labels">The labels, one for each column of its logits; empty for vectors.</param>
internal sealed record HeadSpec(HeadKind Kind, IReadOnlyList<string> Labels)
{
    /// <summary>How a vector is made; null for labels.</summary>
    internal VectorSpec? Vectors { get; init; }
}

/// <summary>What the rows of a text become one vector by.</summary>
internal enum TextPooling
{
    /// <summary>The mean of all rows, with those of the tokens that frame the text.</summary>
    Mean,

    /// <summary>The row of the first token.</summary>
    First,

    /// <summary>The row of the last token.</summary>
    Last,
}

/// <summary>How the rows of a text become its vector, which is then divided by its length.</summary>
/// <param name="Pooling">What makes one row of them.</param>
/// <param name="Dense">The products behind it, in their order.</param>
internal sealed record VectorSpec(TextPooling Pooling, IReadOnlyList<DenseSpec> Dense);

/// <summary>A product behind the pooling.</summary>
/// <param name="Folder">The folder that holds its weights, below that of the model, or in a .gguf file their name.</param>
/// <param name="Inputs">The columns that it takes.</param>
/// <param name="Outputs">The columns that it gives.</param>
/// <param name="HasBias">Whether it adds something.</param>
internal sealed record DenseSpec(string Folder, int Inputs, int Outputs, bool HasBias);
