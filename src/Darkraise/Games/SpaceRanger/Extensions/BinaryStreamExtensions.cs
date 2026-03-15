using System.Text;

namespace Darkraise.Games.SpaceRanger.Extensions;

/// <summary>
/// Extensions for reading/writing wide strings in binary streams.
/// </summary>
public static class BinaryStreamExtensions
{
    /// <summary>
    /// Reads a null-terminated Unicode string.
    /// </summary>
    public static string ReadWideString(this BinaryReader reader)
    {
        var bytes = new List<byte>();
        while (true)
        {
            var bytesPair = reader.ReadBytes(2);
            if (bytesPair.Length < 2 || (bytesPair[0] == 0 && bytesPair[1] == 0))
                break;
            bytes.AddRange(bytesPair);
        }
        return Encoding.Unicode.GetString([.. bytes]);
    }

    /// <summary>
    /// Writes a null-terminated Unicode string.
    /// </summary>
    public static void WriteWideString(this BinaryWriter writer, string value, int? length = null)
    {
        if (length is null)
            value += '\0';
        else
            value = value[..length.Value].PadRight(length.Value, '\0');

        var bytes = Encoding.Unicode.GetBytes(value);
        writer.Write(bytes);
    }
}
