using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Assets;

/// <summary>How an <see cref="AssetCatalog"/> scans its root.</summary>
public sealed class AssetCatalogOptions
{
    /// <summary>The folder names skipped when <see cref="IgnoredFolderNames"/> is not set: version control and build output.</summary>
    public static IReadOnlyList<string> DefaultIgnoredFolderNames { get; } = [".git", "node_modules", "bin", "obj"];

    /// <summary>
    /// The names of the folders the scan does not enter, at any depth, compared without case. Setting it replaces
    /// <see cref="DefaultIgnoredFolderNames"/>.
    /// </summary>
    public IReadOnlyCollection<string> IgnoredFolderNames { get; set; } = DefaultIgnoredFolderNames;

    /// <summary>
    /// The codecs that recognise an image by its content and read its dimensions; <see cref="CodecRegistry.CreateDefault"/>
    /// when null.
    /// </summary>
    public CodecRegistry? Codecs { get; set; }

    /// <summary>
    /// The file the catalogue keeps its entries in, outside the root; no index is kept when null. With an index,
    /// <see cref="AssetCatalog.OpenAsync"/> lists what the last scan found, and a scan opens only the files that are new
    /// or changed since. An index that is missing, damaged or of another root is ignored and replaced.
    /// </summary>
    public string? IndexPath { get; set; }

    /// <summary>
    /// How long a watching catalogue gathers the changes on disk before it applies them together, counted from the
    /// first one.
    /// </summary>
    public TimeSpan WatchDebounce { get; set; } = TimeSpan.FromMilliseconds(300);

    // Every read of a file's content goes through this, so a test can count them.
    internal Func<string, IByteSource> OpenSource { get; set; } = ByteSource.FromFile;
}
