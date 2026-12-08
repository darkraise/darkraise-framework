using Darkraise.Imaging.Codecs;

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
}
