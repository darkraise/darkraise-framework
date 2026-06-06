namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

/// <summary>
/// A single record in a PKG FileRecArray. Carries parsed fields for browsing plus the raw
/// FullName bytes (which may differ from UCase(Name) in hand-edited archives) so the writer
/// can re-emit byte-identical.
/// </summary>
public sealed record PkgEntry(string Name, string FullName, int SizeInArc, int Size, PkgEntryType Type, int Offset)
{
    /// <summary>
    /// Set for Type == Folder. Null otherwise. Populated by PkgReader after the recursive walk.
    /// </summary>
    public PkgDirectory? Subdirectory { get; init; }
}
