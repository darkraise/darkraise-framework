namespace Darkraise.Assets;

/// <summary>Which entries of a catalogue to list, and in what order. An entry must pass every filter that is set.</summary>
public sealed record AssetQuery
{
    /// <summary>The kinds to keep; every kind when empty.</summary>
    public IReadOnlyCollection<AssetKind> Kinds { get; init; } = [];

    /// <summary>The file extensions to keep, with or without their dot, compared without case; every file when empty.</summary>
    public IReadOnlyCollection<string> Extensions { get; init; } = [];

    /// <summary>
    /// The folder below the root whose files, at any depth, to keep, with <c>/</c> or <c>\</c> between its parts and
    /// compared without case; the whole root when null or empty.
    /// </summary>
    public string? Folder { get; init; }

    /// <summary>Text the file name must contain, compared without case; folder names are not searched.</summary>
    public string? NameContains { get; init; }

    /// <summary>The order of the result. Entries with equal keys are in name order.</summary>
    public AssetSort Sort { get; init; }

    /// <summary>Whether the result is in the reverse of the order <see cref="Sort"/> gives.</summary>
    public bool Descending { get; init; }
}
