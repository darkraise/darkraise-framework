namespace Darkraise.Imaging.Codecs;

/// <summary>Collects codecs, each with a priority, into a <see cref="CodecRegistry"/>.</summary>
public sealed class CodecRegistryBuilder
{
    /// <summary>Creates a builder holding no codecs.</summary>
    public CodecRegistryBuilder() { }

    private readonly List<(IImageCodec Codec, int Priority)> _entries = [];

    /// <summary>The codecs added so far, in the order they were added.</summary>
    public IReadOnlyList<IImageCodec> Codecs => _entries.ConvertAll(entry => entry.Codec);

    /// <summary>Adds <paramref name="codec"/>. Among codecs for one format, a higher priority wins, then the earlier added.</summary>
    /// <param name="codec">The codec to add.</param>
    /// <param name="priority">Its priority; see <see cref="CodecPriority"/>.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">The codec's format id is not lower case, or its sniff length is outside 0-4096.</exception>
    public CodecRegistryBuilder Add(IImageCodec codec, int priority = CodecPriority.Default)
    {
        ArgumentNullException.ThrowIfNull(codec);
        string id = codec.Format.Id;
        if (string.IsNullOrEmpty(id) || !string.Equals(id, id.ToLowerInvariant(), StringComparison.Ordinal))
            throw new ArgumentException($"The format id '{id}' is not a non-empty lower-case id.", nameof(codec));
        if (codec.SniffLength is < 0 or > 4096)
            throw new ArgumentException($"The '{id}' codec's sniff length {codec.SniffLength} is outside 0-4096.", nameof(codec));
        _entries.Add((codec, priority));
        return this;
    }

    /// <summary>Builds an immutable registry of the codecs added so far.</summary>
    /// <returns>The registry.</returns>
    public CodecRegistry Build() => new([.. _entries]);
}
