using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.ServiceModels;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Compares Space Rangers mods and files.
/// </summary>
public interface IModComparator
{
    /// <summary>
    /// Scans for collectible mod differences between two directories.
    /// </summary>
    Task<List<ModDiff>> ScanCollectibleModsAsync(
        CollectModsOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Compares two mods and returns their differences.
    /// </summary>
    Task<ModDiff?> CompareModsAsync(
        Mod newMod,
        Mod oldMod,
        ModFileType[] acceptableFileTypes,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Compares two ModuleInfo instances.
    /// </summary>
    FileDiff? CompareModuleInfo(ModuleInfo newModuleInfo, ModuleInfo oldModuleInfo, bool compareRusOnly = true);

    /// <summary>
    /// Compares two DAT files.
    /// </summary>
    Task<FileDiff?> CompareDatFileAsync(
        ModFile newFile,
        ModFile oldFile,
        ModFileType fileType,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Compares two DatFile objects.
    /// </summary>
    Task<List<ItemDiff>?> CompareDatFileAsync(
        DatFile newFile,
        DatFile oldFile,
        bool getChangeDetails = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Compares files by length.
    /// </summary>
    Task<FileDiff?> CompareFileLengthAsync(
        ModFile newFile,
        ModFile oldFile,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Compares binary files using streaming comparison.
    /// </summary>
    Task<FileDiff?> CompareBinaryFilesAsync(
        ModFile newFile,
        ModFile oldFile,
        CancellationToken cancellationToken = default);
}
