namespace Darkraise.Git.Objects;

internal static class SharedFile
{
    // The whole file as bytes (no byte-order-mark detection, unlike a StreamReader), opened so git can still
    // replace or delete it; null when it does not exist.
    public static byte[]? ReadAll(string path)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1
            );
            if (stream.Length > Array.MaxLength)
                throw new InvalidDataException($"'{path}' is too large to read.");
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            return data;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
