using System.IO;

namespace Darkraise.Extensions;

public static class StreamExtensions
{
    /// <summary>
    ///     Create a byte array from a stream
    /// </summary>
    public static byte[] ToByteArray(this Stream stream)
    {
        using var memoryStream = new MemoryStream();
        stream.CopyTo(memoryStream);
        return memoryStream.ToArray();
    }
}
