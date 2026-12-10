using System.Globalization;
using Darkraise.Games.SpaceRanger.Comparers;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Helpers;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.ServiceModels;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Compares Space Rangers mods and files.
/// </summary>
public class ModComparator(IModScanner scanner) : IModComparator
{
    private const int StreamingBufferSize = 81920; // 80KB buffer for streaming comparison

    /// <inheritdoc />
    public async Task<List<ModDiff>> ScanCollectibleModsAsync(
        CollectModsOptions options,
        CancellationToken cancellationToken = default
    )
    {
        var newMods = await scanner.ScanModsAsync(options.NewModsDirectory, false, cancellationToken);
        if (!newMods.IsSuccess)
            return [];

        var oldMods = await scanner.ScanModsAsync(options.OldModsDirectory, false, cancellationToken);
        if (oldMods.Data is null)
            return [];

        var result = new List<ModDiff>();
        var newModsList = newMods.Data ?? [];
        var oldModsList = oldMods.Data ?? [];

        var removedMods = oldModsList.Except(newModsList, ModNameEqualityComparer.Instance).ToList();
        var addedMods = newModsList.Except(oldModsList, ModNameEqualityComparer.Instance).ToList();
        var updatedMods = newModsList.Intersect(oldModsList, ModNameEqualityComparer.Instance).ToList();

        if (removedMods.Count == 0 && addedMods.Count == 0 && updatedMods.Count == 0)
            return result;

        foreach (var mod in removedMods)
        {
            result.Add(
                new ModDiff
                {
                    Name = mod.ModuleInfo!.Name,
                    DiffType = DiffType.Removed,
                    OldMod = mod,
                }
            );
        }

        foreach (var mod in addedMods)
        {
            result.Add(
                new ModDiff
                {
                    Name = mod.ModuleInfo!.Name,
                    DiffType = DiffType.Added,
                    NewMod = mod,
                }
            );
        }

        ModFileType[] fileTypes = [.. options.FileTypes];
        foreach (var mod in updatedMods)
        {
            var oldMod = oldModsList.First(m => m.ModuleInfo!.Name == mod.ModuleInfo!.Name);
            var diff = await CompareModsAsync(mod, oldMod, fileTypes, cancellationToken);
            if (diff is not null)
            {
                result.Add(diff);
            }
            else if (!options.CollectChangedModsOnly)
            {
                result.Add(
                    new ModDiff
                    {
                        Name = mod.ModuleInfo!.Name,
                        DiffType = DiffType.Unchanged,
                        OldMod = oldMod,
                        NewMod = mod,
                    }
                );
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<ModDiff?> CompareModsAsync(
        Mod newMod,
        Mod oldMod,
        ModFileType[] acceptableFileTypes,
        CancellationToken cancellationToken = default
    )
    {
        var moduleInfoChanges = CompareModuleInfo(newMod.ModuleInfo!, oldMod.ModuleInfo!);

        if (newMod.Files.Count == 0)
            newMod.Files = ModLoader.ScanModFiles(newMod, acceptableFileTypes);
        if (oldMod.Files.Count == 0)
            oldMod.Files = ModLoader.ScanModFiles(oldMod, acceptableFileTypes);

        var removedFiles = oldMod.Files.Except(newMod.Files, ModFileRelativePathEqualityComparer.Instance).ToList();
        var addedFiles = newMod.Files.Except(oldMod.Files, ModFileRelativePathEqualityComparer.Instance).ToList();
        var updatedFiles = newMod.Files.Intersect(oldMod.Files, ModFileRelativePathEqualityComparer.Instance).ToList();

        if (moduleInfoChanges is null && removedFiles.Count == 0 && addedFiles.Count == 0 && updatedFiles.Count == 0)
            return null;

        var result = new ModDiff
        {
            Name = newMod.ModuleInfo!.Name,
            OldMod = oldMod,
            NewMod = newMod,
            DiffType = DiffType.Modified,
        };

        if (moduleInfoChanges is not null && acceptableFileTypes.Contains(ModFileType.ModuleInfo))
            result.FileDiffs.Add(moduleInfoChanges);

        foreach (var file in removedFiles)
        {
            if (file.FileType == ModFileType.ModuleInfo)
                continue;
            result.FileDiffs.Add(
                new FileDiff
                {
                    FileName = Path.GetFileName(file.RelativePath),
                    OldFilePath = file.RelativePath,
                    DiffType = DiffType.Removed,
                }
            );
        }

        foreach (var file in addedFiles)
        {
            if (file.FileType == ModFileType.ModuleInfo)
                continue;
            result.FileDiffs.Add(
                new FileDiff
                {
                    FileName = Path.GetFileName(file.RelativePath),
                    NewFilePath = file.RelativePath,
                    DiffType = DiffType.Added,
                }
            );
        }

        foreach (var file in updatedFiles)
        {
            if (file.FileType == ModFileType.ModuleInfo)
                continue;

            // The intersection above matched case-insensitively, so the lookup has to as well:
            // an ordinal First() throws when the two mods spell the same path differently.
            var oldFile = FindByRelativePath(oldMod.Files, file.RelativePath);
            var newFile = FindByRelativePath(newMod.Files, file.RelativePath);

            if (oldFile is null || newFile is null)
                continue;

            FileDiff? diff = file.FileType switch
            {
                ModFileType.RusLangDat
                or ModFileType.EngLangDat
                or ModFileType.MainDat
                or ModFileType.CacheDataDat
                or ModFileType.Robots => await CompareDatFileAsync(newFile, oldFile, file.FileType, cancellationToken),
                _ => await CompareBinaryFilesAsync(newFile, oldFile, cancellationToken),
            };

            if (diff is not null)
                result.FileDiffs.Add(diff);
        }

        return result.FileDiffs.Count == 0 ? null : result;
    }

    /// <inheritdoc />
    public FileDiff? CompareModuleInfo(ModuleInfo newModuleInfo, ModuleInfo oldModuleInfo, bool compareRusOnly = true)
    {
        var diffData = new FileDiff
        {
            FileName = "ModuleInfo.txt",
            OldFilePath = oldModuleInfo.FilePath,
            NewFilePath = newModuleInfo.FilePath,
            FileType = ModFileType.ModuleInfo,
            DiffType = DiffType.Modified,
        };

        if (newModuleInfo.Name != oldModuleInfo.Name)
            diffData.AddDiff(ModuleInfo.KeyName, DiffType.Modified, newModuleInfo.Name, oldModuleInfo.Name);
        if (newModuleInfo.Author != oldModuleInfo.Author)
            diffData.AddDiff(ModuleInfo.KeyAuthor, DiffType.Modified, newModuleInfo.Author, oldModuleInfo.Author);
        if (newModuleInfo.Conflict != oldModuleInfo.Conflict)
            diffData.AddDiff(ModuleInfo.KeyConflict, DiffType.Modified, newModuleInfo.Conflict, oldModuleInfo.Conflict);
        if (newModuleInfo.Dependence != oldModuleInfo.Dependence)
            diffData.AddDiff(ModuleInfo.KeyDependence, DiffType.Modified, newModuleInfo.Dependence, oldModuleInfo.Dependence);
        if (newModuleInfo.Languages != oldModuleInfo.Languages)
            diffData.AddDiff(ModuleInfo.KeyLanguages, DiffType.Modified, newModuleInfo.Languages, oldModuleInfo.Languages);
        if (newModuleInfo.Section != oldModuleInfo.Section)
            diffData.AddDiff(ModuleInfo.KeySection, DiffType.Modified, newModuleInfo.Section, oldModuleInfo.Section);
        if (newModuleInfo.SmallDescription != oldModuleInfo.SmallDescription)
            diffData.AddDiff(
                ModuleInfo.KeySmallDescription,
                DiffType.Modified,
                newModuleInfo.SmallDescription,
                oldModuleInfo.SmallDescription
            );

        if (
            newModuleInfo.FullDescription.Count != oldModuleInfo.FullDescription.Count
            || !newModuleInfo.FullDescription.All(oldModuleInfo.FullDescription.Contains)
            || !oldModuleInfo.FullDescription.All(newModuleInfo.FullDescription.Contains)
        )
        {
            diffData.AddDiff(ModuleInfo.KeyFullDescription, DiffType.Modified);
        }

        if (newModuleInfo.NoNormalResources != oldModuleInfo.NoNormalResources)
            diffData.AddDiff(
                ModuleInfo.KeyNoNormalResources,
                DiffType.Modified,
                newModuleInfo.NoNormalResources?.ToString(CultureInfo.InvariantCulture) ?? "",
                oldModuleInfo.NoNormalResources?.ToString(CultureInfo.InvariantCulture) ?? ""
            );

        if (!compareRusOnly)
        {
            if (newModuleInfo.SectionEng != oldModuleInfo.SectionEng)
                diffData.AddDiff(ModuleInfo.KeySectionEng, DiffType.Modified, newModuleInfo.SectionEng, oldModuleInfo.SectionEng);
            if (newModuleInfo.SmallDescriptionEng != oldModuleInfo.SmallDescriptionEng)
                diffData.AddDiff(
                    ModuleInfo.KeySmallDescriptionEng,
                    DiffType.Modified,
                    newModuleInfo.SmallDescriptionEng,
                    oldModuleInfo.SmallDescriptionEng
                );

            if (
                newModuleInfo.FullDescriptionEng.Count != oldModuleInfo.FullDescriptionEng.Count
                || !newModuleInfo.FullDescriptionEng.All(oldModuleInfo.FullDescriptionEng.Contains)
                || !oldModuleInfo.FullDescriptionEng.All(newModuleInfo.FullDescriptionEng.Contains)
            )
            {
                diffData.AddDiff(ModuleInfo.KeyFullDescriptionEng, DiffType.Modified);
            }
        }

        return diffData.DiffItems.Count == 0 ? null : diffData;
    }

    /// <inheritdoc />
    public async Task<FileDiff?> CompareDatFileAsync(
        ModFile newFile,
        ModFile oldFile,
        ModFileType fileType,
        CancellationToken cancellationToken = default
    )
    {
        var isRobots = fileType == ModFileType.Robots;

        var newDatFile =
            CommonHelpers.IsDatFile(newFile.FullPath) ? DatFileLoader.FromDatFile(newFile.FullPath)
            : isRobots ? DatFileLoader.FromRobotTextFile(newFile.FullPath)
            : DatFileLoader.FromTextFile(newFile.FullPath);

        var oldDatFile =
            CommonHelpers.IsDatFile(oldFile.FullPath) ? DatFileLoader.FromDatFile(oldFile.FullPath)
            : isRobots ? DatFileLoader.FromRobotTextFile(oldFile.FullPath)
            : DatFileLoader.FromTextFile(oldFile.FullPath);

        if (newDatFile is null || oldDatFile is null)
        {
            var binaryDiff = await CompareBinaryFilesAsync(newFile, oldFile, cancellationToken);
            if (binaryDiff is not null)
                binaryDiff.FileType = fileType;
            return binaryDiff;
        }

        var diffItems = await CompareDatFileAsync(newDatFile, oldDatFile, true, cancellationToken);
        if (diffItems is null)
            return null;

        return new FileDiff
        {
            FileName = newFile.RelativePath,
            OldFilePath = oldFile.FullPath,
            NewFilePath = newFile.FullPath,
            FileType = fileType,
            DiffType = DiffType.Modified,
            DiffItems = diffItems,
        };
    }

    /// <inheritdoc />
    public async Task<List<ItemDiff>?> CompareDatFileAsync(
        DatFile newFile,
        DatFile oldFile,
        bool getChangeDetails = false,
        CancellationToken cancellationToken = default
    )
    {
        return await Task.Run(
            () =>
            {
                var newPairs = newFile.Flatten();
                var oldPairs = oldFile.Flatten();

                var removedPairs = oldPairs.Except(newPairs, DatPairPathEqualityComparer.Instance).ToList();
                var addedPairs = newPairs.Except(oldPairs, DatPairPathEqualityComparer.Instance).ToList();
                var updatedPairs = newPairs.Intersect(oldPairs, DatPairPathEqualityComparer.Instance).ToList();

                if (removedPairs.Count == 0 && addedPairs.Count == 0 && updatedPairs.Count == 0)
                    return null;

                var result = new List<ItemDiff>();

                foreach (var pair in removedPairs)
                {
                    result.Add(
                        new ItemDiff
                        {
                            Key = pair.Path,
                            DiffType = DiffType.Removed,
                            OldValue = pair.Value,
                        }
                    );
                }

                foreach (var pair in addedPairs)
                {
                    result.Add(
                        new ItemDiff
                        {
                            Key = pair.Path,
                            DiffType = DiffType.Added,
                            NewValue = pair.Value,
                        }
                    );
                }

                // Indexed rather than scanned: updatedPairs is the intersection, so for two copies of
                // one mod this loop runs over nearly every key and a linear lookup per key is O(N^2).
                // First-wins matches the previous First(...) behaviour for repeated paths.
                var oldByPath = new Dictionary<string, DatItem>(oldPairs.Count);
                foreach (var p in oldPairs)
                    oldByPath.TryAdd(p.Path, p);

                foreach (var pair in updatedPairs)
                {
                    // `pair` IS the new-side element: Intersect yields elements of the first sequence.
                    if (!oldByPath.TryGetValue(pair.Path, out var oldPair))
                        continue;

                    if (oldPair.Value != pair.Value)
                    {
                        if (!getChangeDetails)
                        {
                            result.Add(new ItemDiff { Key = "__###CHANGED_KEYS###__", DiffType = DiffType.Modified });
                            break;
                        }
                        result.Add(
                            new ItemDiff
                            {
                                Key = pair.Path,
                                DiffType = DiffType.Modified,
                                OldValue = oldPair.Value,
                                NewValue = pair.Value,
                            }
                        );
                    }
                }

                return result.Count == 0 ? null : result;
            },
            cancellationToken
        );
    }

    /// <inheritdoc />
    public Task<FileDiff?> CompareFileLengthAsync(ModFile newFile, ModFile oldFile, CancellationToken cancellationToken = default)
    {
        var newSize = new FileInfo(newFile.FullPath).Length;
        var oldSize = new FileInfo(oldFile.FullPath).Length;

        if (newSize != oldSize)
        {
            return Task.FromResult<FileDiff?>(
                new FileDiff
                {
                    FileName = newFile.RelativePath,
                    OldFilePath = oldFile.FullPath,
                    NewFilePath = newFile.FullPath,
                    DiffType = DiffType.Modified,
                }
            );
        }
        return Task.FromResult<FileDiff?>(null);
    }

    /// <inheritdoc />
    public async Task<FileDiff?> CompareBinaryFilesAsync(
        ModFile newFile,
        ModFile oldFile,
        CancellationToken cancellationToken = default
    )
    {
        var fileDiff = await CompareFileLengthAsync(newFile, oldFile, cancellationToken);
        if (fileDiff is not null)
            return fileDiff;

        // Use streaming comparison for memory efficiency
        await using var newStream = File.OpenRead(newFile.FullPath);
        await using var oldStream = File.OpenRead(oldFile.FullPath);

        var newBuffer = new byte[StreamingBufferSize];
        var oldBuffer = new byte[StreamingBufferSize];

        while (true)
        {
            // ReadAtLeastAsync, not ReadAsync: a stream may legally return a short read at any
            // point, and comparing two independent short reads flagged identical files as
            // modified purely on timing.
            var newBytesRead = await newStream.ReadAtLeastAsync(
                newBuffer,
                newBuffer.Length,
                throwOnEndOfStream: false,
                cancellationToken
            );
            var oldBytesRead = await oldStream.ReadAtLeastAsync(
                oldBuffer,
                oldBuffer.Length,
                throwOnEndOfStream: false,
                cancellationToken
            );

            if (newBytesRead != oldBytesRead)
                return CreateModifiedFileDiff(newFile, oldFile);

            if (newBytesRead == 0)
                return null;

            if (!newBuffer.AsSpan(0, newBytesRead).SequenceEqual(oldBuffer.AsSpan(0, oldBytesRead)))
                return CreateModifiedFileDiff(newFile, oldFile);
        }
    }

    private static FileDiff CreateModifiedFileDiff(ModFile newFile, ModFile oldFile) =>
        new()
        {
            FileName = newFile.RelativePath,
            OldFilePath = oldFile.FullPath,
            NewFilePath = newFile.FullPath,
            DiffType = DiffType.Modified,
        };

    private static ModFile? FindByRelativePath(IEnumerable<ModFile> files, string relativePath) =>
        files.FirstOrDefault(f => string.Equals(f.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));
}
