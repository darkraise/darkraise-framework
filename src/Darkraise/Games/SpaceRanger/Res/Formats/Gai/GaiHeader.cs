namespace Darkraise.Games.SpaceRanger.Res.Formats.Gai;

public sealed record GaiHeader(
    int Version,
    int StartX,
    int StartY,
    int FinishX,
    int FinishY,
    int FrameCount,
    int HaveBg,
    int WaitSeek,
    int WaitSize,
    uint Reserved1,
    uint Reserved2
);
