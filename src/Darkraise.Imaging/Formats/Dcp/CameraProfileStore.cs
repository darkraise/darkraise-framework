using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Imaging.Formats.Dcp;

/// <summary>
/// One indexed camera profile: enough to show it in a picker and to ask the store for it, and no
/// more.
/// </summary>
/// <param name="ContentHash">
/// ⚠ Identity, not a digest of the file's bytes. Adobe's directory holds thousands of profiles and
/// hashing them all would make every scan read hundreds of megabytes, so this is a hash of the index
/// key -- full path, byte length and last-write time. It is stable while the file is, changes when
/// the file is replaced, and is therefore sound as the cache key <c>ProfileCameraColor.Identity</c>
/// needs; it is NOT comparable across machines, and two byte-identical profiles at different paths
/// hash differently.
/// </param>
/// <param name="Length">
/// The file's length in bytes, recorded at scan time. It is the PREFILTER a resolution by content hash
/// needs: a hash can only be answered by hashing candidates, and this rules out almost all of them
/// without opening any -- exactly, since two files of different lengths cannot share a hash.
/// </param>
public sealed record CameraProfileInfo(
    string ContentHash,
    string ProfileName,
    string UniqueCameraModel,
    string Path,
    long Length
);

/// <summary>
/// Finds Adobe camera profiles on disk and picks the ones that belong to a camera.
/// </summary>
/// <remarks>
/// ⚠ The scan indexes; it does not parse. A machine with Camera Raw installed holds several thousand
/// `.dcp` files under <c>%ProgramData%\Adobe\CameraRaw\CameraProfiles</c>, none of them at the top
/// level -- they sit under <c>Adobe Standard\</c> and <c>Camera\&lt;model&gt;\</c>, which is why the
/// walk recurses. Each file is opened only far enough to read IFD0 and the two ASCII tags a picker
/// needs, a handful of small reads rather than a whole file. The matrices and the tone curve are
/// parsed in <see cref="Load"/>, once, for the one profile actually chosen.
/// </remarks>
public sealed class CameraProfileStore : ICameraProfileResolver
{
    private const ushort DcpMagic = 0x4352;
    private const ushort TagUniqueCameraModel = 0xC614;
    private const ushort TagProfileName = 0xC6F8;
    private const ushort TypeAscii = 2;
    private const int MaxStringBytes = 1024;
    private const string AdobeStandard = "Adobe Standard";

    /// <summary>
    /// Below this many same-length candidates, a sequential search is cheaper than paying to fan out
    /// onto the thread pool at all (Task 9 measurement: a single-candidate bucket resolves in under a
    /// millisecond either way). ABOVE it -- the gate is <c>pool.Length &lt;= </c>this, so a bucket of
    /// exactly this many still searches sequentially -- <see cref="Resolve"/>'s no-camera arm hashes in
    /// parallel instead. The value is a judgment call rather than a swept optimum; it cannot change what
    /// Resolve returns, only how fast it gets there, because both arms answer identically. Internal rather than private so
    /// <c>CameraProfileStoreTests.Resolve_FindsTheRightProfile_AmongManySameLengthCandidates</c> and its
    /// miss-side sibling can build a bucket that is always over the line, whatever the line is tuned to.
    /// </summary>
    internal const int ParallelResolveMinCandidates = 4;

    private readonly ImmutableArray<string> _roots;
    private readonly Func<string, IEnumerable<string>> _enumerate;
    private readonly List<CameraProfileInfo> _entries = [];
    private readonly Dictionary<string, CameraProfileInfo> _byHash = new(StringComparer.Ordinal);

    /// <summary>Scans the machine's Adobe profile directories, the machine-wide one first.</summary>
    public CameraProfileStore()
        : this(DefaultRoots()) { }

    /// <summary>
    /// Scans <paramref name="roots"/> in order. Injectable so tests never touch the machine's own
    /// profile directory.
    /// </summary>
    public CameraProfileStore(IEnumerable<string> roots)
        : this(roots, EnumerateProfiles) { }

    /// <summary>
    /// Substitutes the directory walk itself, so a test can present a root that enumerates for a
    /// while and then faults -- the mid-traversal failure a real network share or antivirus lock
    /// produces, which no temporary directory can be made to reproduce on demand.
    /// </summary>
    internal CameraProfileStore(
        IEnumerable<string> roots,
        Func<string, IEnumerable<string>> enumerate
    ) => (_roots, _enumerate) = ([.. roots], enumerate);

    /// <summary>Every profile the last <see cref="Scan"/> indexed, in the order it found them.</summary>
    public IReadOnlyList<CameraProfileInfo> All => _entries;

    private static ImmutableArray<string> DefaultRoots() =>
        [
            System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Adobe",
                "CameraRaw",
                "CameraProfiles"
            ),
            System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Adobe",
                "CameraRaw",
                "CameraProfiles"
            ),
        ];

    /// <summary>
    /// Rebuilds the index from disk. A root that does not exist is skipped in silence -- most
    /// machines have neither directory -- and so is any single file that cannot be opened or whose
    /// header does not read, because one damaged profile must not cost the user the thousands beside
    /// it.
    /// </summary>
    public void Scan()
    {
        _entries.Clear();
        _byHash.Clear();

        foreach (string root in _roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            // ⚠ Directory.EnumerateFiles is only PARTLY lazy, and the split is why this guards in TWO
            // places rather than one. MEASURED: the enumerable's constructor opens the ROOT's
            // directory handle, so a root that vanishes between the check above and this line throws
            // from the call itself. Everything deeper -- recursing into subdirectories, which is where
            // a dropped network share, an unplugged drive or an antivirus lock actually lands --
            // surfaces from MoveNext instead. A guard on only one of the two leaves the other
            // propagating out of Scan and abandoning every remaining root and file, where Index
            // isolates the same class of failure to a single file.
            IEnumerator<string> files;
            try
            {
                files = _enumerate(root).GetEnumerator();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            using (files)
            {
                while (true)
                {
                    string path;
                    try
                    {
                        if (!files.MoveNext())
                        {
                            break;
                        }
                        path = files.Current;
                    }
                    // This root is abandoned where it stopped; the profiles already indexed stay, and
                    // the remaining roots still run.
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        break;
                    }

                    if (Index(path) is { } info && _byHash.TryAdd(info.ContentHash, info))
                    {
                        _entries.Add(info);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The production walk: recursive, because Adobe stores every profile under
    /// <c>Adobe Standard\</c> or <c>Camera\&lt;model&gt;\</c> and none at the top level, so a
    /// non-recursive scan finds nothing at all. Inaccessible subdirectories and reparse points are
    /// skipped by the enumerator itself.
    /// </summary>
    /// <remarks>
    /// Faults in two places, not one: the root's own handle opens during this call, while the
    /// recursion into subdirectories surfaces from the returned enumerator's MoveNext.
    /// <see cref="Scan"/> guards both, and
    /// <c>TheProductionWalk_FaultsAtTheCall_ForAMissingRoot</c> pins the half that is easy to miss.
    /// </remarks>
    internal static IEnumerable<string> EnumerateProfiles(string root) =>
        Directory.EnumerateFiles(
            root,
            "*.dcp",
            new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MatchCasing = MatchCasing.CaseInsensitive,
                AttributesToSkip = FileAttributes.ReparsePoint,
            }
        );

    /// <summary>
    /// The profiles built for <paramref name="make"/> <paramref name="model"/>, Adobe Standard first.
    /// Matching normalises case and surrounding whitespace, because LibRaw reports "Sony" where the
    /// profile says "SONY". An empty result is the ordinary answer for a body Adobe never shipped a
    /// profile for, not a fault, and needs no warning.
    /// </summary>
    public IReadOnlyList<CameraProfileInfo> MatchesFor(string make, string model)
    {
        // A profile's UniqueCameraModel carries make and model together ("SONY ILCE-6400") while
        // LibRaw reports them separately -- and sometimes reports a model that already carries the
        // make. Both spellings are offered so neither shape misses.
        string joined = $"{make?.Trim()} {model?.Trim()}".Trim();
        string bare = model?.Trim() ?? "";

        return
        [
            .. _entries
                .Where(e =>
                    Matches(e.UniqueCameraModel, joined) || Matches(e.UniqueCameraModel, bare)
                )
                .OrderByDescending(e => IsAdobeStandard(e.ProfileName))
                .ThenBy(e => e.ProfileName, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>
    /// Fully parses the profile <paramref name="contentHash"/> names. Null when the hash is not one
    /// this store issued, when the file has gone or grown past <see cref="FormatCaps.DcpBytes"/>
    /// since the scan, or when its body turns out to be malformed -- the index reads only the header,
    /// so a file can index cleanly and still fail here.
    /// </summary>
    public DcpProfile? Load(string contentHash) => Select(contentHash)?.Profile;

    /// <summary>
    /// The profile <paramref name="contentHash"/> names, parsed, together with the DURABLE identity a
    /// document persists for it. This is where a chosen profile's real content hash is computed: the
    /// bytes are already in hand for the parse, so the hash costs one pass over a file that was going
    /// to be read anyway, and it is computed ONCE per selection rather than on every save.
    /// </summary>
    public CameraProfileSelection? Select(string contentHash) =>
        _byHash.TryGetValue(contentHash, out var info) ? ReadSelection(info, expected: null) : null;

    /// <summary>
    /// The profile whose BYTES hash to <paramref name="contentSha256"/>, which is what a document
    /// carries and what <see cref="Load"/> cannot answer: the index is keyed by path, length and
    /// last-write time on purpose, so a hash that arrived from a file rather than from this session's
    /// own scan is not in it. Answering means hashing candidates until one matches, which is why the
    /// body narrows the search first.
    /// </summary>
    public CameraProfileSelection? Resolve(
        string contentSha256,
        long? byteLength,
        string? make,
        string? model
    )
    {
        if (string.IsNullOrEmpty(contentSha256))
        {
            return null;
        }

        var candidates = Candidates(byteLength, make, model);

        // A caller with a camera to prefer by (DevelopColorSource, resolving the profile a render is
        // about to use) gets its matching candidates ordered first, so the ordinary case -- the chosen
        // profile IS installed -- finds it within the first few and must never pay to fan out over a
        // same-length bucket it will never read past. Only a caller with no camera at all --
        // ReadDevelop's document-open lookup, the one this store issues an identity to in the first
        // place -- has no such order to lose, which is what makes it safe to search out of order.
        //
        // NOTE the gate below is make/model being blank, NOT the caller's identity: a raw file whose
        // LibRaw make and model both come back empty would route DevelopColorSource's render-time
        // resolution here too. That is not a wrong answer -- both arms return the same value -- and such
        // a bucket would have been an equally expensive sequential scan before. Said plainly because the
        // paragraph above reads as a guarantee about callers that this condition does not enforce.
        if (!string.IsNullOrWhiteSpace(make) || !string.IsNullOrWhiteSpace(model))
        {
            return SequentialSearch(candidates, contentSha256);
        }

        var pool = candidates.ToArray();
        if (pool.Length <= ParallelResolveMinCandidates)
        {
            return SequentialSearch(pool, contentSha256);
        }

        // MEASURED (Task 9): every same-length candidate must be read and hashed to rule it out -- there
        // is no cheaper discriminator than the bytes themselves -- so on this machine's real Adobe
        // install, a genuine miss landing in the worst length bucket (226 files, 62.9 MB) cost 150-155 ms
        // sequentially, reading and hashing one candidate at a time on the document-open thread. Fanning
        // the same bucket out across the thread pool is what turns that cost into "however long the
        // slowest core takes" instead of "however long all of them take end to end" -- see
        // docs/v0.22-deferred-findings.md finding 7, LATENT there because nothing could reach this call
        // with no camera to prefer by until Task 3 made a raw document's reopen call it. A hit still
        // returns the lowest-indexed match Break() lets through, exactly the candidate a sequential
        // search would have found first, so two byte-identical profiles at different paths resolve to
        // the same one a parallel search would have picked.
        var found = new CameraProfileSelection?[pool.Length];
        Parallel.For(
            0,
            pool.Length,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            (i, state) =>
            {
                if (ReadSelection(pool[i], contentSha256) is { } selection)
                {
                    found[i] = selection;
                    state.Break();
                }
            }
        );
        return Array.Find(found, selection => selection is not null);
    }

    private static CameraProfileSelection? SequentialSearch(
        IEnumerable<CameraProfileInfo> candidates,
        string contentSha256
    )
    {
        foreach (var info in candidates)
        {
            if (ReadSelection(info, contentSha256) is { } selection)
            {
                return selection;
            }
        }
        return null;
    }

    /// <summary>
    /// The profiles worth hashing, cheapest discriminator first.
    ///
    /// <para>⚠ THE LENGTH FILTER IS WHAT MAKES THIS AFFORDABLE, and it is not an optimisation. MEASURED
    /// on a machine with Camera Raw installed: 4373 profiles totalling 854 MB, which costs 5.7 s cold
    /// and 2.7 s warm to read and hash in full. That pass would run on the document-open thread, and it
    /// would run in FULL on the missing-profile path -- the one case that is supposed to degrade
    /// gracefully. Filtering on the length recorded beside the hash is exact rather than heuristic (two
    /// files of different lengths cannot share a SHA-256) and reads nothing at all to apply. The filter
    /// bounds the pass to one length bucket rather than the whole library, but a bucket is still not
    /// free: <see cref="Resolve"/>'s no-camera arm reads what survives this filter on the thread pool
    /// rather than one candidate at a time, for exactly the reason this paragraph gives.</para>
    ///
    /// <para>The body ordering below is a second, weaker bound and cannot be relied on: the .dfp reader
    /// rebuilds an embedded source and so knows no body at all, which is precisely the caller that
    /// would otherwise pay the whole pass.</para>
    /// </summary>
    private IEnumerable<CameraProfileInfo> Candidates(long? byteLength, string? make, string? model)
    {
        IEnumerable<CameraProfileInfo> pool = _entries;
        if (byteLength is { } length)
        {
            pool = _entries.Where(e => e.Length == length);
        }
        if (string.IsNullOrWhiteSpace(make) && string.IsNullOrWhiteSpace(model))
        {
            return pool;
        }
        var preferred = MatchesFor(make ?? "", model ?? "");
        // The same profile is never offered twice: a candidate that failed the hash compare once would
        // only fail it again.
        return preferred.Intersect(pool).Concat(pool.Except(preferred));
    }

    /// <summary>
    /// Reads, hashes and parses one indexed profile. When <paramref name="expected"/> is given the
    /// hash is compared BEFORE the parse, so a search over many candidates costs a read and a hash
    /// each rather than a full parse each.
    /// </summary>
    private static CameraProfileSelection? ReadSelection(CameraProfileInfo info, string? expected)
    {
        try
        {
            // ⚠ The cap is checked against the file's LENGTH, before any bytes exist in memory.
            // DcpReader re-checks the span it is handed, but by then a hostile multi-gigabyte profile
            // has already been allocated, which is precisely what the cap exists to prevent.
            var file = new FileInfo(info.Path);
            if (!file.Exists || file.Length > FormatCaps.DcpBytes)
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(info.Path);
            string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (expected is not null && !sha.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return new CameraProfileSelection(DcpReader.Read(bytes), sha, bytes.LongLength);
        }
        catch (Exception ex)
            when (ex is MalformedFileException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool Matches(string uniqueCameraModel, string candidate) =>
        candidate.Length > 0
        && uniqueCameraModel.Trim().Equals(candidate, StringComparison.OrdinalIgnoreCase);

    private static bool IsAdobeStandard(string profileName) =>
        profileName.Contains(AdobeStandard, StringComparison.OrdinalIgnoreCase);

    private static CameraProfileInfo? Index(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > FormatCaps.DcpBytes)
            {
                return null;
            }

            using var handle = File.OpenHandle(path, options: FileOptions.RandomAccess);
            var (profileName, uniqueCameraModel) = ReadHeaderTags(handle, file.Length);
            if (uniqueCameraModel.Length == 0)
            {
                return null;
            }

            return new CameraProfileInfo(
                HashOf(file),
                profileName,
                uniqueCameraModel,
                file.FullName,
                file.Length
            );
        }
        catch (Exception ex)
            when (ex is MalformedFileException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string HashOf(FileInfo file)
    {
        string ticks = file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        string key = $"{file.FullName}|{file.Length}|{ticks}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    // Walks IFD0 for the two ASCII tags a picker shows, reading only the entry table and those two
    // string values rather than the whole file. Every offset is bounds-checked against the file's
    // length before it is read from, so a truncated or hostile profile becomes a skipped file rather
    // than a read past the end.
    private static (string ProfileName, string UniqueCameraModel) ReadHeaderTags(
        SafeFileHandle handle,
        long length
    )
    {
        Span<byte> header = stackalloc byte[8];
        ReadExactly(handle, header, 0, length);
        if (header[0] != (byte)'I' || header[1] != (byte)'I')
        {
            throw new MalformedFileException("Not a camera profile: no 'II' byte order mark.");
        }
        if (ReadU16(header[2..]) != DcpMagic)
        {
            throw new MalformedFileException("Not a camera profile: wrong TIFF magic.");
        }

        long ifdAt = ReadU32(header[4..]);
        Span<byte> countBytes = stackalloc byte[2];
        ReadExactly(handle, countBytes, ifdAt, length);
        int entryCount = ReadU16(countBytes);
        if (entryCount > FormatCaps.DcpIfdEntries)
        {
            throw new MalformedFileException(
                $"Camera profile declares {entryCount} IFD entries, over the cap."
            );
        }

        var entries = new byte[entryCount * 12];
        ReadExactly(handle, entries, ifdAt + 2, length);

        string profileName = "";
        string uniqueCameraModel = "";
        for (int i = 0; i < entryCount; i++)
        {
            var entry = entries.AsSpan(i * 12, 12);
            ushort tag = ReadU16(entry);
            if (tag != TagProfileName && tag != TagUniqueCameraModel)
            {
                continue;
            }
            if (ReadU16(entry[2..]) != TypeAscii)
            {
                continue;
            }

            uint count = ReadU32(entry[4..]);
            if (count == 0 || count > MaxStringBytes)
            {
                continue;
            }

            // ASCII is one byte per entry, so the value sits inline in the entry's own last four
            // bytes when it is four bytes or shorter, and at an offset into the file otherwise.
            byte[] value;
            if (count <= 4)
            {
                value = entry[8..(8 + (int)count)].ToArray();
            }
            else
            {
                value = new byte[count];
                ReadExactly(handle, value, ReadU32(entry[8..]), length);
            }

            string text = AsciiUpTo(value);
            if (tag == TagProfileName)
            {
                profileName = text;
            }
            else
            {
                uniqueCameraModel = text;
            }
        }

        return (profileName, uniqueCameraModel);
    }

    private static string AsciiUpTo(ReadOnlySpan<byte> value)
    {
        int nul = value.IndexOf((byte)0);
        return Encoding.ASCII.GetString(nul < 0 ? value : value[..nul]);
    }

    private static void ReadExactly(SafeFileHandle handle, Span<byte> into, long at, long length)
    {
        if (at < 0 || at + into.Length > length)
        {
            throw new MalformedFileException(
                $"Camera profile offset {at}+{into.Length} is outside its {length}-byte file."
            );
        }
        // RandomAccess.Read is free to return a short read, and a partially filled buffer here would
        // be parsed as zero bytes rather than refused, so it is looped until the span is full.
        int filled = 0;
        while (filled < into.Length)
        {
            int read = RandomAccess.Read(handle, into[filled..], at + filled);
            if (read <= 0)
            {
                throw new MalformedFileException(
                    $"Camera profile ended after {at + filled} bytes, short of the {into.Length} "
                        + $"bytes wanted at {at}."
                );
            }
            filled += read;
        }
    }

    private static ushort ReadU16(ReadOnlySpan<byte> b) => (ushort)(b[0] | (b[1] << 8));

    private static uint ReadU32(ReadOnlySpan<byte> b) =>
        (uint)(b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24));
}
