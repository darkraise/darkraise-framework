using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Handles DAT file encryption and decryption operations.
/// </summary>
public interface IDatFileService
{
    /// <summary>
    /// Decrypts a DAT file to text format.
    /// </summary>
    /// <param name="datFilePath">Path to the encrypted DAT file.</param>
    /// <param name="outputFilePath">Optional output path. If null, replaces .dat with .txt.</param>
    /// <returns>Path to the decrypted text file, or empty string on failure.</returns>
    string DecryptDatFile(string datFilePath, string? outputFilePath = null);

    /// <summary>
    /// Encrypts a text file to DAT format.
    /// </summary>
    /// <param name="txtFilePath">Path to the text file.</param>
    /// <param name="outputFilePath">Optional output path. If null, replaces .txt with .dat.</param>
    /// <returns>Path to the encrypted DAT file.</returns>
    string EncryptDatFile(string txtFilePath, string? outputFilePath = null);

    /// <summary>
    /// Loads a DAT file from disk.
    /// </summary>
    DatFile? LoadDatFile(string filePath);

    /// <summary>
    /// Loads a DAT file from text content.
    /// </summary>
    DatFile LoadFromText(string text, SupportedFormats format = SupportedFormats.HDMain, bool isRobots = false);

    /// <summary>
    /// Saves a DAT file to disk.
    /// </summary>
    void SaveDatFile(DatFile datFile, string filePath);

    /// <summary>
    /// Saves a DAT file as text.
    /// </summary>
    void SaveAsText(DatFile datFile, string filePath);
}
