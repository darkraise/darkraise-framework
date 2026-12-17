using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Models;

/// <summary>The external files a model names, read through <see cref="ModelReadOptions.ResolveFile"/>.</summary>
internal static class ModelFiles
{
    /// <summary>
    /// The file at <paramref name="path"/>, or null when there is no resolver or the file is missing or unreadable.
    /// With <paramref name="length"/> null the file is an image and its size is charged to the budget's image bytes;
    /// otherwise at most <paramref name="length"/> bytes are read.
    /// </summary>
    public static byte[]? Read(ModelReadOptions options, ModelBudget budget, string path, long? length, string format)
    {
        string relative = RelativePath(path, format);
        if (options.ResolveFile is not { } resolve)
            return null;
        try
        {
            using IByteSource? source = resolve(relative);
            if (source is null)
                return null;
            long size = Math.Min(source.Length, length ?? source.Length);
            if (length is null)
                budget.ImageBytes(size);
            if (size > System.Array.MaxLength)
                throw new ModelLimitExceededException($"'{path}' holds {size} bytes, more than one array can.");
            var data = new byte[size];
            int read = source.ReadAt(0, data);
            return read == data.Length ? data : data[..read];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The image type its first bytes show: <c>image/png</c>, <c>image/jpeg</c> or null.</summary>
    public static string? Sniff(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return "image/png";
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
            return "image/jpeg";
        return null;
    }

    // Only a relative path resolves: a scheme, a drive or a leading slash could reach any file or the network.
    private static string RelativePath(string path, string format)
    {
        path = path.Replace('\\', '/');
        if (path.Length == 0 || path.Contains(':', StringComparison.Ordinal) || path[0] == '/' || Path.IsPathRooted(path))
            throw new MalformedFileException($"Malformed {format}: the path '{path}' is not relative.");
        return path;
    }
}
