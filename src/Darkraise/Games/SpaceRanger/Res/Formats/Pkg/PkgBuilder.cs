using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Games.SpaceRanger.Res.Compression;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

public sealed record PkgPackOptions(IReadOnlyCollection<string> ZlExtensions, int ZlChunkSize = ZlibChunkStream.DefaultChunkSize)
{
    public static PkgPackOptions Default { get; } =
        new(ZlExtensions: new[] { ".txt", ".xml", ".rc", ".cfg", ".ini", ".dat", ".lng" });

    /// <summary>Asked with each file's full path; a file it rejects is left out of the archive. Null packs every file.</summary>
    public Func<string, bool>? Include { get; init; }
}

public sealed record PkgPackProgress(int FilesDone, int FilesTotal, string CurrentPath);

public static class PkgBuilder
{
    public static async Task<PkgArchive> BuildAsync(
        string sourceDirectory,
        PkgPackOptions options,
        IProgress<PkgPackProgress>? progress,
        Func<CancellationToken, Task>? pauseGate,
        CancellationToken cancellationToken
    )
    {
        if (!Directory.Exists(sourceDirectory))
        {
            throw new DirectoryNotFoundException(sourceDirectory);
        }

        var flatPayloads = new List<byte[]>();
        var counter = new Counter(Total: CountFiles(sourceDirectory, options));
        PkgDirectory root = await BuildDirectoryAsync(
                sourceDirectory,
                options,
                flatPayloads,
                progress,
                pauseGate,
                counter,
                cancellationToken
            )
            .ConfigureAwait(false);

        byte[] bytes = PkgWriter.WriteTree(root, flatPayloads.ToArray());
        // Re-parse the written bytes so that PkgEntry.Offset fields are correct
        // (PkgBuilder leaves them as 0; only PkgWriter knows the real positions).
        // ReadArray wraps the array we already own, so the built archive keeps RawBytes
        // available for the caller to write to disk without an extra full copy.
        return PkgReader.ReadArray(bytes);
    }

    private sealed class Counter
    {
        public readonly int Total;
        public int Done;

        public Counter(int Total)
        {
            this.Total = Total;
        }
    }

    private static async Task<PkgDirectory> BuildDirectoryAsync(
        string dir,
        PkgPackOptions options,
        List<byte[]> flatPayloads,
        IProgress<PkgPackProgress>? progress,
        Func<CancellationToken, Task>? pauseGate,
        Counter counter,
        CancellationToken ct
    )
    {
        var entries = new List<PkgEntry>();

        string[] files = IncludedFiles(dir, options).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
        string[] subdirs = Directory.GetDirectories(dir).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();

        foreach (string filePath in files)
        {
            ct.ThrowIfCancellationRequested();
            if (pauseGate is not null)
            {
                await pauseGate(ct).ConfigureAwait(false);
            }

            string name = Path.GetFileName(filePath);
            byte[] raw = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);

            bool zl = ShouldCompress(name, options);
            byte[] payloadBody = zl ? ZlibChunkStream.Compress(raw, options.ZlChunkSize) : raw;

            flatPayloads.Add(payloadBody);

            entries.Add(
                new PkgEntry(
                    Name: name.ToUpperInvariant(),
                    FullName: name,
                    SizeInArc: payloadBody.Length + 4,
                    Size: raw.Length,
                    Type: zl ? PkgEntryType.Zl : PkgEntryType.File,
                    Offset: 0
                )
            );

            counter.Done++;
            progress?.Report(new PkgPackProgress(counter.Done, counter.Total, filePath));
        }

        foreach (string sub in subdirs)
        {
            PkgDirectory subTree = await BuildDirectoryAsync(sub, options, flatPayloads, progress, pauseGate, counter, ct)
                .ConfigureAwait(false);
            string name = Path.GetFileName(sub);
            entries.Add(
                new PkgEntry(
                    Name: name.ToUpperInvariant(),
                    FullName: name,
                    SizeInArc: 0,
                    Size: 0,
                    Type: PkgEntryType.Folder,
                    Offset: 0
                )
                {
                    Subdirectory = subTree,
                }
            );
        }

        return new PkgDirectory(OffsetInRawBytes: 0, Entries: entries);
    }

    private static bool ShouldCompress(string filename, PkgPackOptions options)
    {
        string ext = Path.GetExtension(filename).ToLowerInvariant();
        foreach (string candidate in options.ZlExtensions)
        {
            if (string.Equals(ext, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static IEnumerable<string> IncludedFiles(string dir, PkgPackOptions options)
    {
        string[] files = Directory.GetFiles(dir);
        return options.Include is { } include ? files.Where(include) : files;
    }

    private static int CountFiles(string dir, PkgPackOptions options)
    {
        int n = IncludedFiles(dir, options).Count();
        foreach (string sub in Directory.GetDirectories(dir))
        {
            n += CountFiles(sub, options);
        }
        return n;
    }
}
