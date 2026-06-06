using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gai;

public sealed record GaiAnimation(
    byte[] RawBytes,
    GaiHeader Header,
    IReadOnlyList<GaiFrame> Frames,
    IReadOnlyList<GaiWaitEntry> WaitTable
);
