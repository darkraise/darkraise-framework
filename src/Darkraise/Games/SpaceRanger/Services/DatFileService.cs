using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Handles DAT file encryption and decryption operations.
/// </summary>
public class DatFileService : IDatFileService
{
    /// <inheritdoc />
    public string DecryptDatFile(string datFilePath, string? outputFilePath = null)
    {
        var datFile = DatFileLoader.FromDatFile(datFilePath);
        if (datFile is null)
            return string.Empty;

        var txtFile = outputFilePath ?? Path.ChangeExtension(datFilePath, ".txt");
        datFile.SaveToTextFile(txtFile);
        return txtFile;
    }

    /// <inheritdoc />
    public string EncryptDatFile(string txtFilePath, string? outputFilePath = null)
    {
        var datFile = DatFileLoader.FromTextFile(txtFilePath);
        var datFilePath = outputFilePath ?? Path.ChangeExtension(txtFilePath, ".dat");
        datFile.SaveToDatFile(datFilePath);
        return datFilePath;
    }

    /// <inheritdoc />
    public DatFile? LoadDatFile(string filePath) =>
        DatFileLoader.FromDatFile(filePath);

    /// <inheritdoc />
    public DatFile LoadFromText(string text, SupportedFormats format = SupportedFormats.HDMain, bool isRobots = false) =>
        DatFileLoader.FromText(text, format, isRobots);

    /// <inheritdoc />
    public void SaveDatFile(DatFile datFile, string filePath) =>
        datFile.SaveToDatFile(filePath);

    /// <inheritdoc />
    public void SaveAsText(DatFile datFile, string filePath) =>
        datFile.SaveToTextFile(filePath);
}
