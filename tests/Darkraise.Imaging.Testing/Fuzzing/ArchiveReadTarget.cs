using System.Security.Cryptography;
using Darkraise.Archives;
using Darkraise.Documents;
using Darkraise.Documents.Comics;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>archive-read</c> target: the input is an archive of any format, whose headers may have wrong checksums. Every entry
/// is read in turn and then again from the last to the first, which gives the same bytes. Paths are safe, and an archive with
/// pictures is opened as a comic.
/// </summary>
public static class ArchiveReadTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    private const int MaxBytes = 1 << 20;
    private const int MaxTwice = 16;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "archive-read",
            ["Darkraise.Archives", "Darkraise.Documents.Comics"],
            [
                "src/Darkraise/Archives",
                "src/Darkraise/Documents/Comics",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ArchiveReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 25, BufferBudget: 1 << 28, HeapCeiling: 1 << 28),
            "archive-read.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        var options = new ArchiveOptions
        {
            MaxEntries = 200,
            MaxHeaderBytes = MaxBytes,
            MaxDictionaryBytes = 1 << 22,
            MaxExpandedBytes = MaxBytes * 2,
            IgnoresHeaderChecksums = true,
        };
        using ArchiveFile archive = ArchiveFile.Open(ByteSource.FromMemory(input), options);
        context.MarkIdentifyDone();
        var digests = new string?[archive.Entries.Count];
        for (int i = 0; i < digests.Length; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            CheckPath(archive.Entries[i].Path);
            digests[i] = Digest(archive, archive.Entries[i]);
        }

        for (int i = Math.Min(digests.Length, MaxTwice) - 1; i >= 0; i--)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (Digest(archive, archive.Entries[i]) != digests[i])
                throw new InvalidOperationException($"Entry {i} has other bytes when it is read again.");
        }

        using ComicBook comic = ComicBook.Open(ByteSource.FromMemory(input), options);
        _ = comic.Metadata;
        foreach (BookSection section in comic.Sections.Take(4))
            comic.ReadResource(section.Path);
    }

    // Null for an entry without content, and for one that cannot be read.
    private static string? Digest(ArchiveFile archive, ArchiveEntry entry)
    {
        if (entry.Kind != ArchiveEntryKind.File)
            return null;
        try
        {
            byte[] bytes = archive.ReadEntry(entry, MaxBytes);
            if (entry.Length is { } length && length != bytes.Length)
                throw new InvalidOperationException($"The entry has {bytes.Length} bytes, and says {length}.");
            return Convert.ToHexString(SHA256.HashData(bytes));
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    private static void CheckPath(string path)
    {
        if (
            path.StartsWith('/')
            || path.Contains('\\')
            || path.Contains('\0')
            || path.Split('/').Any(part => part is ".." or ".")
        )
            throw new InvalidOperationException($"The path \"{path}\" is not safe.");
    }
}
