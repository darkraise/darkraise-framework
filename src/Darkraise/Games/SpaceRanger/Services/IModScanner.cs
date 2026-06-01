using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Scans directories for Space Rangers mods.
/// </summary>
public interface IModScanner
{
    /// <summary>
    /// Scans a directory for Space Rangers mods.
    /// </summary>
    Task<ActionResult<List<Mod>>> ScanModsAsync(
        string rootDirectory,
        bool scanModFiles = false,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Loads mod details from a directory.
    /// </summary>
    Task<ActionResult<Mod>> PopulateModDetailsAsync(
        string modDirectory,
        bool scanModFiles = false,
        CancellationToken cancellationToken = default
    );
}
