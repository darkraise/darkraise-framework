using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.ServiceModels;
using Darkraise.Helpers;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Exports and collects Space Rangers mods.
/// </summary>
public class ModExporter(IModScanner scanner, IDatFileService datFileService) : IModExporter
{
    /// <inheritdoc />
    public async Task<ActionResult> CollectModsAsync(
        List<ModDiff> mods,
        CollectModsOptions options,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        return await Task.Run(
            () =>
            {
                try
                {
                    ModFileType[] fileTypes = [.. options.FileTypes];
                    var destRusLangFiles = new List<string>();

                    // Remove
                    foreach (var modDiff in mods.Where(m => m.DiffType == DiffType.Removed))
                    {
                        if (modDiff.OldMod is not null)
                            Directory.Delete(modDiff.OldMod.RootPath, true);
                    }

                    // Add
                    foreach (var modDiff in mods.Where(m => m.DiffType == DiffType.Added))
                    {
                        if (modDiff.NewMod is null)
                            continue;

                        var filesList = modDiff.NewMod.Files;
                        if (filesList.Count == 0)
                            filesList = ModLoader.ScanModFiles(modDiff.NewMod, fileTypes);

                        foreach (var file in filesList)
                        {
                            var sourceFile = Path.Combine(modDiff.NewMod.RootPath, file.RelativePath);
                            var destFile = Path.Combine(options.NewModsDirectory, file.RelativePath);
                            if (File.Exists(sourceFile))
                            {
                                var destDir = Path.GetDirectoryName(destFile);
                                PathHelper.EnsureDirectory(destDir!);
                                File.Copy(sourceFile, destFile, true);
                                if (file.FileType == ModFileType.RusLangDat)
                                    destRusLangFiles.Add(destFile);
                            }
                        }
                    }

                    // Update
                    foreach (var modDiff in mods.Where(m => m.DiffType == DiffType.Modified))
                    {
                        if (modDiff.NewMod is null || modDiff.OldMod is null)
                            continue;

                        foreach (var fileDiff in modDiff.FileDiffs)
                        {
                            if (fileDiff.DiffType == DiffType.Removed)
                            {
                                if (File.Exists(fileDiff.OldFilePath))
                                    File.Delete(fileDiff.OldFilePath);
                                continue;
                            }

                            if (fileDiff.DiffType == DiffType.Added)
                            {
                                var destFile = RebasePath(
                                    fileDiff.NewFilePath,
                                    options.NewModsDirectory,
                                    options.OldModsDirectory
                                );
                                if (File.Exists(fileDiff.NewFilePath))
                                {
                                    var destDir = Path.GetDirectoryName(destFile);
                                    PathHelper.EnsureDirectory(destDir!);
                                    File.Copy(fileDiff.NewFilePath, destFile, true);
                                    if (fileDiff.FileType == ModFileType.RusLangDat)
                                        destRusLangFiles.Add(destFile);
                                }
                                continue;
                            }

                            if (fileDiff.DiffType == DiffType.Modified)
                            {
                                if (File.Exists(fileDiff.NewFilePath))
                                {
                                    var destDir = Path.GetDirectoryName(fileDiff.OldFilePath);
                                    PathHelper.EnsureDirectory(destDir!);
                                    File.Copy(fileDiff.NewFilePath, fileDiff.OldFilePath, true);
                                    if (fileDiff.FileType == ModFileType.RusLangDat)
                                        destRusLangFiles.Add(fileDiff.OldFilePath);
                                }
                            }
                        }
                    }

                    if (options.CreateEngFilesFromRusFiles)
                    {
                        foreach (var file in destRusLangFiles)
                        {
                            if (options.DecryptDestinationRusFiles)
                                datFileService.DecryptDatFile(file);

                            var engFile = ToEnglishCounterpart(file);

                            if (File.Exists(file))
                            {
                                var destDir = Path.GetDirectoryName(engFile);
                                PathHelper.EnsureDirectory(destDir!);
                                File.Copy(file, engFile, true);
                                if (options.DecryptDestinationEngFiles)
                                    datFileService.DecryptDatFile(engFile);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    return ActionResult.Failed(ex.Message);
                }

                return ActionResult.Success();
            },
            cancellationToken
        );
    }

    /// <inheritdoc />
    public async Task ExportAsync(
        string sourceDirectory,
        string destinationDirectory,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default
    )
    {
        var mods = await scanner.ScanModsAsync(sourceDirectory, true, cancellationToken);
        if (mods.IsSuccess && mods.Data is not null)
            await ExportAsync(destinationDirectory, mods.Data, fileTypes, cancellationToken);
    }

    /// <inheritdoc />
    public async Task ExportAsync(
        string destinationDirectory,
        List<Mod> mods,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var mod in mods)
            await ExportAsync(destinationDirectory, mod, fileTypes, cancellationToken);
    }

    /// <inheritdoc />
    public async Task ExportAsync(
        string destinationDirectory,
        Mod mod,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default
    )
    {
        await Task.Run(
            () =>
            {
                if (mod.Files.Count == 0)
                    mod.Files = ModLoader.ScanModFiles(mod, fileTypes);

                foreach (var file in mod.Files)
                {
                    var sourceFile = file.FullPath;
                    var destFile = Path.Combine(destinationDirectory, file.RelativePath);
                    PathHelper.CopyFileSafe(sourceFile, destFile);
                }
            },
            cancellationToken
        );
    }

    /// <summary>
    /// Moves a path from one root directory to another. Comparison is case-insensitive because
    /// Windows paths are: an ordinal Replace left the path untouched whenever the recorded case
    /// differed from the configured directory, and the copy then had the same source and
    /// destination, which fails with an IOException.
    /// </summary>
    private static string RebasePath(string path, string fromRoot, string toRoot)
    {
        var normalizedPath = Path.GetFullPath(path);
        var normalizedFrom = Path.GetFullPath(fromRoot);

        if (!normalizedPath.StartsWith(normalizedFrom, StringComparison.OrdinalIgnoreCase))
            return path;

        var relative = normalizedPath[normalizedFrom.Length..]
            .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.Combine(toRoot, relative);
    }

    /// <summary>
    /// Maps a Russian language file to its English counterpart by renaming the FILE only.
    /// Replacing "Rus" across the whole path also rewrote directory names that merely contain
    /// those letters, sending the copy somewhere else entirely.
    /// </summary>
    private static string ToEnglishCounterpart(string rusFilePath)
    {
        var directory = Path.GetDirectoryName(rusFilePath) ?? string.Empty;
        var fileName = Path.GetFileName(rusFilePath);
        var index = fileName.IndexOf("Rus", StringComparison.OrdinalIgnoreCase);

        if (index < 0)
            return rusFilePath;

        var englishName = string.Concat(fileName.AsSpan(0, index), "Eng", fileName.AsSpan(index + 3));
        return Path.Combine(directory, englishName);
    }
}
