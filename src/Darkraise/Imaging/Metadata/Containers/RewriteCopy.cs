using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// Source ranges a rewrite carries into its output unchanged.
internal static class RewriteCopy
{
    private const int CopyBuffer = 81_920;

    public static void Copy(IByteSource source, long offset, long length, Stream output, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[(int)Math.Min(length, CopyBuffer)];
        while (length > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int n = source.ReadAt(offset, buffer.AsSpan(0, (int)Math.Min(length, buffer.Length)));
            if (n == 0)
            {
                throw new MalformedFileException($"The source ends at {offset}, inside the data being copied.");
            }

            output.Write(buffer, 0, n);
            offset += n;
            length -= n;
        }
    }

    public static byte[] Read(IByteSource source, long offset, long length, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = new byte[length];
        if (source.ReadAt(offset, bytes) != bytes.Length)
        {
            throw new MalformedFileException($"The source ends inside the {length} bytes at {offset}.");
        }

        return bytes;
    }
}
