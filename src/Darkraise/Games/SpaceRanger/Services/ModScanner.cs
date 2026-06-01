using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Scans directories for Space Rangers mods.
/// </summary>
public class ModScanner : IModScanner
{
    /// <inheritdoc />
    public async Task<ActionResult<List<Mod>>> ScanModsAsync(
        string rootDirectory,
        bool scanModFiles = false,
        CancellationToken cancellationToken = default
    )
    {
        var moduleInfoFiles = Directory.GetFiles(rootDirectory, "ModuleInfo.txt", SearchOption.AllDirectories);
        if (moduleInfoFiles.Length == 0)
            return ActionResult.Success<List<Mod>>([]);

        var tasks = moduleInfoFiles.Select(async file =>
        {
            var modDirectory = Path.GetDirectoryName(file);
            if (string.IsNullOrEmpty(modDirectory))
                return null;
            var result = await PopulateModDetailsAsync(modDirectory, scanModFiles, cancellationToken);
            return result.Data;
        });

        var mods = new List<Mod>();
        foreach (var mod in await Task.WhenAll(tasks))
        {
            if (mod is not null)
                mods.Add(mod);
        }

        return ActionResult.Success(mods);
    }

    /// <inheritdoc />
    public Task<ActionResult<Mod>> PopulateModDetailsAsync(
        string modDirectory,
        bool scanModFiles = false,
        CancellationToken cancellationToken = default
    )
    {
        return Task.Run(
            () =>
            {
                var mod = ModLoader.FromFolder(modDirectory, scanModFiles);
                return ActionResult.Success(mod);
            },
            cancellationToken
        );
    }
}
