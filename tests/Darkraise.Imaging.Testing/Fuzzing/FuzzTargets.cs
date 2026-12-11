namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>Every fuzz target, by id.</summary>
public static class FuzzTargets
{
    public static IReadOnlyList<FuzzTarget> All { get; } =
    [
        PngDecodeTarget.Target,
        JpegDecodeTarget.Target,
        GifDecodeTarget.Target,
        DdsDecodeTarget.Target,
        TiffIfdTarget.Target,
        RiffTarget.Target,
        IsoBmffTarget.Target,
        GltfReadTarget.Target,
        ObjReadTarget.Target,
        FbxReadTarget.Target,
        SvgReadTarget.Target,
        UnityMetaTarget.Target,
        AudioDecodeTarget.Wav,
        AudioDecodeTarget.Vorbis,
        PostgresMessagesTarget.Target,
        PostgresValuesTarget.Target,
        PostgresScramTarget.Target,
        PostgresConnectionStringTarget.Target,
        .. SelfTestTargets.All,
    ];

    /// <summary>The target with <paramref name="id"/>, or null when there is none.</summary>
    public static FuzzTarget? Find(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return All.FirstOrDefault(target => string.Equals(target.Id, id, StringComparison.Ordinal));
    }
}
