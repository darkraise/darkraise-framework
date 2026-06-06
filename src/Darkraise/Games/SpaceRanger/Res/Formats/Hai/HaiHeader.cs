namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

public sealed record HaiHeader(
    int Width,
    int Height,
    int RowBytes,
    int Count,
    int FrameSize,
    uint Reserved1,
    uint Reserved2,
    uint Reserved3,
    uint Reserved4,
    uint Reserved5,
    uint Reserved6,
    int PalSize
);
