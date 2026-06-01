using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.ServiceModels;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Exports and collects Space Rangers mods.
/// </summary>
public interface IModExporter
{
    /// <summary>
    /// Collects mods based on diff results.
    /// </summary>
    Task<ActionResult> CollectModsAsync(
        List<ModDiff> mods,
        CollectModsOptions options,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Exports mods from source to destination directory.
    /// </summary>
    Task ExportAsync(
        string sourceDirectory,
        string destinationDirectory,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Exports a list of mods to a destination directory.
    /// </summary>
    Task ExportAsync(
        string destinationDirectory,
        List<Mod> mods,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Exports a single mod to a destination directory.
    /// </summary>
    Task ExportAsync(
        string destinationDirectory,
        Mod mod,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default
    );
}
