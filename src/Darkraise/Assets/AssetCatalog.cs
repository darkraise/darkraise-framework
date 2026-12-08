namespace Darkraise.Assets;

/// <summary>The files under one root folder.</summary>
public sealed class AssetCatalog
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".gif",
        ".bmp",
    };

    private AssetCatalog(string root, IReadOnlyList<AssetEntry> entries)
    {
        Root = root;
        Entries = entries;
    }

    /// <summary>The scanned folder's full path.</summary>
    public string Root { get; }

    /// <summary>Every file under <see cref="Root"/>, ordered by <see cref="AssetEntry.RelativePath"/>.</summary>
    public IReadOnlyList<AssetEntry> Entries { get; }

    /// <summary>Lists every file under <paramref name="root"/>, on a thread-pool thread.</summary>
    /// <param name="root">The folder to scan.</param>
    /// <param name="cancellationToken">Cancels the scan.</param>
    /// <returns>The catalogue.</returns>
    /// <exception cref="DirectoryNotFoundException"><paramref name="root"/> does not exist.</exception>
    public static Task<AssetCatalog> ScanAsync(string root, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        return Task.Run(() => Scan(Path.GetFullPath(root), cancellationToken), cancellationToken);
    }

    private static AssetCatalog Scan(string root, CancellationToken cancellationToken)
    {
        var entries = new List<AssetEntry>();
        foreach (FileInfo file in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relativePath = Path.GetRelativePath(root, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
            entries.Add(
                new AssetEntry(file.FullName, relativePath, Classify(file.Extension), file.Length, file.LastWriteTimeUtc)
            );
        }

        entries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        return new AssetCatalog(root, entries);
    }

    private static AssetKind Classify(string extension) =>
        ImageExtensions.Contains(extension) ? AssetKind.Image : AssetKind.Other;
}
