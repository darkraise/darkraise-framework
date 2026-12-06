using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Trees;

public enum GitObjectKind
{
    Blob,
    Tree,
    Commit,
}

public sealed record TreeEntry(string Mode, GitObjectKind Kind, string Sha, string Path, long? Size);

public static class GitTree
{
    // path names a directory whose entries are listed (null for the root); entry paths are always from the root.
    // recursive lists every file below it (blobs and submodule commits, no tree entries), as ls-tree -r does.
    public static async Task<IReadOnlyList<TreeEntry>> ListAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        string? path = null,
        bool recursive = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(revision);
        if (path is not null)
            RejectNativeSeparator(path, nameof(path));

        var arguments = new List<string> { "ls-tree", "-z", "-l" };
        if (recursive)
            arguments.Add("-r");
        arguments.Add("--end-of-options");
        arguments.Add(revision);
        var directory = path?.Trim('/');
        if (!string.IsNullOrEmpty(directory))
        {
            arguments.Add("--");
            arguments.Add(":(literal)" + directory + "/");
        }

        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return Parse(result.StandardOutput);
    }

    public static Task<byte[]> ReadBlobAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        string path,
        CancellationToken cancellationToken = default
    ) => ReadBlobAsync(runner, layout, revision, path, expectedBytes: null, cancellationToken);

    // expectedBytes is the blob's size when the caller knows it, so the blob is held in one array.
    public static async Task<byte[]> ReadBlobAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        string path,
        long? expectedBytes,
        CancellationToken cancellationToken
    ) =>
        (
            await CatBlobAsync(runner, layout, revision, path, expectedBytes, null, cancellationToken).ConfigureAwait(false)
        ).StandardOutput;

    // At most maxBytes of the blob; IsTruncated says the blob is longer.
    public static async Task<BlobPreview> ReadBlobPreviewAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        string path,
        long maxBytes,
        long? expectedBytes = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        var result = await CatBlobAsync(runner, layout, revision, path, expectedBytes, maxBytes, cancellationToken)
            .ConfigureAwait(false);
        return new BlobPreview(result.StandardOutput, result.IsTruncated);
    }

    private static async Task<GitRunResult> CatBlobAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        string path,
        long? expectedBytes,
        long? maxBytes,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(path);
        RejectNativeSeparator(path, nameof(path));

        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["cat-file", "blob", "--end-of-options", revision + ":" + path])
                {
                    ExpectedOutputBytes = expectedBytes,
                    MaxOutputBytes = maxBytes,
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return result;
    }

    // Browse paths are repository-relative with '/' separators. A '\' is an ordinary file-name character off Windows,
    // so it is never rewritten; on Windows it can only be a native separator the caller forgot to convert.
    private static void RejectNativeSeparator(string path, string parameterName) =>
        RejectNativeSeparator(path, parameterName, OperatingSystem.IsWindows());

    internal static void RejectNativeSeparator(string path, string parameterName, bool isWindows)
    {
        if (isWindows && path.Contains('\\'))
            throw new ArgumentException("A repository path uses '/' separators, not '\\'.", parameterName);
    }

    // Each record is "<mode> <type> <sha> <padded size>\t<path>", NUL-terminated; size is "-" for trees and commits.
    internal static IReadOnlyList<TreeEntry> Parse(ReadOnlySpan<byte> output)
    {
        var entries = new List<TreeEntry>();
        foreach (var record in Encoding.UTF8.GetString(output).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = record.IndexOf('\t');
            if (tab < 0)
                throw new FormatException($"Unexpected ls-tree record: {record}");
            var fields = record[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 4)
                throw new FormatException($"Unexpected ls-tree record: {record}");

            var kind = fields[1] switch
            {
                "blob" => GitObjectKind.Blob,
                "tree" => GitObjectKind.Tree,
                "commit" => GitObjectKind.Commit,
                _ => throw new FormatException($"Unexpected ls-tree object type: {fields[1]}"),
            };
            long? size = long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
            entries.Add(new TreeEntry(fields[0], kind, fields[2], record[(tab + 1)..], size));
        }
        return entries;
    }
}

public sealed record BlobPreview(byte[] Bytes, bool IsTruncated);
