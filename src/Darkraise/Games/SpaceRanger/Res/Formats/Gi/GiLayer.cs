namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

public sealed record GiLayer(int StartX, int StartY, int FinishX, int FinishY, byte[] Data)
{
    public int Width => FinishX - StartX;
    public int Height => FinishY - StartY;

    /// <summary>
    /// Original seek offset (from the start of GI data) at which the payload was stored.
    /// Populated by the reader and replayed by the writer for byte-exact round-trip.
    /// Set to 0 when constructing a fresh GiLayer; GiWriter then assigns a packed default.
    /// </summary>
    public int SeekOffset { get; init; }

    public uint Reserved1 { get; init; }
    public uint Reserved2 { get; init; }
}
