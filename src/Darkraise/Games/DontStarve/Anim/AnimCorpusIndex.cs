namespace Darkraise.Games.DontStarve.Anim;

using System.IO.Compression;

/// <summary>An anim zip seen by the index. For an entry inside anim_dynamic.zip, LastWriteTicks holds its CRC-32.</summary>
public sealed record AnimSource(string Path, string? InnerEntry, long Length, long LastWriteTicks);

public sealed record AnimCorpusEntry(
    AnimSource Source,
    IReadOnlyList<uint> Banks,
    string? Build,
    IReadOnlyList<string> Animations
);

/// <summary>
/// Which zips hold a bank, which hold a build, and a name for every hash any of them stores, over the caller's roots
/// (first) and the install's data folder: loose anim zips, anim_dynamic.zip's inner zips and their .dyn page bundles.
/// </summary>
public sealed class AnimCorpusIndex
{
    private const uint SnapshotMagic = 0x58494144; // 'DAIX'
    private const int SnapshotVersion = 2;

    private sealed record ZipInfo(
        AnimSource Source,
        uint[] Banks,
        string? Build,
        (uint Hash, string Name)[] Names,
        string? Error,
        string[] Animations
    );

    private readonly List<ZipInfo> zips = [];
    private readonly Dictionary<string, string> dyns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, List<AnimSource>> banks = [];
    private readonly Dictionary<string, List<AnimSource>> builds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, string> names = [];
    private AnimSource? bundle;

    public IReadOnlyList<(AnimSource Source, string Error)> Failures { get; private set; } = [];
    public int Rescanned { get; private set; }
    public IEnumerable<AnimSource> Sources => zips.Select(z => z.Source);
    public IEnumerable<AnimCorpusEntry> Entries =>
        zips.Where(z => z.Error is null).Select(z => new AnimCorpusEntry(z.Source, z.Banks, z.Build, z.Animations));
    public IEnumerable<string> BuildNames => builds.Keys;

    public static AnimCorpusIndex Scan(
        IEnumerable<string> roots,
        string? installDataDir,
        IProgress<int>? progress,
        CancellationToken ct
    ) => new AnimCorpusIndex().Refresh(roots, installDataDir, null, progress, ct);

    public AnimCorpusIndex Update(IEnumerable<string> roots, string? installDataDir, CancellationToken ct) =>
        new AnimCorpusIndex().Refresh(roots, installDataDir, this, null, ct);

    public IReadOnlyList<AnimSource> ZipsForBank(uint bankHash) => banks.TryGetValue(bankHash, out var l) ? l : [];

    public IReadOnlyList<AnimSource> ZipsForBuild(string buildName) => builds.TryGetValue(buildName, out var l) ? l : [];

    public string? NameOf(uint hash) => names.GetValueOrDefault(hash);

    public string? DynFor(AnimSource bundleEntry) =>
        bundleEntry.InnerEntry is { } inner ? dyns.GetValueOrDefault(System.IO.Path.GetFileNameWithoutExtension(inner)) : null;

    private static readonly EnumerationOptions Recursive = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };

    private AnimCorpusIndex Refresh(
        IEnumerable<string> roots,
        string? dataDir,
        AnimCorpusIndex? previous,
        IProgress<int>? progress,
        CancellationToken ct
    )
    {
        var old = previous?.zips.ToDictionary(z => Key(z.Source)) ?? [];
        int seen = 0;
        var loose = roots.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFiles(r, "*.zip", Recursive)).ToList();
        if (dataDir is not null && Directory.Exists(System.IO.Path.Combine(dataDir, "anim")))
            loose.AddRange(Directory.EnumerateFiles(System.IO.Path.Combine(dataDir, "anim"), "*.zip", Recursive));
        foreach (string path in loose)
        {
            ct.ThrowIfCancellationRequested();
            var fi = new FileInfo(path);
            var src = new AnimSource(path, null, fi.Length, fi.LastWriteTimeUtc.Ticks);
            if (old.TryGetValue(Key(src), out var known) && known.Source == src)
                zips.Add(known);
            else
            {
                zips.Add(ReadZip(src, () => OpenLooseZip(path)));
                Rescanned++;
            }
            progress?.Report(++seen);
        }
        string? bundlePath = dataDir is null ? null : System.IO.Path.Combine(dataDir, "databundles", "anim_dynamic.zip");
        if (bundlePath is not null && File.Exists(bundlePath))
        {
            var fi = new FileInfo(bundlePath);
            bundle = new AnimSource(bundlePath, null, fi.Length, fi.LastWriteTimeUtc.Ticks);
            if (previous?.bundle == bundle)
                zips.AddRange(previous.zips.Where(z => z.Source.InnerEntry is not null || z.Source == bundle));
            else
                ReadBundle(bundlePath, old, progress, ref seen, ct);
            string dynDir = System.IO.Path.Combine(dataDir!, "anim", "dynamic");
            if (Directory.Exists(dynDir))
                foreach (string dyn in Directory.EnumerateFiles(dynDir, "*.dyn"))
                    dyns[System.IO.Path.GetFileNameWithoutExtension(dyn)] = dyn;
        }
        BuildLookups();
        return this;
    }

    // A save replaces the zip while a rescan may be reading it; without delete sharing File.Replace is refused.
    internal static Stream OpenLooseZip(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private void ReadBundle(
        string bundlePath,
        Dictionary<string, ZipInfo> old,
        IProgress<int>? progress,
        ref int seen,
        CancellationToken ct
    )
    {
        try
        {
            using var archive = ZipFile.OpenRead(bundlePath);
            foreach (var entry in archive.Entries.Where(e => e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                ct.ThrowIfCancellationRequested();
                var src = new AnimSource(bundlePath, entry.FullName, entry.Length, entry.Crc32);
                if (old.TryGetValue(Key(src), out var known) && known.Source == src)
                    zips.Add(known);
                else
                {
                    zips.Add(
                        ReadZip(
                            src,
                            () =>
                            {
                                // The declared length only sizes the buffer, and only up to the entry bound.
                                var ms = new MemoryStream(entry.Length <= MaxEntryBytes ? (int)entry.Length : 0);
                                using (var s = entry.Open())
                                    s.CopyTo(ms);
                                ms.Position = 0;
                                return ms;
                            }
                        )
                    );
                    Rescanned++;
                }
                progress?.Report(++seen);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            zips.Add(new ZipInfo(bundle!, [], null, [], $"{ex.GetType().Name}: {ex.Message}", []));
        }
    }

    private static ZipInfo ReadZip(AnimSource src, Func<Stream> open)
    {
        try
        {
            using var stream = open();
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            uint[] bankHashes = [];
            string[] animations = [];
            string? build = null;
            var found = new List<(uint, string)>();
            if (zip.GetEntry("anim.bin") is { } a)
            {
                var anim = AnimBinary.ReadWithoutFrames(ReadAll(a));
                bankHashes = anim.Animations.Select(x => x.BankHash).Distinct().ToArray();
                animations = anim.Animations.Select(x => x.Name).Distinct().ToArray();
                found.AddRange(anim.Names.Entries.Select(e => (e.Key, e.Value)));
            }
            if (zip.GetEntry("build.bin") is { } b)
            {
                var bf = BuildBinary.Read(ReadAll(b));
                build = bf.Name;
                found.Add((KleiHash.Of(bf.Name), bf.Name));
                found.AddRange(bf.Names.Entries.Select(e => (e.Key, e.Value)));
            }
            return new ZipInfo(src, bankHashes, build, [.. found], null, animations);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ZipInfo(src, [], null, [], $"{ex.GetType().Name}: {ex.Message}", []);
        }
    }

    // The scan reads zips from installed mods and the Workshop, so an entry's declared length cannot be trusted:
    // the read itself is bounded, and an oversize entry is recorded as that zip's failure.
    internal const long MaxEntryBytes = 32L << 20;

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxEntryBytes)
            throw new InvalidDataException($"{entry.FullName} is larger than the index reads");
        using var s = entry.Open();
        // Read straight into an array of the declared length (a growing copy allocated about three times the entry);
        // a stream that ends early or runs on gives the bytes it holds, still under the bound.
        var data = new byte[entry.Length];
        int filled = s.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
        if (filled < data.Length)
            return data[..filled];
        Span<byte> next = stackalloc byte[1];
        if (s.Read(next) == 0)
            return data;
        using var ms = new MemoryStream();
        ms.Write(data);
        var buffer = new byte[81920];
        buffer[0] = next[0];
        int read = 1;
        do
        {
            if (ms.Length + read > MaxEntryBytes)
                throw new InvalidDataException($"{entry.FullName} is larger than the index reads");
            ms.Write(buffer, 0, read);
        } while ((read = s.Read(buffer, 0, buffer.Length)) > 0);
        return ms.ToArray();
    }

    private static string Key(AnimSource s) => s.Path + "|" + s.InnerEntry;

    private void BuildLookups()
    {
        foreach (var z in zips)
        {
            foreach (uint bank in z.Banks)
                (banks.TryGetValue(bank, out var l) ? l : banks[bank] = []).Add(z.Source);
            if (z.Build is { } name)
                (builds.TryGetValue(name, out var l) ? l : builds[name] = []).Add(z.Source);
            foreach (var (hash, n) in z.Names)
                names.TryAdd(hash, n);
        }
        Failures = zips.Where(z => z.Error is not null).Select(z => (z.Source, z.Error!)).ToList();
    }

    public void Write(Stream s)
    {
        using var w = new BinaryWriter(s, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(SnapshotMagic);
        w.Write(SnapshotVersion);
        WriteSource(w, bundle);
        w.Write(zips.Count);
        foreach (var z in zips)
        {
            WriteSource(w, z.Source);
            w.Write(z.Banks.Length);
            foreach (uint b in z.Banks)
                w.Write(b);
            w.Write(z.Build ?? "");
            w.Write(z.Build is not null);
            w.Write(z.Names.Length);
            foreach (var (hash, name) in z.Names)
            {
                w.Write(hash);
                w.Write(name);
            }
            w.Write(z.Error ?? "");
            w.Write(z.Error is not null);
            w.Write(z.Animations.Length);
            foreach (string name in z.Animations)
                w.Write(name);
        }
        w.Write(dyns.Count);
        foreach (var (stem, path) in dyns)
        {
            w.Write(stem);
            w.Write(path);
        }
    }

    public static AnimCorpusIndex? Read(Stream s)
    {
        try
        {
            using var r = new BinaryReader(s, System.Text.Encoding.UTF8, leaveOpen: true);
            if (r.ReadUInt32() != SnapshotMagic || r.ReadInt32() != SnapshotVersion)
                return null;
            var index = new AnimCorpusIndex { bundle = ReadSource(r) };
            // A damaged count must read as null, not allocate gigabytes: every counted item takes at least one byte.
            int ReadCount()
            {
                int n = r.ReadInt32();
                if (n < 0 || n > s.Length - s.Position)
                    throw new FormatException($"snapshot count {n} exceeds the bytes left");
                return n;
            }
            int count = ReadCount();
            for (int i = 0; i < count; i++)
            {
                var src = ReadSource(r) ?? throw new FormatException("snapshot zip entry has no source");
                var bankHashes = new uint[ReadCount()];
                for (int j = 0; j < bankHashes.Length; j++)
                    bankHashes[j] = r.ReadUInt32();
                string build = r.ReadString();
                bool hasBuild = r.ReadBoolean();
                var found = new (uint, string)[ReadCount()];
                for (int j = 0; j < found.Length; j++)
                    found[j] = (r.ReadUInt32(), r.ReadString());
                string error = r.ReadString();
                bool hasError = r.ReadBoolean();
                var animations = new string[ReadCount()];
                for (int j = 0; j < animations.Length; j++)
                    animations[j] = r.ReadString();
                index.zips.Add(new ZipInfo(src, bankHashes, hasBuild ? build : null, found, hasError ? error : null, animations));
            }
            int dynCount = ReadCount();
            for (int i = 0; i < dynCount; i++)
                index.dyns[r.ReadString()] = r.ReadString();
            index.BuildLookups();
            return index;
        }
        catch (Exception ex)
            when (ex
                    is EndOfStreamException
                        or IOException
                        or FormatException
                        or ArgumentOutOfRangeException
                        or OverflowException
                        or NotSupportedException
            )
        {
            return null;
        }
    }

    private static void WriteSource(BinaryWriter w, AnimSource? s)
    {
        w.Write(s is not null);
        if (s is null)
            return;
        w.Write(s.Path);
        w.Write(s.InnerEntry ?? "");
        w.Write(s.InnerEntry is not null);
        w.Write(s.Length);
        w.Write(s.LastWriteTicks);
    }

    private static AnimSource? ReadSource(BinaryReader r)
    {
        if (!r.ReadBoolean())
            return null;
        string path = r.ReadString(),
            inner = r.ReadString();
        bool hasInner = r.ReadBoolean();
        return new AnimSource(path, hasInner ? inner : null, r.ReadInt64(), r.ReadInt64());
    }
}
