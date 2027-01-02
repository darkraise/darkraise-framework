using System.Collections.ObjectModel;

namespace Darkraise.Documents.Epub;

public enum EpubPackageKind
{
    Unknown,
    Epub,
    WrappedEpub,
}

public enum EpubPackageCompatibility
{
    Unknown,
    Compatible,
    LegacyCompatible,
    Unreadable,
}

public sealed record EpubProbeFinding(string Code, string Message);

public sealed record EpubPackageIdentifier(string Value, string? Id, string? Scheme);

public sealed class EpubPackageMetadata
{
    public static EpubPackageMetadata Empty { get; } = new();

    public string? Title { get; init; }
    public IReadOnlyList<string> Creators { get; init; } = EmptyList<string>();
    public IReadOnlyList<string> Subjects { get; init; } = EmptyList<string>();
    public IReadOnlyList<string> Languages { get; init; } = EmptyList<string>();
    public IReadOnlyList<EpubPackageIdentifier> Identifiers { get; init; } = EmptyList<EpubPackageIdentifier>();
    public string? OpfPath { get; init; }
    public DateTimeOffset? ModifiedUtc { get; init; }

    internal static IReadOnlyList<T> ReadOnly<T>(IEnumerable<T> values) => new ReadOnlyCollection<T>(values.ToList());

    private static T[] EmptyList<T>() => Array.Empty<T>();
}

public sealed class EpubPackageProbeOptions
{
    /// <summary>
    /// The most files that an archive around an EPUB may have. Of several EPUB files in it the probe reads the first;
    /// <see cref="EpubPackageEditor"/> refuses an archive that has any other file.
    /// </summary>
    public int MaximumWrapperEntryCount { get; init; } = 1;
    public long MaximumWrapperUncompressedBytes { get; init; } = 64L * 1024 * 1024;
    public long MaximumXmlDocumentBytes { get; init; } = 2L * 1024 * 1024;
    public long MaximumArchiveEntryUncompressedBytes { get; init; } = 256L * 1024 * 1024;
    public long MaximumArchiveUncompressedBytes { get; init; } = 1024L * 1024 * 1024;
    public long MaximumCoverEntryUncompressedBytes { get; init; } = 16L * 1024 * 1024;
}

public sealed class EpubPackageProbeResult
{
    public EpubPackageKind PackageKind { get; init; } = EpubPackageKind.Unknown;
    public EpubPackageMetadata Metadata { get; init; } = EpubPackageMetadata.Empty;
    public EpubPackageCompatibility Compatibility { get; init; } = EpubPackageCompatibility.Unknown;
    public IReadOnlyList<EpubProbeFinding> CompatibilityFindings { get; init; } = Array.Empty<EpubProbeFinding>();
    public IReadOnlyList<EpubProbeFinding> StrictFindings { get; init; } = Array.Empty<EpubProbeFinding>();
    public IReadOnlyList<EpubProbeFinding> Diagnostics { get; init; } = Array.Empty<EpubProbeFinding>();

    public IReadOnlyList<EpubProbeFinding> Findings =>
        EpubPackageMetadata.ReadOnly(CompatibilityFindings.Concat(StrictFindings).Concat(Diagnostics));
}

/// <summary>The cover image a package declares: its manifest href as written, media type and bytes.</summary>
public sealed record EpubCoverImage(string Href, string? MediaType, byte[] Content);
