using System.Collections.ObjectModel;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using Darkraise.Documents.Epub.Checking.Rules;
using Darkraise.IO;

namespace Darkraise.Documents.Epub.Checking;

/// <summary>
/// Checks an EPUB package against the structural rules a reader relies on, reading the archive directly rather than
/// through <see cref="EpubReader"/>, which repairs or rejects what this reports.
/// </summary>
public sealed class EpubPackageChecker
{
    /// <summary>Bumped whenever a rule is added or changes its verdict, so stored results can be re-checked.</summary>
    public const int Version = 1;

    // Bounds first: it flags the entries no later rule may inflate.
    private static readonly IEpubCheckRule[] BuiltInRules =
    [
        new BoundsRule(),
        // Encryption before the rules whose data says whether fonts are obfuscated.
        new EncryptionRule(),
        new MimetypeRule(),
        new BackslashRule(),
        new PackageRule(),
        new MetadataRule(),
        new ManifestRule(),
        new SpineRule(),
        new CoverRule(),
        new NavigationRule(),
        new ContentRule(),
    ];

    private static readonly EpubPackageProbeOptions WrapperLimits = new();

    private readonly IReadOnlyList<IEpubCheckRule> _rules;

    public EpubPackageChecker()
        : this([]) { }

    internal EpubPackageChecker(IEnumerable<IEpubCheckRule> extraRules)
    {
        _rules = [.. BuiltInRules, .. extraRules];
    }

    /// <summary>
    /// Checks the package at <paramref name="path"/>. I/O and access failures propagate because they say nothing
    /// about the package; any other failure inside a rule becomes a <see cref="EpubCheckCodes.CheckerFault"/> finding.
    /// </summary>
    /// <remarks>The archive is read synchronously and the returned task is already complete; run it on a worker.</remarks>
    public Task<EpubCheckResult> CheckAsync(string path, EpubCheckOptions options, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ct.ThrowIfCancellationRequested();

        // The library may be scanned while a reader or the user holds the file open, or renames it.
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return CheckAsync(stream, options, ct);
    }

    /// <summary>Checks a package held in a seekable stream, which is left open.</summary>
    /// <remarks>The archive is read synchronously and the returned task is already complete; run it on a worker.</remarks>
    public Task<EpubCheckResult> CheckAsync(Stream stream, EpubCheckOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();

        var result = Check(stream, options, allowWrapper: true, ct, out var readable);
        if (!readable)
        {
            return Task.FromResult(result);
        }

        // Display metadata comes from the probe's reader, the one the rest of the framework reads books with.
        var metadata = new EpubPackageProbe().ProbeAsync(stream, ct).GetAwaiter().GetResult();
        return Task.FromResult(result with { Metadata = metadata });
    }

    private const int EndOfCentralDirectoryLength = 22;

    private EpubCheckResult Check(
        Stream stream,
        EpubCheckOptions options,
        bool allowWrapper,
        CancellationToken ct,
        out bool readable
    )
    {
        ZipArchive? archive = null;
        IReadOnlyList<EpubEntryInfo> entries;
        try
        {
            // ZipArchive seeks back from the end for the end-of-central-directory record; on a file shorter than that
            // record the seek fails as an IOException, which would read as a transient failure instead of a bad file.
            if (stream.Length < EndOfCentralDirectoryLength)
            {
                throw new InvalidDataException("The stream is shorter than a ZIP end-of-central-directory record.");
            }

            archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, Format.Constants.DefaultEncoding);
            entries =
            [
                .. archive.Entries.Select(entry => new EpubEntryInfo(entry.FullName, entry.CompressedLength, entry.Length)),
            ];
        }
        catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException)
        {
            archive?.Dispose();
            ThrowIfWrappedIo(exception);
            readable = false;
            return Unreadable(EpubCheckLocation.None, "The file cannot be opened as a ZIP archive.", isWrapped: false);
        }

        readable = true;
        using (archive)
        {
            var wrapper = allowWrapper ? WrappedEntry(archive) : null;
            MemoryStream? inner;
            try
            {
                inner = wrapper is null ? null : CopyWrapped(wrapper, ct);
            }
            catch (InvalidDataException)
            {
                readable = false;
                return Unreadable(
                    new EpubCheckLocation(wrapper!.FullName, null, null),
                    $"The EPUB inside the archive, {wrapper.FullName}, is damaged.",
                    isWrapped: true
                );
            }

            if (wrapper is not null && inner is not null)
            {
                using (inner)
                {
                    var package = Check(inner, options, allowWrapper: false, ct, out _);
                    var note = new EpubCheckFinding(
                        EpubCheckCodes.WrappedPackage,
                        EpubCheckSeverity.Info,
                        new EpubCheckLocation(wrapper.FullName, null, null),
                        $"The book is an EPUB inside a ZIP archive, {wrapper.FullName}; the inner EPUB was checked.",
                        EpubCheckContext.NoData
                    );
                    return package with { IsWrapped = true, Findings = [note, .. package.Findings] };
                }
            }

            var context = new EpubCheckContext(archive, entries, ZipCentralDirectory.ReadMethods(stream, entries.Count), options);
            foreach (var rule in _rules)
            {
                ct.ThrowIfCancellationRequested();
                Run(rule, context, ct);
            }

            return new EpubCheckResult(
                Version,
                context.Package?.Version ?? EpubPackageVersion.Unknown,
                false,
                context.IsEncrypted,
                null,
                Cap(context.Findings, options.MaxFindingsPerCode),
                entries
            );
        }
    }

    private static EpubCheckResult Unreadable(EpubCheckLocation location, string message, bool isWrapped) =>
        new(
            Version,
            EpubPackageVersion.Unknown,
            isWrapped,
            false,
            null,
            [
                new EpubCheckFinding(
                    EpubCheckCodes.ArchiveUnreadable,
                    EpubCheckSeverity.Error,
                    location,
                    message,
                    EpubCheckContext.NoData
                ),
            ],
            []
        );

    /// <summary>The one EPUB inside a plain ZIP, recognised as the probe recognises it.</summary>
    private static ZipArchiveEntry? WrappedEntry(ZipArchive archive)
    {
        if (archive.GetEntry(PackageNames.ContainerPath) is not null)
        {
            return null;
        }

        var files = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name)).ToList();
        return
            files.Count == WrapperLimits.MaximumWrapperEntryCount
            && files[0].Name.EndsWith(".epub", StringComparison.OrdinalIgnoreCase)
            ? files[0]
            : null;
    }

    /// <summary>The inner EPUB in memory, or null when it inflates past the probe's wrapper limit.</summary>
    private static MemoryStream? CopyWrapped(ZipArchiveEntry entry, CancellationToken ct)
    {
        var limit = WrapperLimits.MaximumWrapperUncompressedBytes;
        if (entry.Length > limit)
        {
            return null;
        }

        var copy = new MemoryStream();
        using var source = entry.OpenRead();
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (copy.Length + read > limit)
            {
                copy.Dispose();
                return null;
            }

            copy.Write(buffer, 0, read);
        }

        copy.Position = 0;
        return copy;
    }

    private static void Run(IEpubCheckRule rule, EpubCheckContext context, CancellationToken ct)
    {
        try
        {
            rule.Run(context, ct);
        }
        catch (Exception exception)
            when (exception is not (OperationCanceledException or IOException or UnauthorizedAccessException))
        {
            ThrowIfWrappedIo(exception);
            context.Report(
                EpubCheckCodes.CheckerFault,
                EpubCheckSeverity.Error,
                EpubCheckLocation.None,
                $"The {rule.Name} check failed: {exception.Message}",
                new Dictionary<string, string> { ["rule"] = rule.Name, ["exception"] = exception.GetType().Name }
            );
        }
    }

    /// <summary>
    /// ZipArchive reports a failed read of the underlying stream as <see cref="InvalidDataException"/>; that is the
    /// disk failing, not the package, so the original I/O failure propagates.
    /// </summary>
    private static void ThrowIfWrappedIo(Exception exception)
    {
        if (exception is InvalidDataException { InnerException: IOException io and not EndOfStreamException })
        {
            ExceptionDispatchInfo.Throw(io);
        }
    }

    private static List<EpubCheckFinding> Cap(IReadOnlyList<EpubCheckFinding> findings, int maxPerCode)
    {
        var totals = findings.GroupBy(finding => finding.Code).ToDictionary(group => group.Key, group => group.Count());
        var kept = new Dictionary<string, int>();
        var capped = new List<EpubCheckFinding>();
        foreach (var finding in findings)
        {
            var count = kept.GetValueOrDefault(finding.Code) + 1;
            kept[finding.Code] = count;
            if (count > maxPerCode)
            {
                continue;
            }

            var total = totals[finding.Code];
            capped.Add(
                count == 1 && total > maxPerCode
                    ? finding with
                    {
                        Data = new Dictionary<string, string>(finding.Data)
                        {
                            ["total"] = total.ToString(CultureInfo.InvariantCulture),
                        },
                    }
                    : finding
            );
        }

        return capped;
    }
}

/// <summary>One check rule; the checker runs every rule against one context, in registration order.</summary>
internal interface IEpubCheckRule
{
    string Name { get; }

    void Run(EpubCheckContext context, CancellationToken ct);
}

/// <summary>What a rule sees of the package, and where it reports.</summary>
internal sealed class EpubCheckContext
{
    internal static readonly IReadOnlyDictionary<string, string> NoData = ReadOnlyDictionary<string, string>.Empty;

    private readonly ZipArchive _archive;
    private readonly HashSet<string> _flagged = new(StringComparer.Ordinal);
    private readonly List<EpubCheckFinding> _findings = [];

    internal EpubCheckContext(
        ZipArchive archive,
        IReadOnlyList<EpubEntryInfo> entries,
        IReadOnlyList<ushort>? compressionMethods,
        EpubCheckOptions options
    )
    {
        _archive = archive;
        Entries = entries;
        CompressionMethods = compressionMethods;
        Options = options;
    }

    /// <summary>The entries in central-directory order.</summary>
    public IReadOnlyList<EpubEntryInfo> Entries { get; }

    /// <summary>Each entry's ZIP compression method, aligned with <see cref="Entries"/>; null when unreadable.</summary>
    public IReadOnlyList<ushort>? CompressionMethods { get; }

    public EpubCheckOptions Options { get; }

    internal IReadOnlyList<EpubCheckFinding> Findings => _findings;

    /// <summary>The package document, once <see cref="PackageRule"/> has parsed it; null when it could not.</summary>
    public EpubCheckPackage? Package { get; set; }

    /// <summary>Entries <c>encryption.xml</c> lists as obfuscated fonts, by archive path.</summary>
    public IReadOnlySet<string> ObfuscatedEntries { get; set; } = new HashSet<string>();

    public bool IsEncrypted { get; set; }

    /// <summary>
    /// Marks an entry a bound rule found unsafe to inflate, so <see cref="OpenEntry"/> refuses it to every later rule.
    /// </summary>
    public void Flag(string entryName) => _flagged.Add(entryName);

    /// <summary>
    /// The inflated content of an entry, or null when the archive has no such entry or a bound rule flagged it.
    /// Inflation stops at <see cref="EpubCheckOptions.MaxEntryUncompressedBytes"/>, because the declared size an
    /// earlier bound rule trusted can lie.
    /// </summary>
    public Stream? OpenEntry(string name)
    {
        if (_flagged.Contains(name) || _archive.GetEntry(name) is not { } entry)
        {
            return null;
        }

        var limit = Options.MaxEntryUncompressedBytes;
        using var source = entry.OpenRead();
        var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            if (content.Length + read > limit)
            {
                throw new InvalidDataException($"Entry {name} inflates past {limit} bytes.");
            }

            content.Write(buffer, 0, read);
        }

        content.Position = 0;
        return content;
    }

    /// <summary>Up to <paramref name="count"/> leading bytes of an entry, or null as for <see cref="OpenEntry"/>.</summary>
    public byte[]? ReadPrefix(string name, int count)
    {
        if (_flagged.Contains(name) || _archive.GetEntry(name) is not { } entry)
        {
            return null;
        }

        using var source = entry.OpenRead();
        var buffer = new byte[count];
        var total = 0;
        int read;
        while (total < count && (read = source.Read(buffer, total, count - total)) > 0)
        {
            total += read;
        }

        return total == count ? buffer : buffer[..total];
    }

    public void Report(
        string code,
        EpubCheckSeverity severity,
        EpubCheckLocation location,
        string message,
        IReadOnlyDictionary<string, string>? data = null
    ) => _findings.Add(new EpubCheckFinding(code, severity, location, message, data ?? NoData));
}
