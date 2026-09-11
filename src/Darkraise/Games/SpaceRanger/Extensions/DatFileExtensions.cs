using System.Text;
using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Extensions;

/// <summary>
/// Extensions for DatFile manipulation.
/// </summary>
public static class DatFileExtensions
{
    /// <summary>
    /// Flattens the file's data into a list of pair items.
    /// </summary>
    public static List<DatItem> Flatten(this DatFile datFile) => datFile.Root.Flatten();

    /// <summary>
    /// Saves the file as a text file.
    /// </summary>
    public static void SaveToTextFile(this DatFile datFile, string filePath)
    {
        File.WriteAllText(filePath, datFile.ToString(), Encoding.Unicode);
    }

    /// <summary>
    /// Saves the file as an encrypted DAT file.
    /// </summary>
    public static void SaveToDatFile(this DatFile datFile, string datFilePath, bool sign = false) =>
        File.WriteAllBytes(datFilePath, datFile.ToDatBytes(sign));

    /// <summary>
    /// The bytes <see cref="SaveToDatFile"/> writes, for a caller that writes them itself.
    /// </summary>
    public static byte[] ToDatBytes(this DatFile datFile, bool sign = false)
    {
        var bytes = datFile.Root.ToBytes(datFile.Format);
        bytes = Zlib.PackZL01(bytes);
        var encryptedBytes = DatCryptor.Encrypt(bytes, datFile.Format);

        if (sign)
            encryptedBytes = DatCryptor.SignData(encryptedBytes);

        return encryptedBytes;
    }
}
