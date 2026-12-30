namespace Darkraise.Documents.Epub.Checking;

public enum EpubPackageVersion
{
    Unknown,
    Epub2,
    Epub3,
}

public enum EpubCheckSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>Where a finding points: an archive entry and, for XML content, its line and column.</summary>
public sealed record EpubCheckLocation(string? EntryPath, int? Line, int? Column)
{
    /// <summary>A finding about the package as a whole.</summary>
    public static EpubCheckLocation None { get; } = new(null, null, null);
}

/// <summary>An archive entry as the central directory declares it; the sizes are never measured by inflating.</summary>
public sealed record EpubEntryInfo(string Name, long CompressedSize, long UncompressedSize);

public sealed record EpubCheckFinding(
    string Code,
    EpubCheckSeverity Severity,
    EpubCheckLocation Location,
    string Message,
    IReadOnlyDictionary<string, string> Data
);

public sealed record EpubCheckResult(
    int Version,
    EpubPackageVersion PackageVersion,
    bool IsWrapped,
    bool IsEncrypted,
    EpubPackageProbeResult? Metadata,
    IReadOnlyList<EpubCheckFinding> Findings,
    IReadOnlyList<EpubEntryInfo> Entries
);

/// <summary>Bounds that keep a hostile or broken archive from exhausting memory or time.</summary>
public sealed record EpubCheckOptions
{
    public int MaxEntries { get; init; } = 10_000;

    public long MaxEntryUncompressedBytes { get; init; } = 64 * 1024 * 1024;

    public long MaxTotalUncompressedBytes { get; init; } = 1L << 30;

    public int MaxCompressionRatio { get; init; } = 200;

    public long MaxEntityExpansionChars { get; init; } = 100_000;

    /// <summary>Findings kept per code; the first kept finding of a capped code carries the full count as <c>total</c>.</summary>
    public int MaxFindingsPerCode { get; init; } = 20;
}

/// <summary>
/// The finding codes the checker reports. Each value equals its name, and consumers store and match the value, so a
/// code is never renamed.
/// </summary>
public static class EpubCheckCodes
{
    public const string ArchiveUnreadable = nameof(ArchiveUnreadable);
    public const string Encrypted = nameof(Encrypted);
    public const string MimetypeMissing = nameof(MimetypeMissing);
    public const string MimetypeNotFirst = nameof(MimetypeNotFirst);
    public const string MimetypeCompressed = nameof(MimetypeCompressed);
    public const string MimetypeContent = nameof(MimetypeContent);
    public const string BackslashEntryNames = nameof(BackslashEntryNames);
    public const string ContainerMissing = nameof(ContainerMissing);
    public const string RootfileMissing = nameof(RootfileMissing);
    public const string PackageXmlUnreadable = nameof(PackageXmlUnreadable);
    public const string PackageVersionUnknown = nameof(PackageVersionUnknown);
    public const string UniqueIdentifierMissing = nameof(UniqueIdentifierMissing);
    public const string TitleMissing = nameof(TitleMissing);
    public const string LanguageMissing = nameof(LanguageMissing);
    public const string ModifiedMissing = nameof(ModifiedMissing);
    public const string DanglingRefines = nameof(DanglingRefines);
    public const string ManifestHrefMissing = nameof(ManifestHrefMissing);
    public const string ManifestHrefCaseMismatch = nameof(ManifestHrefCaseMismatch);
    public const string ManifestMediaTypeWrong = nameof(ManifestMediaTypeWrong);
    public const string UnmanifestedEntry = nameof(UnmanifestedEntry);
    public const string SpineIdrefUnknown = nameof(SpineIdrefUnknown);
    public const string SpineEmpty = nameof(SpineEmpty);
    public const string NavMissing = nameof(NavMissing);
    public const string NcxMissing = nameof(NcxMissing);
    public const string NavBrokenLink = nameof(NavBrokenLink);
    public const string CoverUndeclared = nameof(CoverUndeclared);
    public const string CoverUndeclaredAmbiguous = nameof(CoverUndeclaredAmbiguous);
    public const string XhtmlNotWellFormed = nameof(XhtmlNotWellFormed);
    public const string EncodingNotUtf8 = nameof(EncodingNotUtf8);
    public const string DuplicateIds = nameof(DuplicateIds);
    public const string BrokenInternalLink = nameof(BrokenInternalLink);
    public const string ZipBombSuspected = nameof(ZipBombSuspected);
    public const string EntryTooLarge = nameof(EntryTooLarge);
    public const string WrappedPackage = nameof(WrappedPackage);
    public const string CheckerFault = nameof(CheckerFault);
}
