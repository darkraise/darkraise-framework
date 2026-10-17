namespace Darkraise.Git.Objects;

internal static class InflateBuffer
{
    internal const int InitialLimit = 16 * 1024 * 1024;

    // The size comes from an untrusted header, so beyond InitialLimit the buffer grows only as data arrives:
    // a corrupt size then costs what the stream holds, not what the header claims.
    public static byte[]? TryReadExactly(Stream source, int size)
    {
        var buffer = new byte[Math.Min(size, InitialLimit)];
        var filled = 0;
        while (true)
        {
            if (filled == buffer.Length)
            {
                if (filled == size)
                    return buffer;
                Array.Resize(ref buffer, (int)Math.Min(size, buffer.Length * 2L));
            }

            var read = source.Read(buffer, filled, buffer.Length - filled);
            if (read == 0)
                return null;
            filled += read;
        }
    }
}
