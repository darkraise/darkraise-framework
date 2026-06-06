namespace Darkraise.Games.SpaceRanger.Res.Formats.Gai;

public sealed record GaiFrame(int Seek, int Size, bool IsZl01Compressed)
{
    /// <summary>
    /// When non-null, the writer emits these bytes instead of slicing from RawBytes. Set by
    /// mutation helpers when a frame was added or replaced.
    /// </summary>
    public byte[]? NewBytes { get; init; }
}
