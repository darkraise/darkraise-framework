using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

public sealed record HaiAnimation(byte[] RawBytes, HaiHeader Header, IReadOnlyList<HaiFrame> Frames);
