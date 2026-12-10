using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.Readers;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Helpers;

namespace Darkraise.Games.SpaceRanger.Loaders;

/// <summary>
/// Loads DatFile objects from various sources.
/// </summary>
public static class DatFileLoader
{
    /// <summary>
    /// Creates a DatFile from decompressed bytes.
    /// </summary>
    public static DatFile FromBytes(byte[] decompressedBuffer, SupportedFormats format)
    {
        using var stream = new MemoryStream(ByteArrayHelpers.Concat([2, 0, 0], decompressedBuffer));
        using var reader = new BinaryReader(stream);
        var root = DatItemLoader.FromStream(reader, format);
        return new DatFile(root, format);
    }

    /// <summary>
    /// Loads and decrypts a DAT file.
    /// </summary>
    /// <exception cref="ResFormatException">
    /// The file decrypts to a packed stream that <see cref="Zlib.UnpackZL(byte[])"/> refuses; the message starts with
    /// <paramref name="filePath"/> and the inner exception is the refusal.
    /// </exception>
    public static DatFile? FromDatFile(string filePath)
    {
        var rawBuffer = File.ReadAllBytes(filePath);
        var format = DatCryptor.TryDecrypt(rawBuffer, out var result);
        if (format is null)
            return null;

        byte[]? decompressedBuffer;
        try
        {
            decompressedBuffer = Zlib.UnpackZL(result);
        }
        catch (ResFormatException e)
        {
            throw new ResFormatException(e.FormatName, e.Offset, $"{filePath}: {e.Message}", e);
        }
        if (decompressedBuffer is null)
            return null;

        return FromBytes(decompressedBuffer, format.Value);
    }

    /// <summary>
    /// Parses a DAT file from text content.
    /// </summary>
    public static DatFile FromText(string text, SupportedFormats format = SupportedFormats.HDMain, bool isRobots = false)
    {
        return new TextFileReader().FromText(text, format, isRobots);
    }

    /// <summary>
    /// Loads a DAT file from a text file.
    /// </summary>
    public static DatFile FromTextFile(string textFile, SupportedFormats format = SupportedFormats.HDMain) =>
        FromText(File.ReadAllText(textFile), format);

    /// <summary>
    /// Loads a robots DAT file from a text file.
    /// </summary>
    public static DatFile FromRobotTextFile(string textFile, SupportedFormats format = SupportedFormats.HDMain) =>
        FromText(File.ReadAllText(textFile), format, true);
}
