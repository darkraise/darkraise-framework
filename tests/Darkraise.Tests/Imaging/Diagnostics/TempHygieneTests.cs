using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Diagnostics;

/// <summary>
/// Guards <see cref="TempHygiene.Sweep"/>. The sweep deletes recursively, which is the
/// destructive-file-operation class this project guards everywhere else (see
/// <c>Darkfoto.App.Tests.Diagnostics.RecoveryRootDeletionGuardTests</c> for the same concern applied to the
/// GuiVerify recovery root), so the cases that matter most here are the ones asserting what must SURVIVE:
/// an unrelated entry, a hand-named one, a live one younger than the age bar, a preserved recovery root,
/// and the harness's own evidence. Every test drives an injected root rather than the real <c>%TEMP%</c>,
/// so a bug in the sweep cannot reach the developer's own machine through this suite.
/// </summary>
public sealed class TempHygieneTests : IDisposable
{
    private static readonly TimeSpan Bar = TimeSpan.FromHours(24);
    private static readonly TimeSpan EvidenceBar = TimeSpan.FromDays(14);

    /// <summary>The cases below were written for darkfoto's names, so they sweep with darkfoto's options.</summary>
    private static readonly TempHygieneOptions DarkfotoShaped = new()
    {
        ApplicationName = "darkfoto",
        ExtraPrefixes = ["df"],
        Containers =
        [
            "darkfoto-test-recovery",
            "darkfoto-guiverify-recovery",
            "darkfoto-preset-tests",
            "darkfoto-preset-seed",
            "darkfoto-recovery-guard-test",
        ],
        EvidencePrefix = "darkfoto-guiverify-",
    };

    private readonly DateTimeOffset _now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A private stand-in for <c>%TEMP%</c>, so no test here can touch the real one.</summary>
    private readonly string _root = Directory.CreateTempSubdirectory("darkraise-imaging-temphygiene-tests-").FullName;

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        // Both, not just IOException, matching DevelopPresetStoreTests' own note: a recursive delete on
        // Windows can also throw UnauthorizedAccessException (v0.23 finding 7). Do not narrow it.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private int Sweep(string? protectedPath = null) =>
        TempHygiene.Sweep(_root, Bar, EvidenceBar, _now, protectedPath, DarkfotoShaped);

    private string Dir(string name, TimeSpan age)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        Directory.SetLastWriteTimeUtc(path, (_now - age).UtcDateTime);
        return path;
    }

    private string File_(string name, TimeSpan age)
    {
        string path = Path.Combine(_root, name);
        System.IO.File.WriteAllText(path, "leaked");
        System.IO.File.SetLastWriteTimeUtc(path, (_now - age).UtcDateTime);
        return path;
    }

    private static string Guid32() => Guid.NewGuid().ToString("N");

    // ---- what must be removed ------------------------------------------------------------------

    [Fact]
    public void StaleOwnedDirectory_IsDeleted()
    {
        string shell = Dir("darkfoto-shell-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        string rawReopen = Dir("df-rawreopen-" + Guid32(), TimeSpan.FromDays(3));

        int removed = Sweep();

        Assert.False(Directory.Exists(shell), "a stale darkfoto-shell-* directory should be swept");
        Assert.False(Directory.Exists(rawReopen), "a stale df-rawreopen-* directory should be swept");
        Assert.Equal(2, removed);
    }

    /// <summary>
    /// Not every leak is a directory: <c>TabSwitchBenchRow</c> leaves a <c>df-tabswitch-*.marks</c> file and
    /// <c>RecoveryPromptCheck</c> a <c>darkfoto-guiverify-recovery-*.dfp</c> one, both directly in
    /// <c>%TEMP%</c>.
    /// </summary>
    [Fact]
    public void StaleOwnedFile_IsDeleted()
    {
        string marks = File_("df-tabswitch-" + Guid32() + ".marks", TimeSpan.FromDays(3));

        int removed = Sweep();

        Assert.False(System.IO.File.Exists(marks));
        Assert.Equal(1, removed);
    }

    [Fact]
    public void StaleDirectory_IsDeletedWithItsContents()
    {
        string dir = Dir("darkfoto-shell-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        System.IO.File.WriteAllText(Path.Combine(dir, "settings.json"), "{}");
        Directory.SetLastWriteTimeUtc(dir, (_now - TimeSpan.FromDays(3)).UtcDateTime);

        Sweep();

        Assert.False(Directory.Exists(dir), "the sweep is recursive — a non-empty leak still goes");
    }

    /// <summary>
    /// One row per generated shape the repo writes into the temp root, so a producer that stops being
    /// recognised fails here rather than silently accumulating again.
    /// </summary>
    [Theory]
    [InlineData("darkfoto-shell-zw4o2kbp.owb", false)] // ShellComposition: Path.GetRandomFileName
    [InlineData("df-welcome-yhhi2j51.ftl", false)] // every CreateTempSubdirectory caller
    [InlineData("df-rawreopen-3f2b9c1d4e5a4b6c8d7e9f0a1b2c3d4e", false)] // Guid "N"
    [InlineData("df-x-3f2b9c1d-4e5a-4b6c-8d7e-9f0a1b2c3d4e", false)] // Guid's default format
    [InlineData("df-3f2b9c1d4e5a4b6c8d7e9f0a1b2c3d4e.png", true)] // PlaceFileCommandTests
    [InlineData("darkfoto-develop-3f2b9c1d4e5a4b6c8d7e9f0a1b2c3d4e.dfp", true)] // DevelopTestHarness
    [InlineData("df-crash-inline-3f2b9c1d4e5a4b6c8d7e9f0a1b2c3d4e.session.json", true)] // CrashRecoveryTests
    [InlineData("darkfoto-guiverify-recovery-3f2b9c1d4e5a4b6c8d7e9f0a1b2c3d4e.dfp", true)] // scratch, not evidence
    [InlineData("darkfoto-scratch-3f2b9c1d4e5a.dat", true)] // ScratchFile: a 12-hex session id
    public void EveryGeneratedShapeTheRepoWrites_IsCollected(string name, bool isFile)
    {
        string path = isFile ? File_(name, TimeSpan.FromDays(3)) : Dir(name, TimeSpan.FromDays(3));

        int removed = Sweep();

        Assert.False(Path.Exists(path), name + " should be swept");
        Assert.Equal(1, removed);
    }

    // ---- what must SURVIVE (the half that matters) ---------------------------------------------

    /// <summary>
    /// The regression this file exists to guard. Anything the sweep does not positively recognise as
    /// darkfoto's own is not darkfoto's to delete, however old it is.
    /// </summary>
    [Fact]
    public void UnrelatedEntries_AreLeftAlone()
    {
        string other = Dir("some-other-tool-cache", TimeSpan.FromDays(400));
        string vsPayload = Dir("ptxuiegt.b1k", TimeSpan.FromDays(400));
        string looksClose = Dir("darkfotoish-not-ours", TimeSpan.FromDays(400));
        string file = File_("unrelated.log", TimeSpan.FromDays(400));

        int removed = Sweep();

        Assert.True(Directory.Exists(other), "an unrelated directory must survive");
        Assert.True(
            Directory.Exists(vsPayload),
            "the Visual Studio installer's own random-named payload directories must survive — they are "
                + "the bulk of %TEMP% on a dev box and none of darkfoto's business"
        );
        Assert.True(Directory.Exists(looksClose), "prefix matching must be anchored: 'darkfotoish-' is not 'darkfoto-'");
        Assert.True(System.IO.File.Exists(file), "an unrelated file must survive");
        Assert.Equal(0, removed);
    }

    /// <summary>
    /// The project's name is not proof of ownership. A person who unpacks a corpus into
    /// <c>%TEMP%\df-dcp-samples</c> or exports renders to <c>%TEMP%\darkfoto-exports</c> produces a name
    /// with the prefix and nothing generated behind it; only the generated tail says darkfoto wrote it.
    /// </summary>
    [Fact]
    public void HandNamedEntries_AreLeftAlone()
    {
        string exports = Dir("darkfoto-exports", TimeSpan.FromDays(400));
        string notes = Dir("df-notes", TimeSpan.FromDays(400));
        string samples = Dir("df-dcp-samples", TimeSpan.FromDays(400));
        string backup = Dir("darkfoto-backup2024", TimeSpan.FromDays(400));
        string notesFile = File_("df-notes.txt", TimeSpan.FromDays(400));

        int removed = Sweep();

        Assert.True(Directory.Exists(exports), "a hand-named darkfoto-exports must survive");
        Assert.True(Directory.Exists(notes), "a hand-named df-notes must survive");
        Assert.True(Directory.Exists(samples), "a hand-named df-dcp-samples must survive");
        Assert.True(Directory.Exists(backup), "a hand-named darkfoto-backup2024 must survive");
        Assert.True(System.IO.File.Exists(notesFile), "a hand-named df-notes.txt must survive");
        Assert.Equal(0, removed);
    }

    [Fact]
    public void FreshOwnedEntries_AreLeftAlone()
    {
        string live = Dir("darkfoto-shell-" + Path.GetRandomFileName(), TimeSpan.FromMinutes(5));
        string justUnder = Dir("df-ghost-" + Path.GetRandomFileName(), Bar - TimeSpan.FromMinutes(1));

        int removed = Sweep();

        Assert.True(Directory.Exists(live), "a directory a concurrently running test process may still be using must survive");
        Assert.True(Directory.Exists(justUnder), "the age bar is a floor, not a rounding target");
        Assert.Equal(0, removed);
    }

    // ---- evidence ------------------------------------------------------------------------------

    /// <summary>
    /// <c>RunTranscript</c> and <c>CanvasSampling.DumpForDiagnosis</c> write the only record a standalone
    /// GuiVerify run leaves. A Friday-evening failure must still be there on Monday, after every test
    /// assembly has swept in between.
    /// </summary>
    [Fact]
    public void Evidence_OutlivesTheScratchBar()
    {
        string transcript = File_("darkfoto-guiverify-run-20260904-180000-000-1234.log", TimeSpan.FromDays(3));
        string capture = File_("darkfoto-guiverify-pan-moves-the-picture-20260904-180000-000.png", TimeSpan.FromDays(3));

        int removed = Sweep();

        Assert.True(System.IO.File.Exists(transcript), "a 3-day-old transcript must survive");
        Assert.True(System.IO.File.Exists(capture), "a 3-day-old failure capture must survive");
        Assert.Equal(0, removed);
    }

    [Fact]
    public void StaleEvidence_IsDeletedAfterItsOwnBar()
    {
        string transcript = File_("darkfoto-guiverify-run-20260801-180000-000-1234.log", TimeSpan.FromDays(15));
        string capture = File_("darkfoto-guiverify-pan-moves-the-picture-20260801-180000-000.png", TimeSpan.FromDays(15));

        int removed = Sweep();

        Assert.False(System.IO.File.Exists(transcript), "evidence is retained, not kept forever");
        Assert.False(System.IO.File.Exists(capture));
        Assert.Equal(2, removed);
    }

    // ---- the recovery root ---------------------------------------------------------------------

    /// <summary>
    /// <c>DARKFOTO_RECOVERY_ROOT</c> is how a developer preserves a crash reproduction, and the natural
    /// place to preserve one is where it landed: a per-run child of a container. NTFS refreshes a
    /// directory's write time only when its direct children change, so a root in daily use looks stale
    /// within a day while the engine writes deeper inside it. Same contract as
    /// <c>RecoveryRootDeletionGuardTests.PreSetRoot_IsLeftAlone</c>.
    /// </summary>
    [Fact]
    public void PreservedRecoveryRoot_Survives()
    {
        string container = Path.Combine(_root, "darkfoto-test-recovery");
        string preserved = Path.Combine(container, Guid32());
        string sibling = Path.Combine(container, Guid32());
        Directory.CreateDirectory(preserved);
        Directory.CreateDirectory(sibling);
        Directory.SetLastWriteTimeUtc(preserved, (_now - TimeSpan.FromDays(3)).UtcDateTime);
        Directory.SetLastWriteTimeUtc(sibling, (_now - TimeSpan.FromDays(3)).UtcDateTime);

        int removed = Sweep(protectedPath: preserved);

        Assert.True(Directory.Exists(preserved), "the preserved recovery root must survive, however stale it looks");
        Assert.False(Directory.Exists(sibling), "protection is per path, not per container: a stale sibling still goes");
        Assert.True(Directory.Exists(container));
        Assert.Equal(1, removed);
    }

    [Fact]
    public void EntryContainingTheRecoveryRoot_Survives()
    {
        string shell = Dir("darkfoto-shell-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        string deeper = Path.Combine(shell, "recovery", "session");

        int removed = Sweep(protectedPath: deeper);

        Assert.True(Directory.Exists(shell), "an entry with the recovery root somewhere beneath it must survive");
        Assert.Equal(0, removed);
    }

    [Fact]
    public void EverythingUnderTheRecoveryRoot_Survives()
    {
        string shell = Dir("darkfoto-shell-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        string emptyContainer = Dir("darkfoto-preset-seed", TimeSpan.FromDays(400));

        int removed = Sweep(protectedPath: _root);

        Assert.True(Directory.Exists(shell));
        Assert.True(Directory.Exists(emptyContainer), "an emptied container under the recovery root is not removed either");
        Assert.Equal(0, removed);
    }

    // ---- containers ----------------------------------------------------------------------------

    /// <summary>
    /// <c>darkfoto-test-recovery</c> and its four siblings are SHARED, fixed-name parents whose per-run
    /// GUID children are the actual artifacts. Ageing the parent would be wrong twice over: its write time
    /// refreshes every time a new run adds a child, so it would almost never pass the bar, and deleting it
    /// when it did would take live children with it.
    /// </summary>
    [Fact]
    public void Container_IsSweptByItsChildrenNotItself()
    {
        string container = Path.Combine(_root, "darkfoto-test-recovery");
        Directory.CreateDirectory(container);
        string stale = Path.Combine(container, Guid32());
        string live = Path.Combine(container, Guid32());
        Directory.CreateDirectory(stale);
        Directory.CreateDirectory(live);
        Directory.SetLastWriteTimeUtc(stale, (_now - TimeSpan.FromDays(3)).UtcDateTime);
        Directory.SetLastWriteTimeUtc(live, (_now - TimeSpan.FromMinutes(2)).UtcDateTime);
        // The container itself looks ancient; it must still not be judged on its own age.
        Directory.SetLastWriteTimeUtc(container, (_now - TimeSpan.FromDays(400)).UtcDateTime);

        int removed = Sweep();

        Assert.False(Directory.Exists(stale), "a stale per-run recovery root should be swept");
        Assert.True(
            Directory.Exists(live),
            "a recovery root a live test process is using must survive, however old its parent looks"
        );
        Assert.True(Directory.Exists(container), "the container stays while it still has a child");
        Assert.Equal(1, removed);
    }

    [Fact]
    public void EmptiedContainer_IsRemoved()
    {
        string container = Path.Combine(_root, "darkfoto-guiverify-recovery");
        Directory.CreateDirectory(container);
        string stale = Path.Combine(container, Guid32());
        Directory.CreateDirectory(stale);
        Directory.SetLastWriteTimeUtc(stale, (_now - TimeSpan.FromDays(3)).UtcDateTime);

        Sweep();

        Assert.False(
            Directory.Exists(container),
            "an emptied container leaves nothing behind — otherwise the sweep trades every stale per-run "
                + "directory for a permanent parent"
        );
    }

    // ---- the root itself -----------------------------------------------------------------------

    /// <summary>
    /// <see cref="Path.GetTempPath"/> falls back to the user profile, then the Windows directory, when
    /// neither <c>TMP</c> nor <c>TEMP</c> is set — a stripped environment, a service account, a scheduled
    /// task — and a recursive delete must never run over either. The wiring in
    /// <see cref="TempHygiene.SweepInBackground"/> cannot be driven from a test; its predicate can.
    /// </summary>
    [Fact]
    public void NonTempRoot_IsRefused()
    {
        string profile = Path.Combine(_root, "someone");
        string windows = Path.Combine(_root, "Windows");
        string temp = Path.Combine(_root, "AppData", "Local", "Temp") + Path.DirectorySeparatorChar;
        string tmp = Path.Combine(_root, "tmp");
        string session = Path.Combine(_root, "AppData", "Local", "Temp", "2");

        Assert.False(TempHygiene.IsTempRoot(profile, []), "the user-profile fallback must be refused");
        Assert.False(TempHygiene.IsTempRoot(windows, []), "the Windows-directory fallback must be refused");
        Assert.True(TempHygiene.IsTempRoot(temp, []), "a root whose leaf is Temp is the ordinary case");
        Assert.True(TempHygiene.IsTempRoot(tmp, []), "and so is /tmp");
        Assert.True(TempHygiene.IsTempRoot(session, [session]), "a per-session Temp\\2 is fine when TMP or TEMP names it");
        Assert.False(
            TempHygiene.IsTempRoot(profile, [Path.Combine(_root, "elsewhere"), null, ""]),
            "a declared temp path somewhere else does not license the profile"
        );
    }

    // ---- robustness ----------------------------------------------------------------------------

    [Fact]
    public void MissingRoot_IsNotAnError()
    {
        int removed = TempHygiene.Sweep(
            Path.Combine(_root, "no-such-directory"),
            Bar,
            EvidenceBar,
            _now,
            options: DarkfotoShaped
        );

        Assert.Equal(0, removed);
    }

    /// <summary>
    /// A locked entry must not abort the pass: the sweep runs from a module initializer, so throwing here
    /// would take down every test in the assembly over a directory some other process happens to hold.
    /// </summary>
    [Fact]
    public void LockedEntry_DoesNotStopTheSweep()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "an open handle blocks deletion only on Windows; elsewhere this test's premise does not hold"
        );

        string locked = Dir("df-locked-" + Guid32(), TimeSpan.FromDays(3));
        string other = Dir("df-sweepable-" + Guid32(), TimeSpan.FromDays(3));

        using (var hold = new FileStream(Path.Combine(locked, "held.bin"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Directory.SetLastWriteTimeUtc(locked, (_now - TimeSpan.FromDays(3)).UtcDateTime);

            int removed = Sweep();

            Assert.True(Directory.Exists(locked), "the held directory cannot be deleted yet");
            Assert.False(Directory.Exists(other), "...but the rest of the pass still runs");
            Assert.Equal(1, removed);
        }
    }

    /// <summary>
    /// A production engine whose <c>ScratchDirectory</c> is left at its default writes
    /// <c>darkfoto-scratch-&lt;session&gt;.dat</c> straight into <c>%TEMP%</c>, inside this sweep's match
    /// set. It survives only because <c>ScratchFile</c> holds it <c>FileShare.None</c>, so this pins that
    /// open mode: relax it and a session idle for a day loses its scratch to a sweep. The second half
    /// proves the name really is in the match set, so the first half cannot pass by not being recognised.
    /// </summary>
    [Fact]
    public async Task LiveEngineScratchFile_SurvivesHoweverStaleItLooks()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Unix unlinks an open file, so an exclusive handle cannot keep it");
        await using var runtime = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                ApplicationName = "darkfoto",
                ScratchDirectory = _root,
                WorkerThreads = 1,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(_root, "recovery") },
            }
        );
        string scratch = runtime.Scratch.FilePath;
        Assert.Equal(_root, Path.GetDirectoryName(scratch));

        int removed = TempHygiene.Sweep(
            _root,
            Bar,
            EvidenceBar,
            DateTimeOffset.UtcNow + TimeSpan.FromDays(400),
            options: DarkfotoShaped
        );

        Assert.True(
            System.IO.File.Exists(scratch),
            "a live engine's scratch file must survive the sweep, however stale it looks"
        );
        Assert.Equal(0, removed);

        await runtime.DisposeAsync();
        System.IO.File.WriteAllText(scratch, "dead");
        System.IO.File.SetLastWriteTimeUtc(scratch, (_now - TimeSpan.FromDays(3)).UtcDateTime);

        Assert.Equal(1, Sweep());
        Assert.False(System.IO.File.Exists(scratch), "the same name, no longer held, is collected");
    }

    [Fact]
    public void TheDefaultOptions_CollectTheDefaultNamesLeftovers()
    {
        string dir = Dir("darkraise-imaging-rt-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        string scratch = File_("darkraise-imaging-scratch-3f2b9c1d4e5a.dat", TimeSpan.FromDays(3));
        string container = Dir("darkraise-imaging-test-recovery", TimeSpan.FromDays(400));
        string child = Path.Combine(container, Guid32());
        Directory.CreateDirectory(child);
        Directory.SetLastWriteTimeUtc(child, (_now - TimeSpan.FromDays(3)).UtcDateTime);

        int removed = TempHygiene.Sweep(_root, Bar, EvidenceBar, _now);

        Assert.False(Directory.Exists(dir), "a stale darkraise-imaging-* directory should be swept");
        Assert.False(System.IO.File.Exists(scratch), "a stale default-named scratch file should be swept");
        Assert.False(Directory.Exists(child), "a stale child of a default container should be swept");
        Assert.Equal(3, removed);
    }

    [Fact]
    public void EachOwner_LeavesTheOthersLeftoversAlone()
    {
        string darkfotos = Dir("darkfoto-shell-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        string defaults = Dir("darkraise-imaging-rt-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));

        TempHygiene.Sweep(_root, Bar, EvidenceBar, _now, options: DarkfotoShaped);
        Assert.False(Directory.Exists(darkfotos), "darkfoto's options should sweep darkfoto's names");
        Assert.True(Directory.Exists(defaults), "darkfoto's options must not sweep the default name's");

        string darkfotosAgain = Dir("darkfoto-shell-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        TempHygiene.Sweep(_root, Bar, EvidenceBar, _now);
        Assert.False(Directory.Exists(defaults), "the default options should sweep the default name's");
        Assert.True(Directory.Exists(darkfotosAgain), "the default options must not sweep darkfoto's names");
    }

    [Fact]
    public void WithNoEvidencePrefix_ATimestampedLogIsOrdinaryScratch()
    {
        string log = File_("darkraise-imaging-run-20260904-180000-000-1234.log", TimeSpan.FromDays(3));

        Assert.Equal(1, TempHygiene.Sweep(_root, Bar, EvidenceBar, _now));
        Assert.False(System.IO.File.Exists(log));
    }
}
