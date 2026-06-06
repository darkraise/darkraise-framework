namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

/// <summary>
/// A loaded PKG archive. RawBytes is the entire original file. Root is the parsed tree.
/// PkgWriter.Write(archive) emits RawBytes verbatim, achieving byte-identical round-trip
/// for unmodified archives.
/// </summary>
public sealed record PkgArchive(byte[] RawBytes, PkgDirectory Root);
