using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.ServiceModels;
using Darkraise.Games.SpaceRanger.Services;

namespace Darkraise.Games.SpaceRanger;

/// <summary>
/// Main service for managing Space Rangers mods.
/// Provides functionality for scanning, comparing, and collecting mods.
/// Acts as a facade over specialized services for convenience.
/// </summary>
public class SpaceRangerService : ISpaceRangerService
{
    private readonly IModScanner _scanner;
    private readonly IModComparator _comparator;
    private readonly IModExporter _exporter;
    private readonly IDatFileService _datFileService;

    /// <summary>
    /// Creates a new SpaceRangerService with default implementations.
    /// </summary>
    public SpaceRangerService()
    {
        _scanner = new ModScanner();
        _datFileService = new DatFileService();
        _comparator = new ModComparator(_scanner);
        _exporter = new ModExporter(_scanner, _datFileService);
    }

    /// <summary>
    /// Creates a new SpaceRangerService with custom implementations.
    /// </summary>
    public SpaceRangerService(
        IModScanner scanner,
        IModComparator comparator,
        IModExporter exporter,
        IDatFileService datFileService)
    {
        _scanner = scanner;
        _comparator = comparator;
        _exporter = exporter;
        _datFileService = datFileService;
    }

    #region IModScanner

    /// <inheritdoc />
    public Task<ActionResult<List<Mod>>> ScanModsAsync(
        string rootDirectory,
        bool scanModFiles = false,
        CancellationToken cancellationToken = default) =>
        _scanner.ScanModsAsync(rootDirectory, scanModFiles, cancellationToken);

    /// <inheritdoc />
    public Task<ActionResult<Mod>> PopulateModDetailsAsync(
        string modDirectory,
        bool scanModFiles = false,
        CancellationToken cancellationToken = default) =>
        _scanner.PopulateModDetailsAsync(modDirectory, scanModFiles, cancellationToken);

    #endregion

    #region IModComparator

    /// <inheritdoc />
    public Task<List<ModDiff>> ScanCollectibleModsAsync(
        CollectModsOptions options,
        CancellationToken cancellationToken = default) =>
        _comparator.ScanCollectibleModsAsync(options, cancellationToken);

    /// <inheritdoc />
    public Task<ModDiff?> CompareModsAsync(
        Mod newMod,
        Mod oldMod,
        ModFileType[] acceptableFileTypes,
        CancellationToken cancellationToken = default) =>
        _comparator.CompareModsAsync(newMod, oldMod, acceptableFileTypes, cancellationToken);

    /// <inheritdoc />
    public FileDiff? CompareModuleInfo(ModuleInfo newModuleInfo, ModuleInfo oldModuleInfo, bool compareRusOnly = true) =>
        _comparator.CompareModuleInfo(newModuleInfo, oldModuleInfo, compareRusOnly);

    /// <inheritdoc />
    public Task<FileDiff?> CompareDatFileAsync(
        ModFile newFile,
        ModFile oldFile,
        ModFileType fileType,
        CancellationToken cancellationToken = default) =>
        _comparator.CompareDatFileAsync(newFile, oldFile, fileType, cancellationToken);

    /// <inheritdoc />
    public Task<List<ItemDiff>?> CompareDatFileAsync(
        DatFile newFile,
        DatFile oldFile,
        bool getChangeDetails = false,
        CancellationToken cancellationToken = default) =>
        _comparator.CompareDatFileAsync(newFile, oldFile, getChangeDetails, cancellationToken);

    /// <inheritdoc />
    public Task<FileDiff?> CompareFileLengthAsync(
        ModFile newFile,
        ModFile oldFile,
        CancellationToken cancellationToken = default) =>
        _comparator.CompareFileLengthAsync(newFile, oldFile, cancellationToken);

    /// <inheritdoc />
    public Task<FileDiff?> CompareBinaryFilesAsync(
        ModFile newFile,
        ModFile oldFile,
        CancellationToken cancellationToken = default) =>
        _comparator.CompareBinaryFilesAsync(newFile, oldFile, cancellationToken);

    #endregion

    #region IModExporter

    /// <inheritdoc />
    public Task<ActionResult> CollectModsAsync(
        List<ModDiff> mods,
        CollectModsOptions options,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default) =>
        _exporter.CollectModsAsync(mods, options, progress, cancellationToken);

    /// <inheritdoc />
    public Task ExportAsync(
        string sourceDirectory,
        string destinationDirectory,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default) =>
        _exporter.ExportAsync(sourceDirectory, destinationDirectory, fileTypes, cancellationToken);

    /// <inheritdoc />
    public Task ExportAsync(
        string destinationDirectory,
        List<Mod> mods,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default) =>
        _exporter.ExportAsync(destinationDirectory, mods, fileTypes, cancellationToken);

    /// <inheritdoc />
    public Task ExportAsync(
        string destinationDirectory,
        Mod mod,
        ModFileType[] fileTypes,
        CancellationToken cancellationToken = default) =>
        _exporter.ExportAsync(destinationDirectory, mod, fileTypes, cancellationToken);

    #endregion

    #region IDatFileService

    /// <inheritdoc />
    public string DecryptDatFile(string datFilePath, string? outputFilePath = null) =>
        _datFileService.DecryptDatFile(datFilePath, outputFilePath);

    /// <inheritdoc />
    public string EncryptDatFile(string txtFilePath, string? outputFilePath = null) =>
        _datFileService.EncryptDatFile(txtFilePath, outputFilePath);

    /// <inheritdoc />
    public DatFile? LoadDatFile(string filePath) =>
        _datFileService.LoadDatFile(filePath);

    /// <inheritdoc />
    public DatFile LoadFromText(string text, SupportedFormats format = SupportedFormats.HDMain, bool isRobots = false) =>
        _datFileService.LoadFromText(text, format, isRobots);

    /// <inheritdoc />
    public void SaveDatFile(DatFile datFile, string filePath) =>
        _datFileService.SaveDatFile(datFile, filePath);

    /// <inheritdoc />
    public void SaveAsText(DatFile datFile, string filePath) =>
        _datFileService.SaveAsText(datFile, filePath);

    #endregion
}
