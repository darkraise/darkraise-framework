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

    // Says which blocks of another picture an edit replaced although they were not read whole.
    public static void WarnReplaced(ContainerScan picture, ResolvedEdit edit, List<MetadataWarning> warnings)
    {
        foreach (var block in picture.Blocks.Where(b => !b.Parsed && (edit.Replaced & b.Kind) != 0))
        {
            warnings.Add(
                new MetadataWarning(
                    block.Kind == MetadataKinds.Xmp ? MetadataWarningKind.Xmp : MetadataWarningKind.Exif,
                    block.Offset,
                    nameof(MalformedFileException),
                    $"The {block.Kind} block of another picture at {block.Offset} did not parse or is incomplete; what was read of it replaces it."
                )
            );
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
