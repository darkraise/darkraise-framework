using Darkraise.Models;

namespace Darkraise.Dlender;

/// <summary>Reads the files named in the arguments.</summary>
internal static class InputFile
{
    /// <summary>A whole file, refused before memory is taken when it is larger than <paramref name="most"/> bytes.</summary>
    public static byte[] ReadAll(string path, long most)
    {
        using FileStream file = File.OpenRead(path);
        if (file.Length > most)
            throw new ModelLimitExceededException($"{path}: the file has {file.Length} bytes, allowed are {most}");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }
}
