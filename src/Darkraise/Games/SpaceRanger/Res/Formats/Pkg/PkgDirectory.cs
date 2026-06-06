using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

/// <summary>
/// A parsed FileRecArray. OffsetInRawBytes is the byte position where the 12-byte header lives.
/// </summary>
public sealed record PkgDirectory(int OffsetInRawBytes, IReadOnlyList<PkgEntry> Entries);
