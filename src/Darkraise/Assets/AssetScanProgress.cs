namespace Darkraise.Assets;

/// <summary>How far a scan of a catalogue's root has come.</summary>
/// <param name="FilesFound">The files listed so far.</param>
/// <param name="FilesRead">The new or changed files classified so far.</param>
/// <param name="FilesToRead">
/// The files that are new or changed since the catalogue's last scan; 0 while the root is still being listed.
/// </param>
public readonly record struct AssetScanProgress(int FilesFound, int FilesRead, int FilesToRead);
