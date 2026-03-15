using System.Text;

namespace Darkraise.Games.SpaceRanger.Helpers;

/// <summary>
/// Helpers for detecting text encoding in Space Rangers mod files.
/// </summary>
public static class EncodingHelpers
{
    public static Encoding DetectEncoding(string filePath) =>
        DetectEncoding(File.ReadAllBytes(filePath));

    public static Encoding DetectEncoding(byte[] buffer)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        Encoding[] encodings =
        [
            Encoding.UTF8,
            Encoding.Unicode,
        ];

        foreach (var encoding in encodings)
        {
            if (StartsWithBOM(buffer, encoding))
                return encoding;
        }

        return Encoding.GetEncoding(1251);
    }

    private static bool StartsWithBOM(byte[] buffer, Encoding encoding)
    {
        var bom = encoding.GetPreamble();
        if (bom.Length > buffer.Length)
            return false;

        for (var i = 0; i < bom.Length; i++)
        {
            if (buffer[i] != bom[i])
                return false;
        }
        return true;
    }
}
