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
        // Run the directory walk on the thread pool: for a large install it is a slow
        // synchronous call, and callers that block on the result (sync-over-async, e.g. a
        // UI-thread scan) must not execute it on their own thread. ConfigureAwait(false)
        // keeps every continuation off the caller's SynchronizationContext.
        var moduleInfoFiles = await Task.Run(
                () => Directory.GetFiles(rootDirectory, "ModuleInfo.txt", SearchOption.AllDirectories),
                cancellationToken
            )
            .ConfigureAwait(false);

        if (moduleInfoFiles.Length == 0)
            return ActionResult.Success<List<Mod>>([]);

        // Bound the fan-out: a folder with hundreds of mods would otherwise queue one
        // pool work item per mod at once, which can starve the pool when a caller is
        // simultaneously blocking a pool thread on this scan.
        var mods = new List<Mod>(moduleInfoFiles.Length);
        var gate = new object();
        await Parallel
            .ForEachAsync(
                moduleInfoFiles,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount,
                    CancellationToken = cancellationToken,
                },
                async (file, ct) =>
                {
                    var modDirectory = Path.GetDirectoryName(file);
                    if (string.IsNullOrEmpty(modDirectory))
                        return;
                    var result = await PopulateModDetailsAsync(modDirectory, scanModFiles, ct).ConfigureAwait(false);
                    if (result.Data is not null)
                    {
                        lock (gate)
                            mods.Add(result.Data);
                    }
                }
            )
            .ConfigureAwait(false);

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
