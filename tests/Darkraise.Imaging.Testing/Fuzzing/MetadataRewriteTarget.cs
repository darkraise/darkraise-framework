using Darkraise.Imaging.Metadata;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>metadata-rewrite</c> target: the whole input is a file of any container. It reads it, rewrites it with a
/// fixed edit and reads the output back, which must parse and hold the edit.
/// </summary>
public static class MetadataRewriteTarget
{
    private const string Description = "fuzz description";

    public static FuzzTarget Target { get; } =
        new(
            "metadata-rewrite",
            MetadataReadTarget.Prefixes,
            MetadataReadTarget.Sources("MetadataRewriteTarget.cs"),
            MetadataReadTarget.Budgets,
            "metadata-rewrite.dict",
            false,
            Run,
            Expected
        );

    // A malformed or unsupported source fails as the codecs do, or with the NotSupportedException the writer gives a
    // container shape it does not rewrite (a fragmented HEIF, a JPEG XL header over several boxes).
    private static bool Expected(Exception e) =>
        e is NotSupportedException || (e is FileFormatException && e is not CodecFaultException);

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MetadataReadTarget.MaxFileBytes)
            return;
        using IByteSource source = ByteSource.FromMemory(input);
        MetadataReader.Read(source, new MetadataReadOptions(), context.CancellationToken);

        var edit = new MetadataEdit().SetDescription(Description).SetRating(3).RemoveGps();
        using var output = new MemoryStream();
        MetadataWriter.Rewrite(source, output, edit, new MetadataWriteOptions(), context.CancellationToken);

        using IByteSource written = ByteSource.FromMemory(output.ToArray());
        MetadataSet back = MetadataReader.Read(written, new MetadataReadOptions { Strict = true }, context.CancellationToken);
        if (back.Properties.Description != Description || back.Properties.Rating != 3 || back.Properties.Gps is not null)
            throw new InvalidOperationException("The rewritten file does not hold the edit.");
    }
}
