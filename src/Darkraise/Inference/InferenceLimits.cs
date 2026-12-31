namespace Darkraise.Inference;

/// <summary>
/// The sizes that a model's files may declare. A file over one of them is refused with
/// <see cref="InferenceLimitExceededException"/> before anything is allocated for it.
/// </summary>
public sealed record InferenceLimits
{
    /// <summary>The limits that a model is loaded with when it is given none.</summary>
    public static InferenceLimits Default { get; } = new();

    /// <summary>The largest file, in bytes.</summary>
    public long MaxFileBytes { get; init; } = 68_719_476_736;

    /// <summary>The largest header of a file with weights, in bytes.</summary>
    public long MaxHeaderBytes { get; init; } = 268_435_456;

    /// <summary>The most weights of one model.</summary>
    public int MaxTensors { get; init; } = 65_536;

    /// <summary>The most entries of a file's metadata.</summary>
    public int MaxMetadataItems { get; init; } = 65_536;

    /// <summary>The longest text of a file, in bytes.</summary>
    public long MaxStringBytes { get; init; } = 67_108_864;

    /// <summary>The most tokens of a vocabulary.</summary>
    public int MaxVocabulary { get; init; } = 2_097_152;

    /// <summary>The most merges of a tokenizer.</summary>
    public int MaxMerges { get; init; } = 4_194_304;

    /// <summary>The largest configuration file, in bytes.</summary>
    public long MaxConfigBytes { get; init; } = 16_777_216;

    /// <summary>The most layers of one stack.</summary>
    public int MaxLayers { get; init; } = 512;

    /// <summary>The most columns of a layer.</summary>
    public int MaxWidth { get; init; } = 65_536;

    /// <summary>The longest chat template, in bytes.</summary>
    public long MaxTemplateBytes { get; init; } = 1_048_576;

    /// <summary>The most n-grams of a model that counts them, over every order.</summary>
    public long MaxNgrams { get; init; } = 1_000_000_000;
}
