using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Hardening;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The store is driven against a temporary directory holding the corpus profile, a decoy for another
// body and (where the test needs one) a corrupt file, never against the machine's real Adobe
// directory: %ProgramData% holds thousands of profiles on a developer box and none on a build agent,
// so a test that read it would be neither hermetic nor stable.
[Corpus]
public sealed class CameraProfileStoreTests : IDisposable
{
    private const string CorpusModel = "Sony ILCE-6400";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-profiles-{Guid.NewGuid():N}");

    public CameraProfileStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    // Profiles live in Camera\<model>\ and Adobe Standard\ subfolders, never at the top level, so a
    // scan that did not recurse would find nothing at all on a real machine.
    private string PlaceCorpus(string? relativeDir = null)
    {
        relativeDir ??= Path.Combine("Camera", "Sony ILCE-6400");
        string dir = Path.Combine(_root, relativeDir);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "sony-ilce6400-adobe-standard.dcp");
        File.Copy(DcpTestCorpus.SonyAdobeStandardPath(), path);
        return path;
    }

    private string PlaceDecoy()
    {
        string dir = Path.Combine(_root, "Camera", "Other Body");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "decoy.dcp");
        File.WriteAllBytes(path, DcpTestFixtures.WithNames("Adobe Standard", "NIKON CORPORATION NIKON Z 6"));
        return path;
    }

    private CameraProfileStore Scanned()
    {
        var store = new CameraProfileStore(new[] { _root });
        store.Scan();
        return store;
    }

    [Fact]
    public void Scan_FindsAProfileInASubfolder_ByMakeAndModel()
    {
        string path = PlaceCorpus();
        PlaceDecoy();

        var matches = Scanned().MatchesFor("Sony", "ILCE-6400");

        Assert.Equal(2, Scanned().All.Count);
        var match = Assert.Single(matches);
        Assert.Equal(path, match.Path);
        Assert.Equal(CorpusModel, match.UniqueCameraModel);
        Assert.Contains("Adobe Standard", match.ProfileName, StringComparison.OrdinalIgnoreCase);
    }

    // LibRaw reports "Sony" where the profile says "SONY", and both halves arrive with whatever
    // padding the file carried, so matching normalises case and surrounding whitespace.
    [Theory]
    [InlineData("Sony", "ILCE-6400")]
    [InlineData("SONY", "ilce-6400")]
    [InlineData("  sony  ", "  ILCE-6400  ")]
    [InlineData("Sony", "SONY ILCE-6400")]
    public void MatchesFor_IgnoresCaseAndSurroundingWhitespace(string make, string model)
    {
        PlaceCorpus();

        Assert.Single(Scanned().MatchesFor(make, model));
    }

    // Not an error and not a warning: it is what every raw file this version can open does today.
    [Fact]
    public void MatchesFor_ReturnsEmpty_ForABodyWithNoProfile()
    {
        PlaceCorpus();

        Assert.Empty(Scanned().MatchesFor("Nikon", "Z 6"));
    }

    [Fact]
    public void Scan_SkipsADirectoryThatDoesNotExist()
    {
        string missing = Path.Combine(_root, "no-such-directory");
        PlaceCorpus();

        var store = new CameraProfileStore(new[] { missing, _root });
        store.Scan();

        Assert.Single(store.MatchesFor("Sony", "ILCE-6400"));
    }

    [Fact]
    public void Load_ReturnsTheParsedProfile_ForAHashFromMatchesFor()
    {
        PlaceCorpus();
        var store = Scanned();
        var match = Assert.Single(store.MatchesFor("Sony", "ILCE-6400"));

        var profile = store.Load(match.ContentHash);

        Assert.NotNull(profile);
        Assert.Equal(CorpusModel, profile!.UniqueCameraModel);
        Assert.Equal(9, profile.ColorMatrix1.Length);
    }

    [Fact]
    public void Load_ReturnsNull_ForAnUnknownHash()
    {
        PlaceCorpus();

        Assert.Null(Scanned().Load("not-a-hash-this-store-ever-issued"));
    }

    // A corrupt profile beside a good one must cost only itself. The good profile is the presence
    // control: without it a scan that aborted on the first bad file would look identical to one that
    // skipped correctly.
    [Fact]
    public void Scan_SkipsACorruptFile_AndStillFindsTheGoodProfileBesideIt()
    {
        string dir = Path.GetDirectoryName(PlaceCorpus())!;
        File.WriteAllBytes(Path.Combine(dir, "corrupt.dcp"), DcpTestFixtures.Truncated());
        File.WriteAllBytes(Path.Combine(dir, "empty.dcp"), Array.Empty<byte>());
        File.WriteAllText(Path.Combine(dir, "not-a-profile.dcp"), "this is not a TIFF container");

        var store = Scanned();

        Assert.Single(store.MatchesFor("Sony", "ILCE-6400"));
        Assert.Equal(CorpusModel, store.All.Single().UniqueCameraModel);
    }

    [Fact]
    public void MatchesFor_PutsAdobeStandardFirst()
    {
        string dir = Path.GetDirectoryName(PlaceCorpus())!;
        // Camera Matching profiles sit in the same folder as Adobe Standard and match the same body,
        // and the folder lists alphabetically before it, so a store that did not sort would hand a
        // caller "Camera Clear" as the default rendering for this camera.
        File.WriteAllBytes(Path.Combine(dir, "camera-clear.dcp"), DcpTestFixtures.WithNames("Camera Clear", CorpusModel));

        var matches = Scanned().MatchesFor("Sony", "ILCE-6400");

        Assert.Equal(2, matches.Count);
        Assert.Contains("Adobe Standard", matches[0].ProfileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Camera Clear", matches[1].ProfileName);
        Assert.NotEqual(matches[0].ContentHash, matches[1].ContentHash);
    }

    // Yields the real profiles a root holds, then faults -- what a network share dropping mid-walk,
    // an unplugged external drive or an antivirus lock looks like from the enumerator. The
    // enumeration seam exists because that fault cannot be staged in a temp directory on demand.
    private static IEnumerable<string> FaultsPartWayThrough(string root)
    {
        foreach (string path in CameraProfileStore.EnumerateProfiles(root))
        {
            yield return path;
        }
        throw new IOException("The specified network name is no longer available.");
    }

    // ⚠ The half of the guard that is easy to write where it can never fire. Directory.EnumerateFiles
    // opens the ROOT's handle during the call but recurses lazily, so a try/catch around the call
    // alone still misses everything below the root -- which is exactly where a share drop or a lock
    // lands. A fault must cost its own root and no more: the profiles already indexed survive, and
    // later roots still run.
    [Fact]
    public void Scan_SurvivesAFaultPartWayThroughARoot_AndStillScansTheNextRoot()
    {
        PlaceCorpus();
        string second = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-profiles-{Guid.NewGuid():N}");
        Directory.CreateDirectory(second);
        try
        {
            File.WriteAllBytes(
                Path.Combine(second, "nikon.dcp"),
                DcpTestFixtures.WithNames("Adobe Standard", "NIKON CORPORATION NIKON Z 6")
            );

            var store = new CameraProfileStore(new[] { _root, second }, FaultsPartWayThrough);
            store.Scan();

            Assert.Single(store.MatchesFor("Sony", "ILCE-6400"));
            Assert.Single(store.MatchesFor("NIKON CORPORATION", "NIKON Z 6"));
        }
        finally
        {
            Directory.Delete(second, recursive: true);
        }
    }

    // The race the CALL-site guard exists for, staged deterministically: the root passes Scan's
    // existence check and is gone by the time the walk opens its handle. A temp directory cannot be
    // made to lose itself on cue, so the enumeration seam deletes it at exactly that moment.
    private static IEnumerable<string> VanishesBeforeTheWalk(string root)
    {
        Directory.Delete(root, recursive: true);
        return CameraProfileStore.EnumerateProfiles(root);
    }

    [Fact]
    public void Scan_SurvivesARootThatVanishesBetweenTheCheckAndTheWalk()
    {
        PlaceCorpus();

        var store = new CameraProfileStore(new[] { _root }, VanishesBeforeTheWalk);
        store.Scan();

        Assert.Empty(store.All);
    }

    // ⚠ Directory.EnumerateFiles is only PARTLY lazy, which is why Scan guards the call AND the
    // stepping. MEASURED here: the root's directory handle opens during the CALL, so a missing root
    // throws before anything is stepped. Only the recursion into subdirectories -- where a share drop
    // or a lock lands -- comes out of MoveNext. Reading this as fully lazy, and guarding only one of
    // the two, leaves the other propagating out of Scan.
    [Fact]
    public void TheProductionWalk_FaultsAtTheCall_ForAMissingRoot()
    {
        string missing = Path.Combine(_root, "no-such-directory");

        var fault = Assert.Throws<DirectoryNotFoundException>(() => CameraProfileStore.EnumerateProfiles(missing));

        Assert.IsAssignableFrom<IOException>(fault);
    }

    // A profile over the DcpBytes cap must be rejected on its LENGTH, before its bytes are read into
    // memory -- a cap checked only against a span already in memory protects nothing.
    [Fact]
    public void Scan_SkipsAFileOverTheByteCap_WithoutReadingIt()
    {
        PlaceCorpus();
        // A REAL profile padded past the cap, not an empty stub: a stub would be skipped for its
        // unreadable header whether the length check existed or not, and would prove nothing.
        string huge = Path.Combine(_root, "huge.dcp");
        File.Copy(DcpTestCorpus.SonyAdobeStandardPath(), huge);
        using (var f = new FileStream(huge, FileMode.Open, FileAccess.Write))
        {
            f.SetLength(FormatCaps.DcpBytes + 1);
        }

        var store = Scanned();

        Assert.Single(store.All);
        Assert.DoesNotContain(store.All, p => p.Path == huge);
    }

    /// <summary>
    /// THE REASON THE PERSISTED IDENTITY IS NOT THE INDEX KEY. The index key hashes path, length and
    /// last-write time, so merely touching a file changes it; a document carrying that key would report
    /// its profile missing after any touch and on any other machine, a failure indistinguishable from
    /// the profile genuinely being gone. Resolution therefore hashes the BYTES and must be blind to the
    /// timestamp -- which it is today only because it never consults the index. Nothing else would
    /// catch a future change that looked the hash up in <c>_byHash</c> first.
    /// </summary>
    [Fact]
    public void Resolve_IgnoresTheLastWriteTime_ThatTheIndexKeyDependsOn()
    {
        string path = PlaceCorpus();
        PlaceDecoy();
        var store = Scanned();
        byte[] bytes = File.ReadAllBytes(path);
        string contentSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        string indexKeyBefore = Assert.Single(store.All, e => e.Path == path).ContentHash;

        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddDays(7));

        // DISCRIMINATION and presence control in one: a store rescanned over the touched file issues a
        // DIFFERENT index key for the very same bytes, so the resolution below is genuinely insensitive
        // to what the index key depends on rather than the touch having done nothing.
        var rescanned = new CameraProfileStore(new[] { _root });
        rescanned.Scan();
        Assert.NotEqual(indexKeyBefore, Assert.Single(rescanned.All, e => e.Path == path).ContentHash);

        var selection = store.Resolve(contentSha256, bytes.LongLength, "Sony", "ILCE-6400");

        Assert.NotNull(selection);
        Assert.Equal(contentSha256, selection!.ContentSha256);
        Assert.Equal(CorpusModel, selection.Profile.UniqueCameraModel);
    }

    /// <summary>
    /// The length prefilter is what keeps a resolution off a machine's whole profile directory, and it
    /// must never widen into an identity of its own: a candidate of the right length and the wrong
    /// bytes is not the profile. Asserted against the decoy, which is a real indexed profile.
    /// </summary>
    [Fact]
    public void Resolve_RefusesAProfileWhoseBytesDoNotHash_EvenAtTheRightLength()
    {
        PlaceCorpus();
        string decoy = PlaceDecoy();
        var store = Scanned();
        long decoyLength = new FileInfo(decoy).Length;
        string wrongHash = new('f', 64);

        Assert.Null(store.Resolve(wrongHash, decoyLength, make: null, model: null));
        // PRESENCE CONTROL: the decoy's OWN hash at that same length does resolve, so the refusal above
        // is the hash compare and not the length filter having excluded everything.
        string decoyHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(decoy)));
        Assert.NotNull(store.Resolve(decoyHash, decoyLength, make: null, model: null));
    }

    /// <summary>
    /// The length filter is really applied, proven the only way it can be: at a length the wanted
    /// profile does not have, it is not found EVEN THOUGH ITS HASH MATCHES. Without the filter this
    /// resolves, which is what makes the assertion able to fail -- a test that merely asserted "a
    /// nonsense length finds nothing" would pass with the filter deleted, since the hash compare
    /// rejects everything anyway.
    ///
    /// <para>The consequence is worth naming: a recorded length that does not match the file is a
    /// profile that cannot be found. That is acceptable because the length is written from the same
    /// bytes the hash is taken over, so the two cannot disagree about a file this build selected.</para>
    /// </summary>
    [Fact]
    public void Resolve_WithTheWrongLength_FindsNothing_EvenThoughTheHashMatches()
    {
        string path = PlaceCorpus();
        PlaceDecoy();
        var store = Scanned();
        byte[] bytes = File.ReadAllBytes(path);
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));

        Assert.Null(store.Resolve(sha256, bytes.LongLength + 1, make: null, model: null));
        // PRESENCE CONTROL: the same hash at the RIGHT length resolves, so the miss above is the length
        // filter and nothing else about this store or this file.
        Assert.NotNull(store.Resolve(sha256, bytes.LongLength, make: null, model: null));
        // ... and so does the same hash with no length recorded at all, the older-file case.
        Assert.NotNull(store.Resolve(sha256, byteLength: null, make: null, model: null));
    }

    // Several decoys at the SAME recorded length, all under one folder -- what a real, large Adobe
    // install's length bucket looks like (Task 9: 226 real profiles share one length on a machine with
    // the full library installed). Distinguished only by a fixed-width UniqueCameraModel suffix, so
    // every decoy's encoded name length -- and so its FILE length -- is identical.
    private void PlaceSameLengthDecoys(int count)
    {
        string dir = Path.Combine(_root, "Camera", "Decoy Bodies");
        Directory.CreateDirectory(dir);
        for (int i = 0; i < count; i++)
        {
            string suffix = i.ToString(CultureInfo.InvariantCulture).PadLeft(3, '0');
            byte[] bytes = DcpTestFixtures.WithNames("Decoy Profile", $"Decoy Body {suffix}");
            File.WriteAllBytes(Path.Combine(dir, $"decoy-{suffix}.dcp"), bytes);
        }
    }

    // Comfortably over ParallelResolveMinCandidates rather than merely at it, and derived from the
    // constant rather than a hardcoded number, so a future retune of the threshold cannot silently
    // stop these two tests from exercising the parallel branch at all.
    private const int DecoyCount = CameraProfileStore.ParallelResolveMinCandidates + 2;

    /// <summary>
    /// Task 9: with no make or model to order by, <c>Resolve</c> searches a same-length bucket bigger
    /// than <see cref="CameraProfileStore.ParallelResolveMinCandidates"/> on the thread pool rather than
    /// one file at a time. This is the parallel path's own correctness proof: it must still find the ONE
    /// candidate whose bytes actually match, not any of its same-length siblings.
    /// </summary>
    [Fact]
    public void Resolve_FindsTheRightProfile_AmongManySameLengthCandidates()
    {
        PlaceSameLengthDecoys(DecoyCount);
        var store = Scanned();
        string targetSuffix = (DecoyCount / 2).ToString(CultureInfo.InvariantCulture).PadLeft(3, '0');
        var target = Assert.Single(store.All, e => e.UniqueCameraModel == $"Decoy Body {targetSuffix}");
        byte[] bytes = File.ReadAllBytes(target.Path);
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        // The bucket really is as big as the test's premise needs, not incidentally narrower, and
        // bigger than the threshold that switches Resolve onto the parallel branch.
        Assert.Equal(DecoyCount, store.All.Count(e => e.Length == target.Length));
        Assert.True(DecoyCount > CameraProfileStore.ParallelResolveMinCandidates);

        var selection = store.Resolve(sha256, target.Length, make: null, model: null);

        Assert.NotNull(selection);
        Assert.Equal($"Decoy Body {targetSuffix}", selection!.Profile.UniqueCameraModel);
        Assert.Equal(sha256, selection.ContentSha256);
    }

    /// <summary>
    /// The parallel path's miss side, paired with the hit above as its presence control: a hash that
    /// matches NONE of the same-length candidates must read and reject every one of them and return
    /// null, not stop early or throw. This is the shape Task 9 measured on the real machine (a 226-file
    /// bucket) made hermetic and deterministic -- what changed is only how many candidates share the
    /// length, not the mechanism a real miss exercises.
    /// </summary>
    [Fact]
    public void Resolve_ReturnsNull_AfterReadingEverySameLengthCandidate_OnAGenuineMiss()
    {
        PlaceSameLengthDecoys(DecoyCount);
        var store = Scanned();
        var one = store.All[0];
        Assert.Equal(DecoyCount, store.All.Count(e => e.Length == one.Length));
        // PRESENCE CONTROL FIRST: a real candidate's own hash, at the same length and among the same
        // same-length siblings, DOES resolve -- so the miss below is the hash compare failing for
        // every candidate, not the bucket being unreadable or empty.
        string ownHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(one.Path)));
        Assert.NotNull(store.Resolve(ownHash, one.Length, make: null, model: null));

        string foreignHash = new('7', 64);

        Assert.Null(store.Resolve(foreignHash, one.Length, make: null, model: null));
    }
}

// Built in memory, so it runs on every push where the corpus-backed class above does not.
public sealed class CameraProfileStoreCapTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-profile-caps-{Guid.NewGuid():N}");

    public CameraProfileStoreCapTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public void Over_cap_profile_is_skipped()
    {
        int entries = FormatCaps.DcpIfdEntries + 1;
        var overCap = new byte[8 + 2 + (12 * entries) + 4];
        "II"u8.CopyTo(overCap);
        BitConverter.TryWriteBytes(overCap.AsSpan(2), (ushort)0x4352);
        BitConverter.TryWriteBytes(overCap.AsSpan(4), 8u);
        BitConverter.TryWriteBytes(overCap.AsSpan(8), (ushort)entries);
        for (int i = 0; i < entries; i++)
            BitConverter.TryWriteBytes(overCap.AsSpan(10 + (12 * i)), (ushort)(0x8000 + i));

        var thrown = Assert.Throws<MalformedFileException>(() => DcpReader.Read(overCap));
        Assert.Contains($"declares {entries} IFD entries", thrown.Message, StringComparison.Ordinal);

        string dir = Path.Combine(_root, "Camera", "Bodies");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "over-cap.dcp"), overCap);
        File.WriteAllBytes(
            Path.Combine(dir, "good.dcp"),
            DcpTestFixtures.WithNames("Adobe Standard", "NIKON CORPORATION NIKON Z 6")
        );
        File.WriteAllBytes(Path.Combine(dir, "short.dcp"), EndsAtItsIfd("Short Profile", "Canon EOS R5"));

        var store = new CameraProfileStore(new[] { _root });
        store.Scan();

        string[] models = [.. store.All.Select(p => p.UniqueCameraModel).Order(StringComparer.Ordinal)];
        Assert.Equal(new[] { "Canon EOS R5", "NIKON CORPORATION NIKON Z 6" }, models);
        Assert.Equal("Short Profile", store.All.Single(p => p.UniqueCameraModel == "Canon EOS R5").ProfileName);
    }

    // The two ASCII values first, then IFD0 with no next-IFD field: the file ends where the entry table does.
    private static byte[] EndsAtItsIfd(string profileName, string uniqueCameraModel)
    {
        byte[] name = [.. System.Text.Encoding.ASCII.GetBytes(profileName), 0];
        byte[] model = [.. System.Text.Encoding.ASCII.GetBytes(uniqueCameraModel), 0];
        int modelAt = 8 + name.Length;
        int ifdAt = (modelAt + model.Length + 1) & ~1;
        var bytes = new byte[ifdAt + 2 + 24];
        "II"u8.CopyTo(bytes);
        BitConverter.TryWriteBytes(bytes.AsSpan(2), (ushort)0x4352);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), (uint)ifdAt);
        name.CopyTo(bytes, 8);
        model.CopyTo(bytes, modelAt);
        BitConverter.TryWriteBytes(bytes.AsSpan(ifdAt), (ushort)2);
        (ushort Tag, byte[] Value, int At)[] entries = [(0xC614, model, modelAt), (0xC6F8, name, 8)];
        for (int i = 0; i < entries.Length; i++)
        {
            int at = ifdAt + 2 + (12 * i);
            BitConverter.TryWriteBytes(bytes.AsSpan(at), entries[i].Tag);
            BitConverter.TryWriteBytes(bytes.AsSpan(at + 2), (ushort)2);
            BitConverter.TryWriteBytes(bytes.AsSpan(at + 4), (uint)entries[i].Value.Length);
            BitConverter.TryWriteBytes(bytes.AsSpan(at + 8), (uint)entries[i].At);
        }

        return bytes;
    }
}
