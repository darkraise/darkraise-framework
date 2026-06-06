using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Aft;

public sealed record AftFont(byte[] RawBytes, AftHeader Header, IReadOnlyList<AftRecord> Records);
