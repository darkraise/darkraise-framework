# Closeout plan 5: engine, core, tooling and CI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Resolve every engine, core, automation, tooling, docs and CI item of the framework closeout (spec Part C, section 7, with the section 3 promotions) the closeout plan 1 review minors (closeout register rows 13 to 21) and the findings filed as closeout rows 26 to 29: fix the defects test-first, close the test gaps and tidy items, and write every item's outcome into the registers.

**Architecture:** Each task is local: one fix, one test file or one tidy family. The only cross-task name is the engine's new `TextBackendUnavailableException` (Task 3), which the editor then matches by type (Task 4). The last task maps each triage ID to its task's commit and writes the rulings into the imaging-programme, imaging-step4, cross-platform and closeout registers.

**Tech Stack:** .NET 10, C# latest, the core library `Darkraise` (portable `net10.0`), `Darkraise.Win32UI`, `Darkraise.Imaging.Editor`, xUnit v3 on Microsoft Testing Platform, GitHub Actions, Bash (`tools/test.sh`), `csharpier`.

**Spec:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repo's standing rule (`CLAUDE.md`, "Plans are executed subagent-driven") and spec section 13 execute every closeout plan subagent-driven; no task of 29 is heavy.

**Parallelism:** sequential — the spec's execution strategy is sequential: `tools/test.sh` and `tools/capture.sh` kill every darkraise process started since their run began and shut the shared build servers down (`tools/lib.sh`), so two tasks running at once would kill each other's runs; several tasks also edit the same test files in turn (`IoErrorsTests.cs`, `PngEncoderTests.cs`, `DfpWriterTests.cs`, `HardwareFingerprintTests.cs` before Task 24 deletes their `[Portable]` lines).

## Global Constraints

- `Darkraise` (core, the image engine included) targets `net10.0` and stays portable: no native import (`CorePortabilityTests`), CA1416 is an error, and its portable tests also run on Ubuntu and macOS in CI (`.github/workflows/portable-tests.yml`). Win32UI, the editor and the benchmarks target `net10.0-windows`.
- `TreatWarningsAsErrors` with `AnalysisLevel=latest-recommended` is on in `Darkraise`, `Darkraise.Win32UI`, `Darkraise.Imaging.Editor`, `Darkraise.Imaging.Benchmarks` and its runner: a task adds no warning and suppresses none.
- No test creates a real window or popup HWND (`CLAUDE.md`, Testing and Build Gotchas). Theme tests carry `[Collection("ThemeManager")]`.
- A tidy task changes no production behaviour and no assertion's meaning, and is committed on its own, never with a behaviour change (spec section 4).
- A test gap whose behaviour already holds on master is shown red against the deliberate one-line fault its task names, and the fault is reverted before the commit (spec goal 3). A defect's test fails before its fix and passes after it (spec goal 2).
- Files: a task edits only the files its **Files:** block names. No file in `../darkfoto` or `../darkraise-modder` is edited (spec section 1 non-goals): darkfoto and modder items stay deferred for sessions in those repositories.
- Build and test only through `tools/build.sh` and `tools/test.sh` (they shut the build servers down and kill leftover test processes); any raw `dotnet` command or test executable run is followed by `dotnet build-server shutdown`. `tools/test.sh` runs core and win32ui in Debug and the editor in Release, one namespace per process.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI, not `dotnet csharpier`) before committing.
- Execution runs on the branch `closeout-engine-core`, cut from `master` before Task 1. Before Task 1 the controller runs `git switch -c closeout-engine-core master` in this checkout (an in-place branch, not a worktree: the modder builds against this checkout, `CLAUDE.md`) and confirms `git rev-parse --abbrev-ref HEAD` prints `closeout-engine-core`. Task 29 reads `git log master..HEAD`, so no task commits on `master`.
- Commits are local, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period), one per task, no push. Each task's commit step has exactly one `git commit -m "<subject>"` line, which Task 29 looks up by subject, except Task 25, whose two alternative lines are explained in Contracts; a second `-m` on the same line carries a body where a task says so. Files under `docs/superpowers/` are git-ignored: add them with `git add -f`.
- Every task's `**Triage:**` line lists the IDs it discharges one by one (never as a range), IDs only. Closeout register rows have no triage ID, so they are written `CR-<row>` (for example `CR-13`). Task 29 maps each ID to that task's commit.
- Comments explain why, never what; existing comments stay unless the code they describe changes.

## Contracts

- **`TextBackendUnavailableException`** (Task 3; thrown by `Document.BeginTextEdit`; caught by type in Task 4; named in Task 28's CHANGELOG entry) — new file `src/Darkraise/Imaging/Text/TextBackendUnavailableException.cs`, namespace `Darkraise.Imaging.Text`:

  ```csharp
  public sealed class TextBackendUnavailableException : NotSupportedException
  {
      public TextBackendUnavailableException()
          : base("Text editing needs a text backend; set EngineOptions.Text.") { }

      public TextBackendUnavailableException(string message)
          : base(message) { }
  }
  ```

  The default message is the exact text the engine threw before, so `NoTextBackendTests` and `DocumentTextPortTests` keep their message assertions.
- **Task 29's inputs:** the plan's first line starts `# Closeout plan 5`; every `**Triage:**` line and every `git commit -m` subject as written in this plan. Task 17's and Task 14's commit bodies record their fault results, which Task 29 cites by commit. Task 25 has two alternative commit lines (`fix(imaging): align point text about its anchor` when its test was red, `test(imaging): pin point-text alignment` when it was not); exactly one is in the log, and Task 29 writes closeout row 26 from whichever it finds.

## Assumptions (evidence)

- Owner rulings 2026-10-19, which override the spec where they conflict: (1) "Resolve all items you can resolve": every item ends fixed with a test, closed with a written reason, or deferred with a reason naming its blocker. (2) Checks that depend on the owner's own look are done by driving the Win32UI Demo where a capture cannot reach them; Part C has no visual change and no such check. (3) Master is fast-forwarded by the controller after each plan's clean final review; this plan runs on its own in-place branch. (4) XP-9, XP-10 and XP-11 are follow-on specs, in no plan.
- Part C's set (spec section 7, "all engine, core, automation, tooling, docs and CI items with disposition test-gap or tidy"): the IP, IS4 and XP items of triage D that closeout plan 2 did not take, plan 2's handover list (XP-92-1, XP-92-3, XP-92-7, XP-157-1, XP-20-2, XP-34-2, XP-34-3, XP-118-m1, XP-118-m3, XP-118-d1, XP-136-m1; plan 2 Task 48 table), the XP "tests"-area items that pin engine, core or automation code, and every close item of those rows. ER-prefixed items whose area is engine, docs or tooling (ER-T19-1, ER-T25-4, ER-T55-1, ER-FR-05 and the ER close items) belong to Part B, because spec section 6.2 gives Part B "all items with an ER prefix", and closeout plan 4 writes their followups-note lines; PC items are Part A's (done); ERR-55 and ERR-56 are Parts B and E.
- Other closeout plans touch files this plan edits, and plans 3 and 4 run before this one: the implementer re-reads each file before editing, since lines may have moved. Plan 4 (editor) may touch `src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs` (Task 4, XP-35-2), `Ports/DocumentTextAdapters.cs`, `Ports/TextPorts.cs`, `Ports/ExportServiceAdapter.cs` (Task 21), `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentTextPort.cs` and `tests/Darkraise.Imaging.Editor.Tests/Tools/TypeToolControllerTests.cs`; plans 3 and 4 may touch the canvas analysis path (`Canvas/ViewportFramePump.cs`, `Canvas/FrameAnalysisWorker.cs`, `FrameAnalysisDeliveryTests.cs`; Tasks 9 to 11), `CHANGELOG.md` (Task 28) and `tools/` scripts (Task 6; plan 4 adds `tools/drive.ps1`); plans 6 and 7 own cross-platform rows 151 and 48, which Task 29 leaves alone. Plan 2 (merged) wrote cross-platform rows 20, 34, 92, 118, 136 and 157, whose notes Task 29 extends rather than replaces.
- Every red step's expected failure was reasoned from the source at master `1f2cacb0` (2026-10-19), not run: no task was built or run during planning, because other plans were drafted at the same time. A task whose red step does not fail as stated stops and reports, rather than adjusting the test to fail.
- XP-59: errno EDQUOT is 122 on Linux and 69 on macOS and the BSDs (triage D evidence; Linux `asm-generic/errno.h`, macOS and FreeBSD `sys/errno.h`); on Unix .NET gives an `IOException` the raw errno as its HResult (`src/Darkraise/Imaging/Formats/IoErrors.cs:17-19`). On Linux 69 is ESRMNT and on macOS 122 is unused, so each value is read only on its own platform.
- IS4-6: the runner is an executable nothing references, and the one test project that references the benchmark library is `Darkraise.Win32UI.Tests` (`tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj:29`), so the argument reading moves into the library as `HarnessArguments` where a test can reach it. darkfoto's `dfverify` references the library; adding a public type breaks nothing there.
- XP-35-2: no darkfoto code matches the refusal's message or uses `FakeDocumentTextPort.RefuseNewWith` (`rg "EngineOptions.Text|RefuseNewWith" ../darkfoto --glob '*.cs'`, 2026-10-19, no hits), and `Document.BeginTextEdit` is the only place the engine throws it (`src/Darkraise/Imaging/Documents/Document.cs:1206`). Deriving from `NotSupportedException` keeps every host that already catches that type working (spec section 3).
- XP-21-1: the portable job runs the test DLL directly, not `tools/test.sh`, so `--timeout 3600` becomes the Microsoft Testing Platform option `--timeout 3600s`. unverified — Task 5 verifies the option and its format on the local test executable before editing the workflow.
- XP-157-1: the test platform prints each skipped test as `skipped <name> (<duration>)` with its reason on the next indented line, in the default output mode (`.superpowers/run/test-editor-20261019-104129.log:3456-3457`), so `tools/test.sh` can name skips without `--output Detailed`. `GC.GetTotalMemory` counts every thread's allocations, which is why the parked leak test flaked beside the parallel suite (`tests/Darkraise.Win32UI.Tests/ContainerDisposalTests.cs:110-138`); its sibling tests already use weak references.
- XP-120-m1: whether .NET's `ZLibStream` itself rejects a wrong Adler-32 trailer, before `PngChunkReader.EndsWithAdler32Of` sees the output, is unverified — Task 14 finds out with two ordered faults and records which layer rejects it.
- XP-51-3: whether WIC reports a PNG's `eXIf` and XMP `iTXt` as the bytes the file holds is unverified — Task 18 probes it first and takes one of two written branches. `WicMetadata.ReadOrientation` queries only `/app1/ifd/{ushort=274}` and `/ifd/{ushort=274}` (`src/Darkraise.Win32UI/Imaging/Wic/WicMetadata.cs:30-31`), so for a PNG both decoders are expected to report orientation 1.
- XP-92-1 changes what `Coord.ToString` returns under a culture whose decimal separator is not a point, so it is committed as a fix, not a tidy item, although triage filed it as tidy; nothing parses the result (triage evidence).
- XP-95-1 is deferred, not built: `Darkraise.Imaging.Testing.RectI` is public and darkfoto's `dfverify` uses it through `ImageCompareResult` (cross-platform row 95), so the rename needs a darkfoto edit in the same step, which spec section 1 keeps out of this repository's plans. XP-126-m2's using alias is done here regardless.
- XP-95-4 is deferred, not built: the two `.dcp` files are Adobe's profile, whose redistribution terms are unconfirmed, and the README says to replace both before either repository becomes public (`tests/assets/verification/corpus/dcp/README.md`). Moving them out of LFS would put the bytes into ordinary git history, from which the required replacement could not remove them without a history rewrite. The blocker is the owner confirming the terms or supplying a redistributable profile.
- Closeout register rows: 13, 15, 17 and 18 are fixed (Tasks 9 to 12), each with a test that fails without it. Row 14 closes: spec section 8 requires the catch-and-drop, and no failure has been observed for a counter to report. Row 16 closes: production reuses a warm pool the same way, because the pump rents each frame's copy from `ArrayPool<byte>.Shared` and returns it after the run (`ViewportFramePump.cs` `QueueAnalysis`, `ReturnBuffer`). Row 19 closes: the two `HardwareFingerprint.Current()` calls serve the one gated test that reads both (`FrameAnalysisTimingTests.cs:45`), and caching them has no effect a test could observe. Row 20 closes as moot: `ApplyFrame` no longer publishes analysis, `PublishAnalysis` is the pump's delivery callback (`CanvasControl.cs:2113`, `:2123`). Row 21 is a register fix: `register_covers` splits the Covers value on commas only (`dr-superpowers 1.34.1 scripts/lib/register.sh`, `register_covers`), so the semicolon-joined cell reads as one path; `register check` reports exactly that error today (run 2026-10-19).
- Closeout rows 26 to 29 were added by the controller on 2026-10-19 while this plan was drafted (rows 30 and 31 go to plan 6). Row 26: point text is laid out in a 1,000,000 px wide box (`src/Darkraise.Win32UI/Imaging/Text/TextLayoutBuilder.cs:17`, `:57-60`), DirectWrite aligns a line within the layout width, and no test sets a non-left alignment on DirectWrite point text (`rg "TextAlignment.(Center|Right)" tests`, 2026-10-19: paragraph fixtures and editor view-model tests only), so Task 25 tests first and fixes only if red; the zero-width-box fix relies on DirectWrite aligning an overflowing line about the box, which the same test checks (unverified — Task 25 verifies it). Row 27 is ruled a defect, not by design (FR-COLR-03 in darkfoto `docs/requirements.md:208` and `docs/design/03-color-management.md` Export policy require embedding; no framework spec ruled otherwise; `docs/superpowers/specs/2026-10-19-managed-jpeg-tiff-codecs-design.md:29`, `:353` calls it a separate decision), and deferred to its own spec, because the built-in profiles carry no ICC bytes (`src/Darkraise/Imaging/Color/ColorProfile.cs:32`), the backend seam has no profile field (`IImageCodecBackend.cs`), WIC's encode-side colour-context slots are placeholders (`WicInterop.cs:311`, `:592`), and every export golden would change. Row 28: `ResolveEmbeddedProfile` registers any parsed profile (`DocumentManager.Open.cs:533-548`) and the reader parses CMYK and Gray (`IccProfileReader.cs:47-65`), against `ProfileCommandRules.RequireAssignable` (`ProfileCommands.cs:300-316`), which refuses both; the fix applies that one rule, so it covers Gray as well as the CMYK case the row names. Row 27's ruling is subject to owner confirmation, and Task 29 assigns the row to the follow-on spec row the controller adds (item text starting "Follow-on spec: export ICC profile embedding", found by grep), not to this plan. Row 29: `tools/warnings.sh` matches prefixes against the path left after `src/<project>/` (`tools/warnings.sh:52-66`). It builds with `-p:TreatWarningsAsErrors=false` at the `latest-recommended` level both projects already build at with warnings as errors (`tools/warnings.sh:40-41`, `src/Darkraise/Darkraise.csproj:16-17`, `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`), so both projects have zero warnings and every prefix form prints `total: 0`; Task 27 therefore adds one deliberate CS0169 warning to show the gap and the fix, and removes it before committing.
- `CHANGELOG.md` has CRLF line endings (`file CHANGELOG.md`, 2026-10-19); Task 28 keeps them, and its width check strips the carriage return before counting.
- The Execution line names `subagent` although no task is heavy, which `plan-lint` may dispute: `CLAUDE.md` ("Plans are executed subagent-driven") and spec section 13 require it.

## Task index

1. EDQUOT is classified as disk full
2. The benchmark runner refuses an unknown flag
3. The engine refuses text editing with a typed exception
4. The editor recognises the text refusal by its type
5. The portable CI job is bounded by a timeout
6. tools/test.sh refuses a trailing empty suite and names skipped tests
7. The parked attach-and-remove leak test runs again on weak references
8. Coord.ToString writes the same text in every culture
9. The frame pump takes back a job whose dispatch failed
10. The concurrent-emits test disposes its pump in a finally block
11. A run that disposes its own worker does not wait for itself
12. The fingerprint test tells a read CPU brand from the fallback
13. Encoder refusals name their parameter and the 16-bit round trip its size
14. A whole zlib stream with a wrong Adler-32 is no profile
15. The .dfp preview test checks its whole transparent region
16. Rasterize after dispose is refused
17. A Dispose from the script's own body does not fail it
18. The PNG and WIC parity check compares orientation and metadata
19. TileRasterSink rents its band buffer only when a row is copied
20. A PNG chunk's CRC is computed without copying the chunk
21. Explain the SessionLock platform split and the adapter's dispose flag
22. EvaluateNot returns bool and ResolvedPath says when it loads
23. Rename tests and names to the current types
24. Delete the Portable trait and the editor's recovery-root forwarder
25. DirectWrite point text is aligned about its anchor
26. A file tagged with a CMYK or Gray profile opens as sRGB
27. tools/warnings.sh accepts repository-relative prefixes
28. Rewrap the CHANGELOG, move the benchmark bullet and record the fixes
29. Close the Part C register rows

---

### Task 1: EDQUOT is classified as disk full

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/IoErrors.cs:17-28` (header comment, constants), `:55-58` (Unix branch)
- Test: `tests/Darkraise.Tests/Imaging/Formats/IoErrorsTests.cs:9-38`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-59

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

A save to a home directory over its quota fails with EDQUOT. `IoErrors.Classify` reads only ENOSPC (28) as disk full on Unix, so a Linux or macOS host gets `IoFailure.Other` and a generic `IOException` instead of the disk-full report. EDQUOT is 122 on Linux and 69 on macOS and the BSDs; each value is read only on its own platform, because 69 means something else on Linux.

- [ ] **Step 1: Write the failing test rows**

In `tests/Darkraise.Tests/Imaging/Formats/IoErrorsTests.cs`, add these rows to `Classify_ReadsTheHResultTheWayThePlatformWritesIt`, directly after `[InlineData("Bsd", 11, "Other")]`:

```csharp
    [InlineData("Linux", 122, "DiskFull")]
    [InlineData("Linux", 69, "Other")]
    [InlineData("Bsd", 69, "DiskFull")]
    [InlineData("Bsd", 122, "Other")]
    [InlineData("Windows", 122, "Other")]
```

and these rows to `ToHResult_GivesTheShapeClassifyReads`, directly after `[InlineData("Bsd", 35, "InUse")]`:

```csharp
    [InlineData("Linux", 122, "DiskFull")]
    [InlineData("Bsd", 69, "DiskFull")]
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project core IoErrorsTests`
Expected: FAIL. The rows `("Linux", 122, "DiskFull")` and `("Bsd", 69, "DiskFull")` fail in both theories with `Assert.Equal() Failure: Expected DiskFull, Actual Other`; every other row passes.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise/Imaging/Formats/IoErrors.cs`, replace the header comment and the constants:

```csharp
// What an IOException means, per OS. Windows puts the Win32 error in the low 16 bits of an 0x8007xxxx
// HResult. On Unix .NET builds the IOException with the raw errno as its whole HResult, and FileShare.None is
// an flock whose conflict surfaces as EWOULDBLOCK (11 on Linux, 35 on macOS and the BSDs).
internal static class IoErrors
{
    private const int WindowsSharingViolation = 0x20;
    private const int WindowsLockViolation = 0x21;
    private const int WindowsHandleDiskFull = 0x27;
    private const int WindowsDiskFull = 0x70;
    private const int UnixNoSpace = 28;
    private const int LinuxWouldBlock = 11;
    private const int BsdWouldBlock = 35;
```

with:

```csharp
// What an IOException means, per OS. Windows puts the Win32 error in the low 16 bits of an 0x8007xxxx
// HResult. On Unix .NET builds the IOException with the raw errno as its whole HResult, and FileShare.None is
// an flock whose conflict surfaces as EWOULDBLOCK (11 on Linux, 35 on macOS and the BSDs). A write past the
// user's quota fails with EDQUOT, not ENOSPC, and is just as full for the writer; its number differs per OS
// (122 on Linux, 69 on macOS and the BSDs, where the other one means something else).
internal static class IoErrors
{
    private const int WindowsSharingViolation = 0x20;
    private const int WindowsLockViolation = 0x21;
    private const int WindowsHandleDiskFull = 0x27;
    private const int WindowsDiskFull = 0x70;
    private const int UnixNoSpace = 28;
    private const int LinuxQuotaExceeded = 122;
    private const int BsdQuotaExceeded = 69;
    private const int LinuxWouldBlock = 11;
    private const int BsdWouldBlock = 35;
```

and replace the Unix branch of `Classify(int hResult, IoPlatform platform)`:

```csharp
        if (hResult == UnixNoSpace)
            return IoFailure.DiskFull;
        int wouldBlock = platform == IoPlatform.Linux ? LinuxWouldBlock : BsdWouldBlock;
        return hResult == wouldBlock ? IoFailure.InUse : IoFailure.Other;
```

with:

```csharp
        bool linux = platform == IoPlatform.Linux;
        if (hResult == UnixNoSpace || hResult == (linux ? LinuxQuotaExceeded : BsdQuotaExceeded))
            return IoFailure.DiskFull;
        int wouldBlock = linux ? LinuxWouldBlock : BsdWouldBlock;
        return hResult == wouldBlock ? IoFailure.InUse : IoFailure.Other;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core IoErrorsTests`
Expected: PASS (`core: passed`). On Windows `AWriteToAFullDevice_ClassifiesAsDiskFull` skips, as before.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Formats/IoErrors.cs tests/Darkraise.Tests/Imaging/Formats/IoErrorsTests.cs
git add src/Darkraise/Imaging/Formats/IoErrors.cs tests/Darkraise.Tests/Imaging/Formats/IoErrorsTests.cs
git commit -m "fix(imaging): classify EDQUOT as disk full"
```

### Task 2: The benchmark runner refuses an unknown flag

**Files:**
- Create: `tests/Darkraise.Imaging.Benchmarks/HarnessArguments.cs`
- Modify: `tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs:9-28`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/HarnessArgumentsTests.cs` (new)

**Interfaces:**
- Consumes: nothing
- Produces: nothing (`HarnessArguments` is used only by the runner and its test)

**Triage:** IS4-6

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

`imaging-bench bench --gate` drops every argument that starts with `--` from the row list and looks only for `--force-gate`, so a mistyped flag silently turns gating off. An unknown flag now prints the usage and exits 2 (spec section 3). The flag names stay as they are, since renaming is cross-repo. The reading moves into the benchmark library, because the runner is an executable no test project references.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/HarnessArgumentsTests.cs`:

```csharp
using Darkraise.Imaging.Benchmarks;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

public sealed class HarnessArgumentsTests
{
    [Fact]
    public void RowIdsAndForceGate_AreRead()
    {
        Assert.True(HarnessArguments.TryParse(["blend.tile", "--force-gate", "open.png24"], out var options, out var unknown));

        Assert.Null(unknown);
        Assert.Equal(new[] { "blend.tile", "open.png24" }, options.RowFilter);
        Assert.True(options.ForceGate);
    }

    [Fact]
    public void NoArguments_RunEveryRowWithoutForcingTheGate()
    {
        Assert.True(HarnessArguments.TryParse([], out var options, out _));

        Assert.Empty(options.RowFilter!);
        Assert.False(options.ForceGate);
    }

    [Theory]
    [InlineData("--gate")]
    [InlineData("--force-gates")]
    [InlineData("--Force-Gate")]
    public void AnUnknownFlag_IsRefusedAndNamed(string flag)
    {
        Assert.False(HarnessArguments.TryParse(["blend.tile", flag], out var options, out var unknown));

        Assert.Null(options);
        Assert.Equal(flag, unknown);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project win32ui HarnessArgumentsTests`
Expected: FAIL at build: `error CS0103: The name 'HarnessArguments' does not exist in the current context` (the type does not exist yet).

- [ ] **Step 3: Write the implementation**

Create `tests/Darkraise.Imaging.Benchmarks/HarnessArguments.cs`:

```csharp
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Imaging.Benchmarks;

/// <summary>What <c>imaging-bench bench</c> takes after <c>bench</c>: row ids, and <c>--force-gate</c>.</summary>
public static class HarnessArguments
{
    public const string ForceGate = "--force-gate";

    /// <summary>
    /// Reads the runner's arguments. False, naming the argument in <paramref name="unknown"/>, when one starts with
    /// <c>--</c> but is not a flag the runner takes: a mistyped flag must stop the run, because dropping it would
    /// run the rows ungated without a word.
    /// </summary>
    public static bool TryParse(
        IReadOnlyList<string> arguments,
        [NotNullWhen(true)] out HarnessOptions? options,
        [NotNullWhen(false)] out string? unknown
    )
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var rows = new List<string>();
        bool forceGate = false;
        foreach (string argument in arguments)
        {
            if (argument == ForceGate)
            {
                forceGate = true;
            }
            else if (argument.StartsWith("--", StringComparison.Ordinal))
            {
                options = null;
                unknown = argument;
                return false;
            }
            else
            {
                rows.Add(argument);
            }
        }
        options = new HarnessOptions(rows, forceGate);
        unknown = null;
        return true;
    }
}
```

In `tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs`, replace the start of `Main` up to and including the `harness.Run(...)` call:

```csharp
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "bench")
        {
            Console.WriteLine("Usage: imaging-bench bench [row id...] [--force-gate]");
            return 2;
        }

        string[] rest = args[1..];
        var harness = new BenchmarkHarness(
            BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath),
            ImagingBenchmarks.Rows(),
            HardwareFingerprint.Current()
        );
        var report = harness.Run(
            new HarnessOptions(
                [.. rest.Where(a => !a.StartsWith("--", StringComparison.Ordinal))],
                Array.IndexOf(rest, "--force-gate") >= 0
            )
        );
```

with:

```csharp
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "bench")
            return Usage();
        if (!HarnessArguments.TryParse(args[1..], out var options, out string? unknown))
        {
            Console.Error.WriteLine($"imaging-bench: unknown option '{unknown}'");
            return Usage();
        }

        var harness = new BenchmarkHarness(
            BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath),
            ImagingBenchmarks.Rows(),
            HardwareFingerprint.Current()
        );
        var report = harness.Run(options);
```

and add this method after `Main`, before the class's closing brace:

```csharp
    private static int Usage()
    {
        Console.WriteLine($"Usage: imaging-bench bench [row id...] [{HarnessArguments.ForceGate}]");
        return 2;
    }
```

- [ ] **Step 4: Run the tests to verify they pass, and check the runner itself**

Run: `tools/test.sh --project win32ui HarnessArgumentsTests`
Expected: PASS (`win32ui: passed`, 5 tests).

Run: `tools/bench-imaging.sh --gate; echo "exit $?"`
Expected: after the Release build, `imaging-bench: unknown option '--gate'`, then `Usage: imaging-bench bench [row id...] [--force-gate]`, then `exit 2`; no row runs.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Imaging.Benchmarks/HarnessArguments.cs tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/HarnessArgumentsTests.cs
git add tests/Darkraise.Imaging.Benchmarks/HarnessArguments.cs tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/HarnessArgumentsTests.cs
git commit -m "fix(bench): refuse unknown runner flags"
```

### Task 3: The engine refuses text editing with a typed exception

**Files:**
- Create: `src/Darkraise/Imaging/Text/TextBackendUnavailableException.cs`
- Modify: `src/Darkraise/Imaging/Documents/Document.cs:1206`
- Test: `tests/Darkraise.Tests/Imaging/Text/NoTextBackendTests.cs:95-111`

**Interfaces:**
- Consumes: nothing
- Produces: `TextBackendUnavailableException` (Contracts)

**Triage:** XP-35-2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

The editor recognises the "no text backend" refusal by matching the message text "EngineOptions.Text", which breaks the moment the message is reworded or localised. The engine now throws a dedicated type derived from `NotSupportedException` (spec section 3), so hosts that catch `NotSupportedException` keep working. Task 4 changes the editor to match the type.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Tests/Imaging/Text/NoTextBackendTests.cs`, replace in `BeginTextEdit_WithoutABackend_IsRefused`:

```csharp
        var ex = Assert.Throws<NotSupportedException>(() =>
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(4, 20), Ink().Style))
        );
        Assert.Equal("Text editing needs a text backend; set EngineOptions.Text.", ex.Message);
    }
```

with:

```csharp
        var ex = Assert.Throws<TextBackendUnavailableException>(() =>
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(4, 20), Ink().Style))
        );
        Assert.Equal("Text editing needs a text backend; set EngineOptions.Text.", ex.Message);
    }

    [Fact]
    public void TheRefusal_IsANotSupportedException_SoAHostCatchingThatStillCatchesIt() =>
        Assert.True(typeof(NotSupportedException).IsAssignableFrom(typeof(TextBackendUnavailableException)));
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project core NoTextBackendTests`
Expected: FAIL at build: `error CS0246: The type or namespace name 'TextBackendUnavailableException' could not be found`.

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Imaging/Text/TextBackendUnavailableException.cs`:

```csharp
namespace Darkraise.Imaging.Text;

/// <summary>
/// Thrown when text editing is asked of an engine whose <see cref="EngineOptions.Text"/> is null. It derives from
/// <see cref="NotSupportedException"/>, so a host that already catches that type keeps working, while a host that
/// must tell this refusal from any other unsupported operation catches this type instead of reading the message.
/// </summary>
public sealed class TextBackendUnavailableException : NotSupportedException
{
    public TextBackendUnavailableException()
        : base("Text editing needs a text backend; set EngineOptions.Text.") { }

    public TextBackendUnavailableException(string message)
        : base(message) { }
}
```

In `src/Darkraise/Imaging/Documents/Document.cs`, in `BeginTextEdit`, replace:

```csharp
        var text = _runtime.Text ?? throw new NotSupportedException("Text editing needs a text backend; set EngineOptions.Text.");
```

with:

```csharp
        var text = _runtime.Text ?? throw new Text.TextBackendUnavailableException();
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core NoTextBackendTests`, then `tools/test.sh --project core CorePortability`
Expected: both PASS (`core: passed`); the new type imports nothing native.

Run: `tools/test.sh --project editor DocumentTextPortTests`
Expected: PASS: `ReEntry_WithoutATextBackend_IsRefused_NotThrown` still sees the same message, because the adapter still catches a `NotSupportedException` whose message names `EngineOptions.Text`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Text/TextBackendUnavailableException.cs src/Darkraise/Imaging/Documents/Document.cs tests/Darkraise.Tests/Imaging/Text/NoTextBackendTests.cs
git add src/Darkraise/Imaging/Text/TextBackendUnavailableException.cs src/Darkraise/Imaging/Documents/Document.cs tests/Darkraise.Tests/Imaging/Text/NoTextBackendTests.cs
git commit -m "feat(imaging): type the no-text-backend refusal"
```

### Task 4: The editor recognises the text refusal by its type

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs:250-255`
- Modify: `src/Darkraise.Imaging.Editor/Ports/DocumentTextAdapters.cs:66-71`
- Modify: `src/Darkraise.Imaging.Editor/Ports/TextPorts.cs:94-97` (doc comment)
- Modify: `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentTextPort.cs:28-44`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Tools/TypeToolControllerTests.cs:614-625`

**Interfaces:**
- Consumes: `TextBackendUnavailableException` (Contracts, Task 3)
- Produces: nothing

**Triage:** XP-35-2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

The Type tool and the document text port catch `NotSupportedException` only when its message contains "EngineOptions.Text". They now catch `TextBackendUnavailableException`, so a host whose engine words the refusal differently is still reported instead of crashing the tool, and any other `NotSupportedException` still propagates as an engine fault. The fake port throws the typed exception, as the engine does.

- [ ] **Step 1: Make the fake throw the engine's type, and write the failing test**

In `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentTextPort.cs`, replace the summary of `RefuseNewWith`:

```csharp
    /// <summary>When set, <see cref="BeginPointText"/> and <see cref="BeginParagraphText"/> throw
    /// <see cref="NotSupportedException"/> with this message, as an engine without a text backend does.</summary>
```

with:

```csharp
    /// <summary>When set, <see cref="BeginPointText"/> and <see cref="BeginParagraphText"/> throw
    /// <see cref="TextBackendUnavailableException"/> with this message, as an engine without a text backend does.</summary>
```

and replace both occurrences (in `BeginPointText` and `BeginParagraphText`) of:

```csharp
            throw new NotSupportedException(refusal);
```

with:

```csharp
            throw new TextBackendUnavailableException(refusal);
```

In `tests/Darkraise.Imaging.Editor.Tests/Tools/TypeToolControllerTests.cs`, add this test directly after `AClickWithoutATextBackend_ReportsAndStartsNothing`:

```csharp
    [Fact]
    public void ARefusalIsRecognisedByItsType_WhateverItsWording()
    {
        var h = New();
        h.Port.RefuseNewWith = "Kein Textmodul installiert.";

        h.Tool.PointerDown(At(80, 90));
        h.Tool.PointerUp(At(80, 90));

        Assert.Null(h.Tool.LiveSession);
        Assert.Equal("Kein Textmodul installiert.", Assert.Single(h.Reports));
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project editor TypeToolControllerTests`
Expected: FAIL: `ARefusalIsRecognisedByItsType_WhateverItsWording` fails with `Darkraise.Imaging.Text.TextBackendUnavailableException : Kein Textmodul installiert.` thrown out of `PointerUp`, because the controller's filter `ex.Message.Contains("EngineOptions.Text")` is false for that message. `AClickWithoutATextBackend_ReportsAndStartsNothing` still passes (its message names `EngineOptions.Text`).

- [ ] **Step 3: Write the implementation**

In `src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs`, in `PointerUp`, replace:

```csharp
        catch (NotSupportedException ex) when (ex.Message.Contains("EngineOptions.Text", StringComparison.Ordinal))
```

with:

```csharp
        catch (TextBackendUnavailableException ex)
```

In `src/Darkraise.Imaging.Editor/Ports/DocumentTextAdapters.cs`, in `BeginExistingLayer`, replace:

```csharp
        catch (NotSupportedException ex) when (ex.Message.Contains("EngineOptions.Text", StringComparison.Ordinal))
```

with:

```csharp
        catch (TextBackendUnavailableException ex)
```

In `src/Darkraise.Imaging.Editor/Ports/TextPorts.cs`, in the `IDocumentTextPort` summary, replace:

```csharp
/// way it can fail is an engine with no text backend, which throws <see cref="NotSupportedException"/>
/// naming <c>EngineOptions.Text</c> from either method, and the caller that opens new text catches it.
```

with:

```csharp
/// way it can fail is an engine with no text backend, which throws <see cref="TextBackendUnavailableException"/>
/// from either method, and the caller that opens new text catches it.
```

All three files already import `Darkraise.Imaging.Text`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor TypeToolControllerTests`
Expected: PASS (`editor: passed`).

Run: `tools/test.sh --project editor DocumentTextPortTests`
Expected: PASS: `ReEntry_WithoutATextBackend_IsRefused_NotThrown` is refused by type, with the same message.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs src/Darkraise.Imaging.Editor/Ports/DocumentTextAdapters.cs src/Darkraise.Imaging.Editor/Ports/TextPorts.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentTextPort.cs tests/Darkraise.Imaging.Editor.Tests/Tools/TypeToolControllerTests.cs
git add src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs src/Darkraise.Imaging.Editor/Ports/DocumentTextAdapters.cs src/Darkraise.Imaging.Editor/Ports/TextPorts.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentTextPort.cs tests/Darkraise.Imaging.Editor.Tests/Tools/TypeToolControllerTests.cs
git commit -m "fix(editor): match the text refusal by its type"
```

### Task 5: The portable CI job is bounded by a timeout

**Files:**
- Modify: `.github/workflows/portable-tests.yml:10-35`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-21-1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

Neither the portable job nor its test step has a timeout, so a hung run would hold an Ubuntu and a macOS runner for GitHub's six-hour default. `ci.yml` and `publish.yml` bound their core run at 3600 seconds; the portable job gets the same bound through the test platform's own `--timeout` (it runs the DLL directly, not `tools/test.sh`), and the job a `timeout-minutes` that leaves room for the build.

- [ ] **Step 1: Confirm the test platform's timeout option and its format**

Run:

```bash
tools/build.sh tests/Darkraise.Tests/Darkraise.Tests.csproj
tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests.exe --help --no-ansi | rg -n -- '--timeout'
timeout 600 tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests.exe --no-ansi --timeout 3600s --filter-class 'Darkraise.Imaging.Tests.Formats.IoErrorsTests'; echo "exit $?"
dotnet build-server shutdown
```

Expected: the help lists `--timeout` (a global test execution timeout taking a value with an `h`, `m` or `s` unit), and the filtered run ends with `Test run summary: Passed!` and `exit 0`. If the help lists no `--timeout`, stop and report BLOCKED with the help output. If the run rejects `3600s` as a value, run it again with `60m`; if that passes, use `60m` in Step 2 instead of `3600s`.

- [ ] **Step 2: Bound the job and the test step**

In `.github/workflows/portable-tests.yml`, replace:

```yaml
    runs-on: ${{ matrix.os }}
    steps:
```

with:

```yaml
    runs-on: ${{ matrix.os }}
    # The test step's own bound is 3600 s, as in ci.yml and publish.yml; the rest is the checkout and the build.
    timeout-minutes: 90
    steps:
```

and replace:

```yaml
          --minimum-expected-tests 4000 --report-trx --results-directory test-results/core
```

with:

```yaml
          --minimum-expected-tests 4000 --timeout 3600s --report-trx --results-directory test-results/core
```

- [ ] **Step 3: Check the workflow's shape**

No YAML parser is installed on this machine (2026-10-19), so the check is structural:

```bash
rg -n '^    timeout-minutes: 90$|--timeout 3600s' .github/workflows/portable-tests.yml
rg -n $'\t' .github/workflows/portable-tests.yml; echo "tabs: exit $?"
```

Expected: two lines, `timeout-minutes: 90` indented four spaces (the job level, the same column as `runs-on`) and the `--timeout 3600s` line; the tab search prints nothing and `tabs: exit 1`.

- [ ] **Step 4: Commit**

```bash
git add .github/workflows/portable-tests.yml
git commit -m "ci: bound the portable tests with a timeout"
```

### Task 6: tools/test.sh refuses a trailing empty suite and names skipped tests

**Files:**
- Modify: `tools/test.sh:3` (header), `:50-51` (suite list), `:103-120` (`run_process`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-119-m1, XP-157-1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 2 = 2

`IFS=',' read -r -a` drops a trailing empty field, so `--project "core,"` runs core while `"core,,win32ui"` is refused; both are now refused. A full run reports how many tests were skipped but never which, so a parked test (XP-157-1) or a machine-gated one goes unseen; each skipped test is now printed with its reason. The platform prints a skip as `skipped <name> (<duration>)` with the reason on the next indented line (Assumptions).

- [ ] **Step 1: Show the two gaps**

```bash
bash -c 'IFS=, read -r -a S <<<"core,"; echo "fields: ${#S[@]}"'
rg -n 'skipped / ' tools/test.sh; echo "named: exit $?"
```

Expected: `fields: 1` (the empty trailing field is dropped, so nothing rejects it), and `named: exit 1` (the script never prints skipped lines).

- [ ] **Step 2: Write the implementation**

In `tools/test.sh`, replace line 3:

```bash
# process bounded by a timeout, failures printed once, leftover test processes from this run killed, the
```

with:

```bash
# process bounded by a timeout, failures printed once, skipped tests named, leftover test processes killed, the
```

Replace:

```bash
[ "$PROJECT" = all ] && PROJECT="core,win32ui,editor"
IFS=',' read -r -a SUITES <<<"$PROJECT"
```

with:

```bash
[ "$PROJECT" = all ] && PROJECT="core,win32ui,editor"
# read -a drops a trailing empty field, which the loop below would otherwise never see.
case "$PROJECT" in *,) bad_arguments "an empty suite name in --project '$PROJECT'" ;; esac
IFS=',' read -r -a SUITES <<<"$PROJECT"
```

In `run_process`, replace:

```bash
  printf '%-60s total %5s  failed %s  succeeded %s  skipped %s\n' "$label" "${total:-?}" "${failed:-?}" \
    "${succeeded:-?}" "${skipped:-?}"
  [ $rc -eq 8 ] && return 8
```

with:

```bash
  printf '%-60s total %5s  failed %s  succeeded %s  skipped %s\n' "$label" "${total:-?}" "${failed:-?}" \
    "${succeeded:-?}" "${skipped:-?}"
  # A count alone hides a parked or machine-gated test; each skip is named with the reason line under it.
  if [ "${skipped:-0}" != 0 ]; then
    printf '%s\n' "$out" | awk '/^skipped / { print "  " $0; reason = 1; next } reason && /^  / { print "  " $0 } { reason = 0 }' | head -60
  fi
  [ $rc -eq 8 ] && return 8
```

- [ ] **Step 3: Verify both**

```bash
bash -n tools/test.sh && echo SYNTAX-OK
tools/test.sh --project "core,"; echo "exit $?"
tools/test.sh --project ",core"; echo "exit $?"
tools/test.sh --help | head -4
tools/test.sh --project core IoErrorsTests
```

Expected: `SYNTAX-OK`; `an empty suite name in --project 'core,'` and `exit 2`, before anything is built; the same for `',core'` (refused by the existing loop); the help prints the script's lines 2 to 19 as they are, so its second line is `# process bounded by a timeout, failures printed once, skipped tests named, leftover test processes killed, the`; the core run passes and prints, under its totals line, `  skipped Darkraise.Imaging.Tests.Formats.IoErrorsTests.AWriteToAFullDevice_ClassifiesAsDiskFull (...)` followed by `    this OS has no /dev/full`.

- [ ] **Step 4: Commit**

```bash
git add tools/test.sh
git commit -m "fix(tools): reject an empty suite, name skips"
```

### Task 7: The parked attach-and-remove leak test runs again on weak references

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/ContainerDisposalTests.cs:110-145`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-157-1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

`RepeatedAttachAndRemove_DoesNotLeakMemory` has been skipped since it flaked beside the parallel suite: it measured `GC.GetTotalMemory`, which counts every thread's allocations. The same check, that repeated attach and remove leaves no control rooted, is made deterministic with weak references, as the class's other tests do, and runs again.

- [ ] **Step 1: Replace the parked test**

In `tests/Darkraise.Win32UI.Tests/ContainerDisposalTests.cs`, replace the whole of this block (the skipped test and its helper):

```csharp
    [Fact(Skip = "flaky under parallel suite — tracked in Phase 8 cleanup; see .superpowers/sdd/progress.md")]
    public void RepeatedAttachAndRemove_DoesNotLeakMemory()
    {
```

through the end of the helper:

```csharp
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CycleSubtree(Panel parent)
    {
        BuildAndAttachSubtree(parent);
        parent.Remove(parent.Children[0]);
    }
```

with:

```csharp
    [Fact]
    public void RepeatedAttachAndRemove_LeavesNoControlRooted()
    {
        // The demo's navigate-and-back pattern, fifty times. Weak references, not GC.GetTotalMemory: that counts every
        // thread's allocations, so beside the parallel suite it measured the other tests rather than this one.
        var parent = new Panel();
        var weakRefs = new List<WeakReference>();
        for (int i = 0; i < 50; i++)
            weakRefs.AddRange(AttachThenRemoveSubtree(parent));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int alive = 0;
        foreach (var weak in weakRefs)
            if (weak.IsAlive)
                alive++;

        Assert.True(alive == 0, $"{alive} of {weakRefs.Count} controls from 50 attach and remove cycles are still rooted.");
        GC.KeepAlive(parent);
    }
```

`AttachThenRemoveSubtree` is the class's existing `[MethodImpl(MethodImplOptions.NoInlining)]` helper that returns the subtree's weak references; `CycleSubtree` had no other caller.

- [ ] **Step 2: Run it, then show it red against a fault**

Run: `tools/test.sh --project win32ui RepeatedAttachAndRemove`
Expected: PASS, one test, no skip line.

Fault: in `src/Darkraise.Win32UI/Controls/ContainerControl.cs`, in `Remove`, delete the line `_children.Remove(child);`. Run the same command.
Expected: FAIL with `... controls from 50 attach and remove cycles are still rooted.` (the parent keeps every removed child). Restore the line; `git diff --stat src` prints nothing.

- [ ] **Step 3: Run the class**

Run: `tools/test.sh --project win32ui ContainerDisposalTests`
Expected: PASS, and no `skipped` line under the totals.

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/ContainerDisposalTests.cs
git add tests/Darkraise.Win32UI.Tests/ContainerDisposalTests.cs
git commit -m "test(win32ui): unpark the attach-remove leak test"
```

### Task 8: Coord.ToString writes the same text in every culture

**Files:**
- Modify: `src/Darkraise.Win32UI/Automation/Types/Coord.cs:58-66`
- Test: `tests/Darkraise.Win32UI.Tests/Automation/TypesTests.cs` (class `CoordTests`, from line 154)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-92-1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

The Absolute form already uses the invariant culture, but the Fraction form interpolates with the current one, giving `0,50f` under de-DE, and the Reverse form does too. Both now use the invariant culture.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/Automation/TypesTests.cs`, add this test as the last member of `CoordTests`:

```csharp
    [Fact]
    public void ToString_UnderAGermanCulture_WritesTheInvariantForms()
    {
        string fraction = "";
        string reverse = "";
        TestCulture.RunUnderGerman(() =>
        {
            fraction = Coord.Fraction(0.5).ToString();
            reverse = Coord.Reverse(12).ToString();
        });

        Assert.Equal("0.50f", fraction);
        Assert.Equal("-12", reverse);
    }
```

`TestCulture` is `Darkraise.Win32UI.Tests.TestCulture` (`tests/Darkraise.Win32UI.Tests/TestCulture.cs`), reachable from the test's namespace without a using.

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project win32ui CoordTests`
Expected: FAIL: `Assert.Equal() Failure: Expected "0.50f", Actual "0,50f"`. Only the fraction half is the red: the Reverse half passes on master too, because `_value` is positive and de-DE writes a positive integer as the invariant culture does (`Darkraise.Win32UI.Tests.TestCulture` keeps de-DE's own minus sign). It pins the invariant form after the change.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise.Win32UI/Automation/Types/Coord.cs`, in `ToString`, replace:

```csharp
            CoordType.Fraction => $"{_fraction:F2}f",
            CoordType.Reverse => $"-{_value}",
```

with:

```csharp
            CoordType.Fraction => string.Create(CultureInfo.InvariantCulture, $"{_fraction:F2}f"),
            CoordType.Reverse => string.Create(CultureInfo.InvariantCulture, $"-{_value}"),
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui CoordTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Automation/Types/Coord.cs tests/Darkraise.Win32UI.Tests/Automation/TypesTests.cs
git add src/Darkraise.Win32UI/Automation/Types/Coord.cs tests/Darkraise.Win32UI.Tests/Automation/TypesTests.cs
git commit -m "fix(automation): format Coord invariantly"
```

### Task 9: The frame pump takes back a job whose dispatch failed

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs:190-213` (`QueueAnalysis`, `Dispatch`)
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs` (the pump section, after `AShownFrame_IsMeasuredAfterTheDrain_AndItsResultDelivered`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 13

**Triage:** CR-13

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

`QueueAnalysis` stores the job and sets `_analysisPending` before it dispatches. If the dispatch throws (the worker thread cannot be created), the flag stays set, so no later frame dispatches again, and the job's pooled buffer is held until `Dispose`. The dispatch now takes the job back on failure, returns its buffer and clears the flag, then rethrows, so the failure is still seen and the next shown frame is measured.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs`, add this test directly after `AShownFrame_IsMeasuredAfterTheDrain_AndItsResultDelivered`:

```csharp
    [Fact]
    public void ADispatchThatThrows_GivesItsBufferBack_AndTheNextShownFrameIsMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);
        bool refuse = true;
        pump.AnalyseOnForTest = run =>
        {
            if (refuse)
            {
                refuse = false;
                throw new InvalidOperationException("the analysis thread could not start");
            }
            posted.Enqueue(run);
        };

        source.Emit(Frame(30));
        Assert.Throws<InvalidOperationException>(() => posted.Dequeue()()); // the drain, whose dispatch throws
        Assert.Equal(0, pump.BuffersOutstandingForTest);

        source.Emit(Frame(40));
        DrainAll(posted);

        var result = Assert.Single(seen);
        Assert.Equal(1, result.R[40]);
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project editor FrameAnalysisDeliveryTests`
Expected: FAIL: the new test fails at the first `Assert.Equal(0, pump.BuffersOutstandingForTest)` with `Expected: 0, Actual: 1` (the stored job still holds its buffer). The class's other tests pass.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs`, at the end of `QueueAnalysis`, replace:

```csharp
        if (replaced is not null)
            ReturnBuffer(replaced.Buffer);
        if (dispatch)
            Dispatch(AnalyseLatest);
    }
```

with:

```csharp
        if (replaced is not null)
            ReturnBuffer(replaced.Buffer);
        if (dispatch)
            DispatchOrTakeBack();
    }

    // UI thread. A dispatch fails only when the analysis thread cannot be created. The job it would have run is taken
    // back, so its buffer returns to the pool and the next shown frame dispatches again instead of finding the run
    // still pending for good.
    private void DispatchOrTakeBack()
    {
        try
        {
            Dispatch(AnalyseLatest);
        }
        catch
        {
            AnalysisJob? stranded;
            lock (_jobGate)
            {
                stranded = _job;
                _job = null;
                _analysisPending = false;
            }
            if (stranded is not null)
                ReturnBuffer(stranded.Buffer);
            throw;
        }
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor FrameAnalysisDeliveryTests`
Expected: PASS (`editor: passed`).

Run: `tools/test.sh --project editor ViewportFramePumpTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs
git add src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs
git commit -m "fix(editor): reclaim a job whose dispatch failed"
```

### Task 10: The concurrent-emits test disposes its pump in a finally block

**Files:**
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs` (`ConcurrentEmits_DisposeEveryPayloadOnce_AndReturnEveryBuffer`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 15

**Triage:** CR-15

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

The test drives the real analysis worker, and a failure inside `Parallel.For` skips `pump.Dispose()`, leaving a background thread running for the rest of the suite. The pump is now disposed in a `finally` block; the assertions are unchanged and still read the pump after its dispose, as before.

- [ ] **Step 1: Wrap the emits in try/finally**

In `ConcurrentEmits_DisposeEveryPayloadOnce_AndReturnEveryBuffer`, replace:

```csharp
        Parallel.For(
            0,
            400,
            i =>
            {
                var payload = Frame((byte)(i % 256));
                payloads.Add(payload);
                source.Emit(payload);
                lock (gate)
                    DrainAll(posted);
            }
        );
        DrainAll(posted);
        pump.Dispose();
```

with:

```csharp
        try
        {
            Parallel.For(
                0,
                400,
                i =>
                {
                    var payload = Frame((byte)(i % 256));
                    payloads.Add(payload);
                    source.Emit(payload);
                    lock (gate)
                        DrainAll(posted);
                }
            );
            DrainAll(posted);
        }
        finally
        {
            // The real worker runs here, so a failure above must still stop its thread.
            pump.Dispose();
        }
```

- [ ] **Step 2: Run the test**

Run: `tools/test.sh --project editor ConcurrentEmits`
Expected: PASS.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs
git add tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs
git commit -m "test(editor): dispose the pump in a finally"
```

### Task 11: A run that disposes its own worker does not wait for itself

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs:43-53`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisWorkerTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 17

**Triage:** CR-17

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

`Dispose` joins the worker thread for up to 2 s. Called from a work item on that same thread, the join can never succeed, so it waits the full 2 s. The worker's own thread now skips the join: its loop ends once the current item returns, because adding is already complete. Unreachable today (the pump disposes only from the UI thread), but small and safe.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisWorkerTests.cs`, add `using System.Diagnostics;` to the usings and add this test as the last member of the class:

```csharp
    [Fact]
    public void ARunThatDisposesItsOwnWorker_ReturnsWithoutWaitingForItself()
    {
        var worker = new FrameAnalysisWorker();
        var elapsed = TimeSpan.MaxValue;
        using var done = new ManualResetEventSlim();
        worker.Post(() =>
        {
            var clock = Stopwatch.StartNew();
            worker.Dispose();
            elapsed = clock.Elapsed;
            done.Set();
        });

        Assert.True(done.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.True(elapsed < TimeSpan.FromSeconds(1), $"Dispose from the worker's own run took {elapsed.TotalMilliseconds:F0} ms");
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project editor FrameAnalysisWorkerTests`
Expected: FAIL: `Dispose from the worker's own run took 2000 ms` or a little more (the 2 s join timeout), because the thread joins itself.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs`, in `Dispose`, replace:

```csharp
        _work.CompleteAdding();
        // A thread still inside a run keeps enumerating the collection, so it is disposed only once the thread is gone.
        if (_thread.Join(JoinTimeout))
            _work.Dispose();
```

with:

```csharp
        _work.CompleteAdding();
        // A run that disposes its own worker would wait the whole timeout for itself; its loop ends once that run
        // returns, and the collection is left undisposed, as after a join that times out.
        if (Thread.CurrentThread == _thread)
            return;
        // A thread still inside a run keeps enumerating the collection, so it is disposed only once the thread is gone.
        if (_thread.Join(JoinTimeout))
            _work.Dispose();
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor FrameAnalysisWorkerTests`
Expected: PASS (`editor: passed`).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisWorkerTests.cs
git add src/Darkraise.Imaging.Editor/Canvas/FrameAnalysisWorker.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisWorkerTests.cs
git commit -m "fix(editor): skip the self-join in worker Dispose"
```

### Task 12: The fingerprint test tells a read CPU brand from the fallback

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Verification/HardwareFingerprintTests.cs:1-16`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 18

**Triage:** CR-18

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

`TheCurrentMachine_ReportsItsMemoryAndProcessor` asserts only that `CpuBrand` is not empty, which the non-x86 fallback `unknown` also satisfies, so a CPUID read that silently fell back on x86 would pass. Where x86 CPUID exists the brand must now be a read one; elsewhere it must be the fallback.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Tests/Imaging/Verification/HardwareFingerprintTests.cs`, add `using System.Runtime.Intrinsics.X86;` after `using System.Reflection;`, and replace the body of `TheCurrentMachine_ReportsItsMemoryAndProcessor`:

```csharp
        var current = HardwareFingerprint.Current();

        Assert.True(current.RamBytes > 0, current.Describe());
        Assert.NotEmpty(current.CpuBrand);
```

with:

```csharp
        var current = HardwareFingerprint.Current();

        Assert.True(current.RamBytes > 0, current.Describe());
        Assert.NotEmpty(current.CpuBrand);
        // "unknown" is the brand only where no x86 CPUID exists to read one, so on x86 it would mean the read failed.
        if (X86Base.IsSupported)
            Assert.NotEqual("unknown", current.CpuBrand);
        else
            Assert.Equal("unknown", current.CpuBrand);
```

- [ ] **Step 2: Run it, then show it red against a fault**

Run: `tools/test.sh --project core HardwareFingerprintTests`
Expected: PASS (this machine is x64, so the brand is read).

Fault: in `tests/Darkraise.Imaging.Testing/HardwareFingerprint.cs`, in `CpuBrandString`, change `if (!X86Base.IsSupported)` to `if (X86Base.IsSupported)`. Run the same command.
Expected: FAIL: `Assert.NotEqual() Failure: Strings are equal`, `Expected: Not "unknown"`. Restore the line; `git diff --stat tests/Darkraise.Imaging.Testing` prints nothing.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Tests/Imaging/Verification/HardwareFingerprintTests.cs
git add tests/Darkraise.Tests/Imaging/Verification/HardwareFingerprintTests.cs
git commit -m "test(imaging): pin the CPU brand fallback"
```

### Task 13: Encoder refusals name their parameter and the 16-bit round trip its size

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Formats/Png/PngEncoderTests.cs:48-60`, `:111-126`
- Test: `tests/Darkraise.Tests/Imaging/Formats/DibV5EncodeTests.cs:9-24`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-50-3, XP-120-m2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

The 16-bit round trip checks format and pixels but not size, unlike its 8-bit sibling (XP-50-3). The PNG and DIB encoder refusal tests assert the exception type only, so a refusal naming the wrong parameter passes (XP-120-m2). The PNG encoder names `format`, `size` and `pixels` (`PngEncoder.Encode`); the DIB encoders name `size` and `pixelsBgra8` (`DibV5.ValidateEncodeSize`, the public parameter names of `Encode` and `EncodeLegacyDib`).

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Tests/Imaging/Formats/Png/PngEncoderTests.cs`, in `Encode_Bgra16_DecodesBackToTheSamePixels`, replace:

```csharp
        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(pixels, sink.Pixels);
```

with:

```csharp
        Assert.Equal(new SizeI(width, height), sink.Size);
        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(pixels, sink.Pixels);
```

and replace the three refusal tests at the end of the class:

```csharp
    [Fact]
    public void Encode_AnAlphaOnlyFormat_IsRefused() =>
        Assert.Throws<ArgumentException>(() => PngEncoder.Encode(new byte[4], new SizeI(2, 2), TileFormat.Alpha8));

    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    [InlineData(-1, 4)]
    public void Encode_AnEmptySize_IsRefused(int width, int height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PngEncoder.Encode(new byte[64], new SizeI(width, height), TileFormat.Bgra8)
        );

    [Fact]
    public void Encode_ABufferShorterThanTheImage_IsRefused() =>
        Assert.Throws<ArgumentException>(() => PngEncoder.Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4), TileFormat.Bgra8));
```

with:

```csharp
    [Fact]
    public void Encode_AnAlphaOnlyFormat_IsRefused() =>
        Assert.Equal(
            "format",
            Assert.Throws<ArgumentException>(() => PngEncoder.Encode(new byte[4], new SizeI(2, 2), TileFormat.Alpha8)).ParamName
        );

    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    [InlineData(-1, 4)]
    public void Encode_AnEmptySize_IsRefused(int width, int height) =>
        Assert.Equal(
            "size",
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                    PngEncoder.Encode(new byte[64], new SizeI(width, height), TileFormat.Bgra8)
                )
                .ParamName
        );

    [Fact]
    public void Encode_ABufferShorterThanTheImage_IsRefused() =>
        Assert.Equal(
            "pixels",
            Assert.Throws<ArgumentException>(() =>
                    PngEncoder.Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4), TileFormat.Bgra8)
                )
                .ParamName
        );
```

In `tests/Darkraise.Tests/Imaging/Formats/DibV5EncodeTests.cs`, replace the bodies of the two tests:

```csharp
        Assert.Throws<ArgumentOutOfRangeException>(() => DibV5.Encode(new byte[64], new SizeI(width, height)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DibV5.EncodeLegacyDib(new byte[64], new SizeI(width, height)));
```

with:

```csharp
        Assert.Equal("size", Assert.Throws<ArgumentOutOfRangeException>(() => DibV5.Encode(new byte[64], new SizeI(width, height))).ParamName);
        Assert.Equal(
            "size",
            Assert.Throws<ArgumentOutOfRangeException>(() => DibV5.EncodeLegacyDib(new byte[64], new SizeI(width, height))).ParamName
        );
```

and:

```csharp
        Assert.Throws<ArgumentException>(() => DibV5.Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4)));
        Assert.Throws<ArgumentException>(() => DibV5.EncodeLegacyDib(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4)));
```

with:

```csharp
        Assert.Equal("pixelsBgra8", Assert.Throws<ArgumentException>(() => DibV5.Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4))).ParamName);
        Assert.Equal(
            "pixelsBgra8",
            Assert.Throws<ArgumentException>(() => DibV5.EncodeLegacyDib(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4))).ParamName
        );
```

- [ ] **Step 2: Run them, then show them red against faults**

Run: `tools/test.sh --project core Encode`
Expected: PASS (every test whose name contains `Encode`, in `PngEncoderTests`, `DibV5EncodeTests` and elsewhere).

Fault 1: in `src/Darkraise/Imaging/Formats/Png/PngEncoder.cs`, in the size guard of `Encode`, change `nameof(size)` to `nameof(format)`. Run `tools/test.sh --project core PngEncoderTests`.
Expected: FAIL: the three `Encode_AnEmptySize_IsRefused` rows, `Expected: "size"`, `Actual: "format"`. Restore it.

Fault 2: in `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs`, in `Decode`, change `sink.Begin(new SizeI(header.Width, header.Height), converter.OutputFormat);` to `sink.Begin(new SizeI(header.Height, header.Width), converter.OutputFormat);`. Run `tools/test.sh --project core Encode_Bgra16_DecodesBackToTheSamePixels`.
Expected: FAIL on the `(37, 29)` and `(300, 270)` rows at the new size assertion (`Expected: 37x29`, `Actual: 29x37`, as the type prints them); the `(1, 1)` row passes. The fault would also break the pixel assertion below it, so the evidence that the size assertion itself fires is that the failure message names the size, not the pixels: check that before restoring. Restore it.

Fault 3: in `src/Darkraise/Imaging/Formats/Clipboard/DibV5.cs`, in `ValidateEncodeSize`, change `nameof(pixelsBgra8)` to `nameof(size)`. Run `tools/test.sh --project core DibV5EncodeTests`.
Expected: FAIL: `Encode_ABufferShorterThanTheImage_IsRefused`, `Expected: "pixelsBgra8"`, `Actual: "size"`. Restore it; `git diff --stat src` prints nothing.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Tests/Imaging/Formats/Png/PngEncoderTests.cs tests/Darkraise.Tests/Imaging/Formats/DibV5EncodeTests.cs
git add tests/Darkraise.Tests/Imaging/Formats/Png/PngEncoderTests.cs tests/Darkraise.Tests/Imaging/Formats/DibV5EncodeTests.cs
git commit -m "test(imaging): assert encoder param names"
```

### Task 14: A whole zlib stream with a wrong Adler-32 is no profile

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Formats/Png/PngChunkReaderTests.cs` (after `Read_AnIccChunkMissingItsChecksum_IsNoProfile`, line 289)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-120-m1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 0 - risk 0 = 1

The reader's Adler-32 check (`PngChunkReader.EndsWithAdler32Of`) is tested only by truncation, never by a complete stream whose trailer is wrong while its data is intact. Whether .NET's `ZLibStream` already rejects such a trailer before the reader's own check is unverified (Assumptions); Step 2 finds out with two ordered faults, and the commit body records which layer rejected it.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Tests/Imaging/Formats/Png/PngChunkReaderTests.cs`, add this test directly after `Read_AnIccChunkMissingItsChecksum_IsNoProfile`:

```csharp
    [Fact]
    public void Read_AnIccChunkWithAWrongChecksumOverIntactData_IsNoProfile()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 42));
        stream[^1] ^= 0xFF;

        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream]), Idat())).IccProfile);
    }
```

- [ ] **Step 2: Run it, then find which layer rejects the trailer**

Run: `tools/test.sh --project core PngChunkReaderTests`
Expected: PASS.

Fault A: in `src/Darkraise/Imaging/Formats/Png/PngChunkReader.cs`, in `EndsWithAdler32Of`, replace the last line `return BinaryPrimitives.ReadUInt32BigEndian(compressed[^4..]) == ((b << 16) | a);` with `return true;`. Run `tools/test.sh --project core Read_AnIccChunkWithAWrongChecksumOverIntactData_IsNoProfile`.
- If it FAILS (`Assert.Null() Failure: Value is not null`): the reader's own check is what rejects the trailer. Restore the line and record `layer: EndsWithAdler32Of rejects it (ZLibStream returned the data)`.
- If it PASSES: `ZLibStream` itself rejected the trailer. Keep Fault A, and add Fault B: in `Inflate`, change the body of `catch (InvalidDataException)` from `return null;` to `throw;`. Run the same command; Expected: FAIL with `System.IO.InvalidDataException`. Restore both lines and record `layer: ZLibStream rejects it before EndsWithAdler32Of (InvalidDataException, caught in Inflate)`.

`git diff --stat src` prints nothing.

- [ ] **Step 3: Commit**

Put the recorded `layer: ...` line into the commit body:

```bash
csharpier format tests/Darkraise.Tests/Imaging/Formats/Png/PngChunkReaderTests.cs
git add tests/Darkraise.Tests/Imaging/Formats/Png/PngChunkReaderTests.cs
git commit -m "test(imaging): cover a wrong zlib Adler-32" -m "<the recorded layer: ... line>"
```

### Task 15: The .dfp preview test checks its whole transparent region

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Formats/DfpWriterTests.cs:79-85`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-128-m2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

`Write_WithoutAnyBackend_EmbedsAPreviewTheEngineDecodes` probes one transparent pixel, (60, 60). Layer B paints only tile (0, 0), the canvas's top-left 256 px, which the factor-11 preview shrinks to its top-left 23 px; the 24th column and row are partly covered (source 253 to 263 holds three painted pixels), so every pixel with x or y of 24 or more must be transparent.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Tests/Imaging/Formats/DfpWriterTests.cs`, in `Write_WithoutAnyBackend_EmbedsAPreviewTheEngineDecodes`, replace:

```csharp
        Assert.Equal(0, sink.Pixel8At(60, 60)[3]);
    }
```

with:

```csharp
        // Preview pixel 23 averages source 253 to 263, three of them painted, so the transparent region starts at 24.
        for (int y = 0; y < 94; y++)
        for (int x = 0; x < 94; x++)
        {
            if (x >= 24 || y >= 24)
                Assert.True(sink.Pixel8At(x, y)[3] == 0, $"preview pixel ({x}, {y}) is not transparent");
        }
    }
```

- [ ] **Step 2: Run it, then show it red against a fault**

Run: `tools/test.sh --project core Write_WithoutAnyBackend_EmbedsAPreviewTheEngineDecodes`
Expected: PASS.

Fault: in `src/Darkraise/Imaging/Formats/Dfp/DfpPreview.cs`, in `BoxDownscale`, change `int sx0 = ox * scale;` to `int sx0 = ox * scale / 2;`. Run the same command.
Expected: FAIL: `preview pixel (24, 0) is not transparent` (column 24 now averages source 132 to 142, inside the painted tile). The old single probe at (60, 60) would still pass under this fault: it averages source 330 to 340. Restore the line; `git diff --stat src` prints nothing.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Tests/Imaging/Formats/DfpWriterTests.cs
git add tests/Darkraise.Tests/Imaging/Formats/DfpWriterTests.cs
git commit -m "test(imaging): probe the whole preview margin"
```

### Task 16: Rasterize after dispose is refused

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs:93-108`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-118-m1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

The after-dispose fact covers six members of the DirectWrite text layout but not `Rasterize(in ContentRasterRequest)`, which has the same guard. The request's target is never reached, because the guard throws first.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs`, in `AfterDispose_EveryMember_IsRefused`, replace:

```csharp
        Assert.Throws<ObjectDisposedException>(() =>
            layout.RasterizeToBuffer(region, 1.0, new byte[8 * 8 * 4], TileFormat.Bgra8, CancellationToken.None)
        );
    }
```

with:

```csharp
        Assert.Throws<ObjectDisposedException>(() =>
            layout.RasterizeToBuffer(region, 1.0, new byte[8 * 8 * 4], TileFormat.Bgra8, CancellationToken.None)
        );
        // The guard runs before the target is touched, so no surface writer is needed.
        var request = new ContentRasterRequest(region, 1.0, null!, CancellationToken.None);
        Assert.Throws<ObjectDisposedException>(() => layout.Rasterize(request));
    }
```

`ContentRasterRequest` is in `Darkraise.Imaging.Rendering`, which the file already imports.

- [ ] **Step 2: Run it, then show it red against a fault**

Run: `tools/test.sh --project win32ui AfterDispose_EveryMember_IsRefused`
Expected: PASS.

Fault: in `src/Darkraise.Win32UI/Imaging/DirectWriteTextBackend.cs`, in `Rasterize(in ContentRasterRequest request)`, replace the line `ObjectDisposedException.ThrowIf(_disposed, this);` with `if (_disposed) throw new InvalidOperationException("deliberate fault");`. (Deleting the guard instead would let the call reach released COM objects, which can crash the test process.) Run the same command.
Expected: FAIL at the new assertion: `Assert.Throws() Failure: Exception type was not an exact match`, `Expected: typeof(System.ObjectDisposedException)`, `Actual: typeof(System.InvalidOperationException)`. Restore the line; `git diff --stat src` prints nothing.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs
git add tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs
git commit -m "test(imaging): refuse Rasterize after dispose"
```

### Task 17: A Dispose from the script's own body does not fail it

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/AutomationApp/ScriptBaseDisposeTests.cs:141-151`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-122-m1, XP-122-m2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 0 - risk 0 = 1

`Dispose_FromTheScriptsOwnBody_Returns` waits for `BodyReturned`, which the body's `finally` sets even when its own `Dispose` threw, so a throwing self-dispose passes (XP-122-m1); its sibling at line 81 also asserts `Assert.Null(script.BodyFailure)`. `ExitScript_AfterDispose_DoesNotThrow_AndStillReportsTheExit` was never shown red (XP-122-m2); Step 2 shows it red against two faults and needs no test change, and the commit body records both runs.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/AutomationApp/ScriptBaseDisposeTests.cs`, in `Dispose_FromTheScriptsOwnBody_Returns`, replace:

```csharp
        Assert.True(script.BodyReturned.Wait(Patience), "the body's own Dispose waited on the body");
    }
```

with:

```csharp
        Assert.True(script.BodyReturned.Wait(Patience), "the body's own Dispose waited on the body");
        Assert.Null(script.BodyFailure);
    }
```

- [ ] **Step 2: Run them, then show each red against its fault**

Run: `tools/test.sh --project win32ui ScriptBaseDisposeTests`
Expected: PASS.

Fault 1 (XP-122-m1): in `src/Darkraise.Win32UI/AutomationApp/Script/ScriptBase.cs`, in `Teardown`, insert directly after `_disposed = true;` the line `if (Environment.CurrentManagedThreadId == _bodyThreadId) throw new InvalidOperationException("deliberate fault");`. Run `tools/test.sh --project win32ui Dispose_FromTheScriptsOwnBody_Returns`.
Expected: FAIL at `Assert.Null(script.BodyFailure)` (`Value is not null`, an `InvalidOperationException: deliberate fault`). The line's condition keeps the rest of `Teardown` reachable, so the build raises no unreachable-code warning, and the test's own `using` dispose returns early because `_disposed` is already set. Remove the line.

Fault 2 (XP-122-m2): in `src/Darkraise.Win32UI/AutomationApp/Script/ScriptBase.InterfaceImpl.cs`, in `ExitScript`, insert as its first line `ObjectDisposedException.ThrowIf(_disposed, this);`. Run `tools/test.sh --project win32ui ExitScript_AfterDispose_DoesNotThrow_AndStillReportsTheExit`.
Expected: FAIL at `Assert.Null(exception)` (an `ObjectDisposedException`). Remove the line.

Fault 3 (XP-122-m2): in the same `ExitScript`, delete the line `OnExited?.Invoke(this, exitCode);`. Run the same command.
Expected: FAIL at `Assert.Equal(ScriptExitCode.Manual, exited)` (`Actual: null`). Restore it; `git diff --stat src` prints nothing.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/AutomationApp/ScriptBaseDisposeTests.cs
git add tests/Darkraise.Win32UI.Tests/AutomationApp/ScriptBaseDisposeTests.cs
git commit -m "test(automation): check a self-dispose body" -m "XP-122-m2: ExitScript_AfterDispose_DoesNotThrow_AndStillReportsTheExit went red against ExitScript throwing ObjectDisposedException after Dispose, and against ExitScript not raising OnExited; both faults reverted, the test is unchanged."
```

### Task 18: The PNG and WIC parity check compares orientation and metadata

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs:1-78` (decoders and `Difference`), plus one new fact after `AnEmbeddedProfile_IsTheOneWicReports`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-51-3

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 2 - coupling 0 - risk 0 = 2

`Difference` compares format, size, pixels and ICC only, so the parity tests cannot see EXIF, XMP or the EXIF orientation. Orientation is compared from both sinks' `ExifOrientation`. Whether WIC reads a PNG's `eXIf` and XMP `iTXt` as the bytes the file holds is unknown (Assumptions), so Step 2 probes it and Step 3 takes one of two branches: WIC is the oracle for the metadata blocks only if it reads them exactly.

- [ ] **Step 1: Read metadata from both decoders, add the fixture and a temporary probe**

In `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs`, add `using Darkraise.Imaging.Formats;` after `using Darkraise.Imaging.Formats.Png;`, and replace the two decoder helpers:

```csharp
    private static (MemoryRasterSink Sink, byte[]? Icc) Managed(byte[] file)
    {
        var sink = new MemoryRasterSink();
        var result = PngDecoder.Decode(file, sink, CancellationToken.None);
        return (sink, result.IccProfile);
    }

    private static (MemoryRasterSink Sink, byte[]? Icc) Wic(byte[] file)
    {
        using var factory = new WicFactory();
        var sink = new MemoryRasterSink();
        new WicDecoder(factory).DecodeToSink(file, sink, CancellationToken.None, out byte[]? icc);
        return (sink, icc);
    }
```

with:

```csharp
    private static (MemoryRasterSink Sink, byte[]? Icc, MetadataBlocks Blocks) Managed(byte[] file)
    {
        var sink = new MemoryRasterSink();
        var result = PngDecoder.Decode(file, sink, CancellationToken.None);
        return (sink, result.IccProfile, result.Blocks);
    }

    private static (MemoryRasterSink Sink, byte[]? Icc, MetadataBlocks Blocks) Wic(byte[] file)
    {
        using var factory = new WicFactory();
        var decoder = new WicDecoder(factory);
        var sink = new MemoryRasterSink();
        decoder.DecodeToSink(file, sink, CancellationToken.None, out byte[]? icc);
        return (sink, icc, decoder.ReadFrameMetadata(file, WicMetadataBlocks.Read));
    }

    // A PNG whose eXIf holds a big-endian IFD with one entry, Orientation (0x0112) = 6, and whose iTXt holds an XMP packet.
    private static (byte[] File, byte[] Exif, byte[] Xmp) ExifAndXmpFixture()
    {
        byte[] exif =
        [
            0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, 0x00, 0x01, 0x01, 0x12, 0x00,
            0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        byte[] packet = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];
        byte[] file = PngFixture.Encode(
            W,
            H,
            8,
            6,
            false,
            PngFixture.Samples(W, H, 8, 6),
            extra: [PngFixture.Chunk("eXIf", exif), PngFixture.ItxtXmp(packet)]
        );
        return (file, exif, packet);
    }

    [Fact]
    public void Probe_WhatWicReadsFromAPngsMetadata()
    {
        var (file, exif, packet) = ExifAndXmpFixture();
        var managed = Managed(file);
        var wic = Wic(file);
        Assert.Fail(
            $"written: exif {Convert.ToHexString(exif)} xmp {Convert.ToHexString(packet)} | "
                + $"managed: exif {Convert.ToHexString(managed.Blocks.Exif ?? [])} xmp {Convert.ToHexString(managed.Blocks.Xmp ?? [])} orientation {managed.Sink.ExifOrientation} | "
                + $"WIC: exif {Convert.ToHexString(wic.Blocks.Exif ?? [])} xmp {Convert.ToHexString(wic.Blocks.Xmp ?? [])} orientation {wic.Sink.ExifOrientation}"
        );
    }
```

In `Difference`, replace the two explicitly typed locals:

```csharp
        (MemoryRasterSink Sink, byte[]? Icc) managed;
        (MemoryRasterSink Sink, byte[]? Icc) wic;
```

with:

```csharp
        (MemoryRasterSink Sink, byte[]? Icc, MetadataBlocks Blocks) managed;
        (MemoryRasterSink Sink, byte[]? Icc, MetadataBlocks Blocks) wic;
```

The other tests read `.Sink` and `.Icc` by name through `var` or member access, so they compile unchanged. `WicDecoder.ReadFrameMetadata` and `WicMetadataBlocks.Read` are internal to `Darkraise.Win32UI`, which grants its internals to this test project.

- [ ] **Step 2: Run the probe and read what WIC reports**

Run: `tools/test.sh --project win32ui Probe_WhatWicReadsFromAPngsMetadata`
Expected: FAIL by design; the failure message is one line `written: ... | managed: ... | WIC: ...`. Copy it into the task report. The managed side reads back exactly the written EXIF and XMP bytes with orientation 1 (`PngChunkReaderTests` pins that reader).

Then decide:
- (a) The managed and WIC orientations differ: stop and report BLOCKED with the probe line. That is a defect (one decoder drops or invents a PNG's orientation), which the controller files as a closeout register row; do not paper over it here.
- (b) WIC's EXIF hex equals the written EXIF hex and WIC's XMP hex equals the written XMP hex: take Branch A.
- (c) Otherwise: take Branch B.

- [ ] **Step 3: Compare in Difference, delete the probe, add the fact**

Delete the method `Probe_WhatWicReadsFromAPngsMetadata`.

In `Difference`, replace:

```csharp
        if (!(managed.Icc ?? []).AsSpan().SequenceEqual(wic.Icc ?? []))
            return $"ICC profile: managed {managed.Icc?.Length ?? 0} bytes, WIC {wic.Icc?.Length ?? 0} bytes";
        return null;
    }
```

with, for Branch A:

```csharp
        if (!(managed.Icc ?? []).AsSpan().SequenceEqual(wic.Icc ?? []))
            return $"ICC profile: managed {managed.Icc?.Length ?? 0} bytes, WIC {wic.Icc?.Length ?? 0} bytes";
        if (managed.Sink.ExifOrientation != wic.Sink.ExifOrientation)
            return $"EXIF orientation: managed {managed.Sink.ExifOrientation}, WIC {wic.Sink.ExifOrientation}";
        // WIC reads a PNG's eXIf and XMP iTXt as the bytes the file holds (probe, <today's date>), so it is the oracle
        // for them too.
        if (!(managed.Blocks.Exif ?? []).AsSpan().SequenceEqual(wic.Blocks.Exif ?? []))
            return $"EXIF block: managed {managed.Blocks.Exif?.Length ?? 0} bytes, WIC {wic.Blocks.Exif?.Length ?? 0} bytes";
        if (!(managed.Blocks.Xmp ?? []).AsSpan().SequenceEqual(wic.Blocks.Xmp ?? []))
            return $"XMP packet: managed {managed.Blocks.Xmp?.Length ?? 0} bytes, WIC {wic.Blocks.Xmp?.Length ?? 0} bytes";
        return null;
    }
```

or, for Branch B (fill the two `<...>` with what the probe line showed for WIC, `none` for an empty hex):

```csharp
        if (!(managed.Icc ?? []).AsSpan().SequenceEqual(wic.Icc ?? []))
            return $"ICC profile: managed {managed.Icc?.Length ?? 0} bytes, WIC {wic.Icc?.Length ?? 0} bytes";
        if (managed.Sink.ExifOrientation != wic.Sink.ExifOrientation)
            return $"EXIF orientation: managed {managed.Sink.ExifOrientation}, WIC {wic.Sink.ExifOrientation}";
        // The EXIF and XMP blocks are not compared: WIC does not read a PNG's eXIf and XMP iTXt as the bytes the file
        // holds (probe, <today's date>: WIC exif <WIC exif hex or none>, xmp <WIC xmp hex or none>), so it cannot be
        // the oracle for them. PngChunkReaderTests pins the managed reader's eXIf and XMP instead.
        return null;
    }
```

In both branches, add this fact directly after `AnEmbeddedProfile_IsTheOneWicReports`:

```csharp
    [Fact]
    public void AnEmbeddedExifBlockAndXmpPacket_DecodeAsWicDecodesThem() => Assert.Null(Difference(ExifAndXmpFixture().File));
```

- [ ] **Step 4: Run the class, then show the new comparisons red against faults**

Run: `tools/test.sh --project win32ui PngWicParityTests`
Expected: PASS, including `EveryPngInTheRepository_DecodesAsWicDecodesIt`. In Branch A, if that walk fails only with `EXIF block:` or `XMP packet:` lines for repository files, WIC is not an exact oracle for every file: switch to Branch B, keep the probe's evidence in its comment, and add the failing file names to the task report.

Fault 1 (both branches): in `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs`, in `Decode`, change `sink.Begin(new SizeI(header.Width, header.Height), converter.OutputFormat);` to `sink.Begin(new SizeI(header.Width, header.Height), converter.OutputFormat, exifOrientation: 6);`. Run `tools/test.sh --project win32ui AnEmbeddedExifBlockAndXmpPacket_DecodeAsWicDecodesThem`.
Expected: FAIL: `Assert.Null() Failure: Value is not null`, `Actual: "EXIF orientation: managed 6, WIC 1"`. Restore it.

Fault 2 (Branch A only): in the same file, change `return new PngDecodeResult(png.IccProfile, new MetadataBlocks(png.Exif, png.Xmp));` to `return new PngDecodeResult(png.IccProfile, new MetadataBlocks(null, png.Xmp));`. Run the same command.
Expected: FAIL: `Actual: "EXIF block: managed 0 bytes, WIC 26 bytes"`. Restore it; `git diff --stat src` prints nothing.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs
git add tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs
git commit -m "test(imaging): compare PNG metadata with WIC"
```

### Task 19: TileRasterSink rents its band buffer only when a row is copied

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.cs:32-85`
- Test: `tests/Darkraise.Tests/Imaging/Formats/TileRasterSinkTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-34-2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

`Begin` always rents `_stride * BandRows` bytes from the pool, even when every row then takes the direct path (whole aligned bands at the image's own stride, as the WIC decoder writes them), so the buffer is rented and never used. It is now rented on the first row that needs the copy. No decoded tile changes; `AnyRowChunking_WritesTheTilesTheBandLoopWrites` pins the tiles. A test seam reports whether the sink holds the buffer.

- [ ] **Step 1: Add the seam and write the failing tests**

In `src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.cs`, add this member directly after the field declarations (after `private SizeI _destSize;`):

```csharp

    internal bool HoldsBandBufferForTest => _band is not null;
```

In `tests/Darkraise.Tests/Imaging/Formats/TileRasterSinkTests.cs`, add these tests directly after `AnyRowChunking_WritesTheTilesTheBandLoopWrites`:

```csharp
    [Fact]
    public void RowsThatAllTakeTheDirectPath_NeverRentTheBandBuffer()
    {
        var size = new SizeI(300, 600);
        int stride = size.Width * 4;
        using var sink = new TileRasterSink(NewStore());
        sink.Begin(size, TileFormat.Bgra8);

        sink.WriteRows(0, size.Height, new byte[stride * size.Height], stride);

        Assert.False(sink.HoldsBandBufferForTest);
    }

    [Fact]
    public void ARowThatNeedsTheCopy_RentsTheBandBuffer()
    {
        var size = new SizeI(300, 600);
        int stride = size.Width * 4;
        using var sink = new TileRasterSink(NewStore());
        sink.Begin(size, TileFormat.Bgra8);

        sink.WriteRows(0, 1, new byte[stride], stride);

        Assert.True(sink.HoldsBandBufferForTest);
    }
```

- [ ] **Step 2: Run the tests to verify the first fails**

Run: `tools/test.sh --project core TileRasterSinkTests`
Expected: FAIL: `RowsThatAllTakeTheDirectPath_NeverRentTheBandBuffer`, `Assert.False() Failure` (`Begin` rented it). `ARowThatNeedsTheCopy_RentsTheBandBuffer` and the existing tests pass.

- [ ] **Step 3: Rent lazily**

In `Begin`, delete the line:

```csharp
        _band = ArrayPool<byte>.Shared.Rent(_stride * BandRows);
```

In `WriteRows`, replace:

```csharp
        if (_writer is null || _band is null)
            throw new InvalidOperationException("Begin has not been called on this sink.");
```

with:

```csharp
        if (_writer is null)
            throw new InvalidOperationException("Begin has not been called on this sink.");
```

and replace:

```csharp
            pixels.Slice(row * stride, _stride).CopyTo(_band.AsSpan(_bandFill * _stride, _stride));
```

with:

```csharp
            // Rented on the first row that needs the copy: a decoder whose rows all take the path above never needs it.
            _band ??= ArrayPool<byte>.Shared.Rent(_stride * BandRows);
            pixels.Slice(row * stride, _stride).CopyTo(_band.AsSpan(_bandFill * _stride, _stride));
```

`Flush` reads `_band` only when `_bandFill > 0`, which only the copy path sets, and `Dispose` already returns the buffer only when it is not null.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core TileRasterSink`
Expected: PASS: `TileRasterSinkTests` and `TileRasterSinkOrientationTests`.

Run: `tools/test.sh --project core Decoder`
Expected: PASS: `PngDecoderTests` and `BmpDecoderTests`, which decode through the sink.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.cs tests/Darkraise.Tests/Imaging/Formats/TileRasterSinkTests.cs
git add src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.cs tests/Darkraise.Tests/Imaging/Formats/TileRasterSinkTests.cs
git commit -m "refactor(imaging): rent the band buffer lazily"
```

### Task 20: A PNG chunk's CRC is computed without copying the chunk

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Dfp/Crc32.cs:10-16`
- Modify: `src/Darkraise/Imaging/Formats/Png/PngEncoder.cs:65-76` (`WriteChunk`)
- Test: `tests/Darkraise.Tests/Imaging/Formats/Crc32Tests.cs` (new)

**Interfaces:**
- Consumes: nothing
- Produces: nothing (`Crc32.Compute(first, second)` is used only by `PngEncoder`)

**Triage:** XP-50-2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

`PngEncoder.WriteChunk` allocates `new byte[4 + data.Length]` for every chunk, a mebibyte per IDAT chunk, only so the CRC can run over the type and data together. A two-part `Crc32.Compute` runs over both without joining them, and the chunk writes its type and data straight to the stream. The bytes written are the same: `PngChunkReader` rejects a critical chunk whose CRC is wrong, so every `PngEncoderTests` decode would fail otherwise.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Imaging/Formats/Crc32Tests.cs`:

```csharp
using Darkraise.Imaging.Formats.Dfp;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class Crc32Tests
{
    [Fact]
    public void TheCheckValue_IsTheIeeeOne() => Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void TwoParts_GiveTheCrcOfTheirConcatenation(int split)
    {
        ReadOnlySpan<byte> whole = "123456789"u8;

        Assert.Equal(Crc32.Compute(whole), Crc32.Compute(whole[..split], whole[split..]));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project core Crc32Tests`
Expected: FAIL at build: `error CS1501: No overload for method 'Compute' takes 2 arguments`.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise/Imaging/Formats/Dfp/Crc32.cs`, replace:

```csharp
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
            crc = (crc >> 8) ^ Table[(crc ^ b) & 0xFF];
        return crc ^ 0xFFFFFFFFu;
    }
```

with:

```csharp
    public static uint Compute(ReadOnlySpan<byte> data) => Update(0xFFFFFFFFu, data) ^ 0xFFFFFFFFu;

    /// <summary>The CRC of <paramref name="first"/> followed by <paramref name="second"/>, without joining them.</summary>
    public static uint Compute(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second) =>
        Update(Update(0xFFFFFFFFu, first), second) ^ 0xFFFFFFFFu;

    private static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data)
            crc = (crc >> 8) ^ Table[(crc ^ b) & 0xFF];
        return crc;
    }
```

In `src/Darkraise/Imaging/Formats/Png/PngEncoder.cs`, replace `WriteChunk`:

```csharp
    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        byte[] typed = new byte[4 + data.Length];
        type.CopyTo(typed);
        data.CopyTo(typed.AsSpan(4));
        output.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32.Compute(typed));
        output.Write(word);
    }
```

with:

```csharp
    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        output.Write(type);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32.Compute(type, data));
        output.Write(word);
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core Crc32Tests`
Expected: PASS (4 tests).

Run: `tools/test.sh --project core Png`
Expected: PASS: `PngEncoderTests`, `PngChunkReaderTests`, `PngDecoderTests` and the PNG export tests, so every chunk the encoder writes still carries a valid CRC.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Formats/Dfp/Crc32.cs src/Darkraise/Imaging/Formats/Png/PngEncoder.cs tests/Darkraise.Tests/Imaging/Formats/Crc32Tests.cs
git add src/Darkraise/Imaging/Formats/Dfp/Crc32.cs src/Darkraise/Imaging/Formats/Png/PngEncoder.cs tests/Darkraise.Tests/Imaging/Formats/Crc32Tests.cs
git commit -m "refactor(imaging): CRC a PNG chunk without a copy"
```

### Task 21: Explain the SessionLock platform split and the adapter's dispose flag

**Files:**
- Modify: `src/Darkraise/Imaging/Recovery/SessionLock.cs:13`
- Modify: `src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs:15`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-42, XP-35-1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

`SessionLock`'s `//` block says `IsDead` is authoritative, and its `<remarks>` say it is not on Unix without flock, with neither pointing at the other (XP-42). `ExportServiceAdapter._disposed` guards nothing, because the adapter owns nothing to release, but darkfoto's `DocumentSurfacePortsTests` reads it by reflection to check that a closing surface disposes its export adapter, so it stays, and now says why (XP-35-1). Removing it needs a darkfoto change. Comments only.

- [ ] **Step 1: Add the comments**

In `src/Darkraise/Imaging/Recovery/SessionLock.cs`, replace:

```csharp
// for both a crash and a clean shutdown (which reaches the same state by disposing the handle instead).
```

with:

```csharp
// for both a crash and a clean shutdown (which reaches the same state by disposing the handle instead).
// Linux and macOS differ: see the remarks below, where an flock that is skipped makes IsDead a heuristic.
```

In `src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs`, replace:

```csharp
    private bool _disposed;
```

with:

```csharp
    // Guards nothing, since the adapter owns nothing to release. darkfoto's DocumentSurfacePortsTests reads it by
    // reflection to check that a closing surface disposes its export adapter, so it stays until that test changes.
    private bool _disposed;
```

- [ ] **Step 2: Build both projects**

Run: `tools/build.sh src/Darkraise/Darkraise.csproj` and then `tools/build.sh src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj`
Expected: both report no error. `git diff --stat` lists the two files, comment lines only.

- [ ] **Step 3: Commit**

```bash
csharpier format src/Darkraise/Imaging/Recovery/SessionLock.cs src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs
git add src/Darkraise/Imaging/Recovery/SessionLock.cs src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs
git commit -m "docs(imaging): explain SessionLock and _disposed"
```

### Task 22: EvaluateNot returns bool and ResolvedPath says when it loads

**Files:**
- Modify: `src/Darkraise/Text/Html/XPath/Expressions/FunctionCallExpression.cs:265`
- Modify: `src/Darkraise/Settings/SettingsStore.cs:73-82` (summary of `ResolvedPath`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-72, XP-138-1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

`EvaluateNot` returns `object` while its sibling `EvaluateBoolean` returns `bool` (XP-72); its one caller is an arm of a switch that returns `object`, so the boxed value is the same. The `ResolvedPath` summary says the path is null until something has loaded or saved, but the getter calls `EnsureLoaded`, which always resolves it (XP-138-1). The property stays `string?`, since changing a public type is not a tidy change.

- [ ] **Step 1: Make the changes**

In `src/Darkraise/Text/Html/XPath/Expressions/FunctionCallExpression.cs`, replace:

```csharp
    private object EvaluateNot(XPathEvaluationContext context)
```

with:

```csharp
    private bool EvaluateNot(XPathEvaluationContext context)
```

In `src/Darkraise/Settings/SettingsStore.cs`, in the summary of `ResolvedPath`, replace:

```csharp
    /// The file this store reads and writes. Null until something has loaded or saved, since the
    /// path is resolved lazily.
```

with:

```csharp
    /// The file this store reads and writes. Reading it loads the store first when nothing has yet,
    /// so the path is resolved by the time it returns.
```

- [ ] **Step 2: Run the suites that cover them**

Run: `tools/test.sh --project core XPath`
Expected: PASS.

Run: `tools/test.sh --project core Settings`
Expected: PASS.

- [ ] **Step 3: Commit**

```bash
csharpier format src/Darkraise/Text/Html/XPath/Expressions/FunctionCallExpression.cs src/Darkraise/Settings/SettingsStore.cs
git add src/Darkraise/Text/Html/XPath/Expressions/FunctionCallExpression.cs src/Darkraise/Settings/SettingsStore.cs
git commit -m "refactor(core): tidy EvaluateNot and ResolvedPath"
```

### Task 23: Rename tests and names to the current types

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/Automation/WinEventHookTests.cs:58`, `:70`, `:78`
- Test: `tests/Darkraise.Win32UI.Tests/Automation/FileSystem/FileWatcherTests.cs:145`
- Test: `tests/Darkraise.Win32UI.Tests/Automation/Input/MouseTests.cs:82`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Formats/WicEncodeTests.cs:25`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Windows/WindowsImageCodecsTests.cs:110`
- Test: `tests/Darkraise.Tests/Imaging/Compositing/TextBackendThreadingTests.cs:15`, `:177`
- Test: `tests/Darkraise.Tests/Imaging/Text/FakeTextBackendTests.cs:36`, `:148-154`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-92-3, XP-55, XP-121-m2, XP-126-m2, XP-129-m1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

Test-only tidy, no assertion changes: test names that still use old type names (XP-92-3), a name that overstates what the test does, since the png and bmp rows encode with the managed encoders and only decode through WIC (XP-55), a needlessly fully qualified name (XP-121-m2: `Wic` is a class in `Darkraise.Win32UI.Imaging`, which the file imports, and no namespace or type named `Wic` exists under `Darkraise.Imaging.Tests`; `WicDecodeToSinkTests` already writes it short), an inline qualified `RectI` (XP-126-m2) and a helper between test methods (XP-129-m1).

- [ ] **Step 1: Rename and tidy**

- `WinEventHookTests.cs`: rename `WinEventArgs_RecordProperties` to `WinEventInfo_RecordProperties`, `WinEventArgs_Equality` to `WinEventInfo_Equality`, `WinEventArgs_Inequality` to `WinEventInfo_Inequality` (the type is `WinEventInfo`).
- `FileWatcherTests.cs`: rename `FileWatchEventArgs_Properties` to `FileWatchChange_Properties` (the type is `FileWatchChange`).
- `MouseTests.cs`: rename `ClickEx_X1_UsesTheXButtonData` to `ClickWith_X1_UsesTheXButtonData` (the method is `Mouse.ClickWith`).
- `WicEncodeTests.cs`: rename `Encode_Then_Decode_IsLossless_ForLosslessFormats` to `ALosslessFile_DecodesThroughWicWithoutLoss`.
- `WindowsImageCodecsTests.cs`: replace `Darkraise.Win32UI.Imaging.Wic.ContainerFormatJpeg,` with `Wic.ContainerFormatJpeg,`.
- `TextBackendThreadingTests.cs`: add `using RectI = Darkraise.Imaging.Primitives.RectI;` after `using Xunit;`, and replace `new Darkraise.Imaging.Primitives.RectI(0, 0, 64, 32)` with `new RectI(0, 0, 64, 32)`. The alias settles the clash between `Darkraise.Imaging.Primitives.RectI` and `Darkraise.Imaging.Testing.RectI`, both imported.
- `FakeTextBackendTests.cs`: cut the method `private static void AssertRect(RectD expected, RectD actual)` (its four `Assert.Equal` lines and braces) from between `HitTestTextRange_GivesOneRectPerLine` and `RasterizeToBuffer_At16Bits_ExpandsEachSampleBy257`, and paste it, followed by one blank line, directly after the line `private static int AlphaAt(RectI region, int x, int y) => ...;`, with the other helpers.

Then check that no old name is left:

```bash
rg -n "WinEventArgs_|FileWatchEventArgs_|ClickEx_X1|Encode_Then_Decode_IsLossless|Darkraise\.Win32UI\.Imaging\.Wic\.ContainerFormatJpeg|Darkraise\.Imaging\.Primitives\.RectI\(" tests/Darkraise.Win32UI.Tests/Automation tests/Darkraise.Win32UI.Tests/Imaging/Formats/WicEncodeTests.cs tests/Darkraise.Win32UI.Tests/Imaging/Windows/WindowsImageCodecsTests.cs tests/Darkraise.Tests/Imaging/Compositing/TextBackendThreadingTests.cs; echo "exit $?"
```

Expected: `exit 1` (no match).

- [ ] **Step 2: Run the renamed tests**

Run: `tools/test.sh --project win32ui WinEventInfo_`, then `tools/test.sh --project win32ui FileWatchChange_Properties`, `tools/test.sh --project win32ui ClickWith_X1`, `tools/test.sh --project win32ui ALosslessFile_DecodesThroughWicWithoutLoss`, `tools/test.sh --project win32ui WindowsImageCodecsTests`
Expected: each PASS, with 3, 1, 1, 3 and the class's tests run.

Run: `tools/test.sh --project core TextBackendThreadingTests`, then `tools/test.sh --project core FakeTextBackendTests`
Expected: both PASS.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/Automation/WinEventHookTests.cs tests/Darkraise.Win32UI.Tests/Automation/FileSystem/FileWatcherTests.cs tests/Darkraise.Win32UI.Tests/Automation/Input/MouseTests.cs tests/Darkraise.Win32UI.Tests/Imaging/Formats/WicEncodeTests.cs tests/Darkraise.Win32UI.Tests/Imaging/Windows/WindowsImageCodecsTests.cs tests/Darkraise.Tests/Imaging/Compositing/TextBackendThreadingTests.cs tests/Darkraise.Tests/Imaging/Text/FakeTextBackendTests.cs
git add tests/Darkraise.Win32UI.Tests/Automation/WinEventHookTests.cs tests/Darkraise.Win32UI.Tests/Automation/FileSystem/FileWatcherTests.cs tests/Darkraise.Win32UI.Tests/Automation/Input/MouseTests.cs tests/Darkraise.Win32UI.Tests/Imaging/Formats/WicEncodeTests.cs tests/Darkraise.Win32UI.Tests/Imaging/Windows/WindowsImageCodecsTests.cs tests/Darkraise.Tests/Imaging/Compositing/TextBackendThreadingTests.cs tests/Darkraise.Tests/Imaging/Text/FakeTextBackendTests.cs
git commit -m "test: rename tests to current type names"
```

### Task 24: Delete the Portable trait and the editor's recovery-root forwarder

**Files:**
- Delete: `tests/Darkraise.Tests/Imaging/PortableAttribute.cs`
- Test: the 15 files under `tests/Darkraise.Tests` that carry a `[Portable]` line (21 lines: `AtomicFileTests.cs` 3, `RelaunchTests.cs` 4, `ClipboardCodecTests.cs` 2, one each in `BmpDecoderTests.cs`, `BuiltInCodecOpenTests.cs`, `DfpWriterTests.cs`, `ExportServiceTests.cs`, `IoErrorsTests.cs`, `PngChunkReaderTests.cs`, `PngDecoderTests.cs`, `PngEncoderTests.cs`, `PngFiltersTests.cs`, `PngRowConverterTests.cs`, `PortableEngineRoundTripTests.cs`, `HardwareFingerprintTests.cs`)
- Modify: `tests/Darkraise.Imaging.Editor.Tests/TestRecoveryRootInitializer.cs:12`
- Test: `tests/Darkraise.Imaging.Editor.Tests/TestRecoveryRootInitializerTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-95-2, XP-95-5

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

`PortableAttribute` says "the portable CI job runs exactly the tests that carry this trait", which is no longer true: `portable-tests.yml` runs the whole suite and filters out only `Category=Timing` and `Category=Corpus`, so the trait marks nothing anyone reads (XP-95-2). The editor tests' `TestRecoveryRootInitializer.RecoveryRootVariable` only forwards `TestRecoveryRoot.Variable` (XP-95-5). Test-only tidy.

- [ ] **Step 1: Confirm nothing reads the trait**

```bash
rg -n "Category=Portable|\"Portable\"" .github tools tests --glob '!tests/Darkraise.Tests/Imaging/PortableAttribute.cs'; echo "exit $?"
```

Expected: `exit 1` (no workflow, script or test filters on it).

- [ ] **Step 2: Delete the trait and its uses**

```bash
git rm -q tests/Darkraise.Tests/Imaging/PortableAttribute.cs
rg -l --path-separator / '^\s*\[Portable\]\s*$' tests/Darkraise.Tests | xargs sed -i '/^\s*\[Portable\]\s*$/d'
rg -n '\[Portable\]|PortableAttribute' tests; echo "exit $?"
git diff HEAD --stat -- tests/Darkraise.Tests | tail -1
```

Expected: the search prints nothing and `exit 1`; the stat line reports 16 files changed (15 edited, 1 deleted), with only deletions: the 21 `[Portable]` lines and the deleted file's lines. (`--path-separator /` keeps `xargs` from reading Windows backslashes as escapes.)

- [ ] **Step 3: Remove the forwarder**

In `tests/Darkraise.Imaging.Editor.Tests/TestRecoveryRootInitializer.cs`, delete the line:

```csharp
    internal static string RecoveryRootVariable => TestRecoveryRoot.Variable;
```

and the blank line after it. In `tests/Darkraise.Imaging.Editor.Tests/TestRecoveryRootInitializerTests.cs`, add `using Darkraise.Imaging.Testing;` after `using Darkraise.Imaging;`, and replace `TestRecoveryRootInitializer.RecoveryRootVariable` with `TestRecoveryRoot.Variable`.

- [ ] **Step 4: Run the suites**

Run: `tools/test.sh --project core Imaging` (add `--exclude-trait Category=Corpus` if the LFS corpus is not checked out, that is if `git lfs ls-files` marks its files with `-` rather than `*`)
Expected: PASS; the trait only labelled tests, so the same tests run.

Run: `tools/test.sh --project editor TestRecoveryRootInitializerTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format $(git diff --name-only -- tests/Darkraise.Tests tests/Darkraise.Imaging.Editor.Tests | rg '\.cs$')
git add -A tests/Darkraise.Tests tests/Darkraise.Imaging.Editor.Tests/TestRecoveryRootInitializer.cs tests/Darkraise.Imaging.Editor.Tests/TestRecoveryRootInitializerTests.cs
git commit -m "test: drop the Portable trait and a forwarder"
```

### Task 25: DirectWrite point text is aligned about its anchor

**Files:**
- Modify: `src/Darkraise.Win32UI/Imaging/Text/TextLayoutBuilder.cs:16-17` (constant comment), `:57-60` (point-text box)
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs` (after `Metrics_PlusAnchor_IsTheContentBounds`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 26

**Triage:** CR-26

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

Suspected, not yet seen (closeout row 26): point text has no wrapping box, so `TextLayoutBuilder` gives DirectWrite a 1,000,000 px wide one, and DirectWrite places a centred line in the middle of its box and a right-aligned one at its far edge. Centred point text would then start about 500,000 px right of its anchor and right-aligned text about 1,000,000 px. The engine's text design (darkfoto `docs/design/07-text-shapes-styles.md`, Point text) says alignment positions lines relative to the anchor. Step 2 decides: the fix is made only if the test is red. The fix gives point text a zero-width box with wrapping off, so DirectWrite aligns each line about x = 0, the anchor; whether DirectWrite aligns an overflowing line that way is checked by the same test.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs`, add this test directly after `Metrics_PlusAnchor_IsTheContentBounds`:

```csharp
    // Point text has no box, and its alignment places each line about the anchor: starting at it, centred on it,
    // or ending at it (doc 07, Point text).
    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Right)]
    public void PointText_IsAlignedAboutItsAnchor(TextAlignment alignment)
    {
        var point = Point();
        var content = point with { Style = point.Style with { Alignment = alignment }, Anchor = new PointD(400, 8) };
        using var layout = new DirectWriteTextBackend().CreateLayout(content, TextParametricContent.DefaultPpi);
        var m = layout.Metrics;
        double expectedLeft = alignment switch
        {
            TextAlignment.Center => -m.Width / 2,
            TextAlignment.Right => -m.Width,
            _ => 0,
        };

        Assert.True(
            Math.Abs(m.X - expectedLeft) < 1,
            $"{alignment}: the line starts {m.X:F1} px from the anchor, expected about {expectedLeft:F1}"
        );

        var region = new RectI(0, 0, 800, 128);
        var pixels = new byte[region.Width * region.Height * 4];
        layout.RasterizeToBuffer(region, 1.0, pixels, TileFormat.Bgra8, CancellationToken.None);
        Assert.Contains(pixels, b => b != 0);
    }
```

- [ ] **Step 2: Run the test to see whether the suspicion holds**

Run: `tools/test.sh --project win32ui PointText_IsAlignedAboutItsAnchor`
Expected (reasoned from DirectWrite's alignment within the layout width): FAIL on the `Center` row (`the line starts about 499,9xx px from the anchor`) and the `Right` row (about 999,9xx); the `Left` row passes. Copy the three rows' outcomes into the task report.
- If `Center` and `Right` fail: the defect is real; go on to Step 3.
- If all three pass: the suspicion is false. Skip Steps 3 and 4, and commit the test alone with Step 5's second commit line, as a pin.

- [ ] **Step 3: Give point text a zero-width box**

In `src/Darkraise.Win32UI/Imaging/Text/TextLayoutBuilder.cs`, replace:

```csharp
    // Point text has no wrapping box; a large finite extent stands in for "unbounded" so wrapping never triggers.
    private const float UnboundedExtent = 1_000_000f;
```

with:

```csharp
    // Point text has no box height; a large finite extent stands in for "unbounded".
    private const float UnboundedExtent = 1_000_000f;
```

and replace:

```csharp
            (float maxWidth, float maxHeight) =
                content.Kind == TextKind.Paragraph
                    ? ((float)content.BoxSize.Width, (float)content.BoxSize.Height)
                    : (UnboundedExtent, UnboundedExtent);
```

with:

```csharp
            // Point text gets a zero-width box with wrapping off: DirectWrite aligns each line to that box's start,
            // centre or end, all at x = 0, which is the anchor. A wide stand-in box would put centred and
            // right-aligned lines half or all of its width away from the anchor.
            (float maxWidth, float maxHeight) =
                content.Kind == TextKind.Paragraph
                    ? ((float)content.BoxSize.Width, (float)content.BoxSize.Height)
                    : (0f, UnboundedExtent);
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui PointText_IsAlignedAboutItsAnchor`
Expected: PASS, all three rows. If `Center` or `Right` still fails, DirectWrite does not align an overflowing line about a zero-width box: restore the file, and report BLOCKED with the rows' messages instead of trying another approach.

Run: `tools/test.sh --project win32ui DirectWriteTextBackendTests`, then `tools/test.sh --project win32ui TextRenderTests`
Expected: both PASS: left-aligned point text, which every existing golden uses, starts at x = 0 either way.

Run: `tools/test.sh --project editor Text`
Expected: PASS.

- [ ] **Step 5: Commit**

When Step 3 was made (the defect was real):

```bash
csharpier format src/Darkraise.Win32UI/Imaging/Text/TextLayoutBuilder.cs tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs
git add src/Darkraise.Win32UI/Imaging/Text/TextLayoutBuilder.cs tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs
git commit -m "fix(imaging): align point text about its anchor"
```

When Step 2 passed on all three rows (no defect), commit the test alone:

```bash
csharpier format tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs
git add tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs
git commit -m "test(imaging): pin point-text alignment"
```

### Task 26: A file tagged with a CMYK or Gray profile opens as sRGB

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs:529-548` (`ResolveEmbeddedProfile`)
- Test: `tests/Darkraise.Tests/Imaging/Formats/BuiltInCodecOpenTests.cs` (after `OpenAsync_APng_CarriesItsProfileExifAndXmp`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 28

**Triage:** CR-28

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

Closeout row 28: every single-surface open (JPEG, TIFF and GIF through WIC, and the managed PNG) hands its embedded profile to `ResolveEmbeddedProfile`, which registers whatever `IccProfileReader` parses. The reader parses CMYK and Gray profiles too (with sRGB stand-in primaries and curves, `IccProfileReader.cs:57-65`), so a CMYK JPEG, whose pixels WIC has already converted to RGB, opens as a document tagged with a CMYK profile. The engine's rule is that a CMYK or Gray profile is never a document's own profile (`ProfileCommandRules.RequireAssignable`, doc 03:49, `src/Darkraise/Imaging/Documents/Commands/ProfileCommands.cs:300-316`); the open now applies the same rule and keeps the document sRGB. The test opens a PNG, which reaches the same method through the managed decoder, so it runs on every OS; the CMYK profile is the sRGB fixture with its header colour-space field set to `CMYK`, which is all the reader reads for a non-RGB space.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Tests/Imaging/Formats/BuiltInCodecOpenTests.cs`, add `using System.Buffers.Binary;` as the first using, and add this test directly after `OpenAsync_APng_CarriesItsProfileExifAndXmp`:

```csharp
    // Doc 03: a CMYK or Gray profile is never a document's own profile; the decoder has already given RGB pixels.
    [Theory]
    [InlineData("cmyk")]
    [InlineData("gray")]
    public async Task OpenAsync_AFileTaggedWithANonRgbProfile_OpensAsSRgb(string space)
    {
        await using var engine = NewEngine();
        byte[] profile = space == "gray" ? IccFixtures.Bytes("gray.icc") : (byte[])IccTestProfiles.SRgb().Clone();
        if (space == "cmyk")
            BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(16), 0x434D594B); // the header's colour space: 'CMYK'

        var revision = await OpenAsync(
            engine,
            ".png",
            PngFixture.Encode(8, 6, 8, 6, false, PngFixture.Samples(8, 6, 8, 6), extra: [PngFixture.Iccp(profile)])
        );

        Assert.Equal(ColorProfileId.SRgb, revision.Profile);
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project core OpenAsync_AFileTaggedWithANonRgbProfile_OpensAsSRgb`
Expected: FAIL on both rows: `Assert.Equal() Failure`, expected the sRGB id, actual the registered `icc:` id of the CMYK or Gray profile.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`, replace the comment and body of `ResolveEmbeddedProfile`:

```csharp
        // An embedded profile the colour engine can parse becomes the document's working profile;
        // anything it refuses (LUT-based, an exotic colour space, corrupt bytes) leaves the document
        // sRGB rather than failing the open, because a readable image with a suspect profile is
        // still worth opening.
        private ColorProfileId ResolveEmbeddedProfile(byte[]? iccBytes)
        {
            if (iccBytes is null || iccBytes.Length == 0)
            {
                return ColorProfileId.SRgb;
            }

            try
            {
                return _runtime.Color.RegisterProfile(iccBytes).Id;
            }
            catch (Exception ex) when (ex is FileFormatException)
            {
                return ColorProfileId.SRgb;
            }
        }
```

with:

```csharp
        // An embedded RGB profile the colour engine can parse becomes the document's working profile;
        // anything it refuses (LUT-based, an exotic colour space, corrupt bytes) leaves the document
        // sRGB rather than failing the open, because a readable image with a suspect profile is
        // still worth opening. A CMYK or Gray profile parses but is never a document's own profile
        // (doc 03, ProfileCommandRules), and the decoder has already handed over RGB pixels, so it
        // leaves the document sRGB too.
        private ColorProfileId ResolveEmbeddedProfile(byte[]? iccBytes)
        {
            if (iccBytes is null || iccBytes.Length == 0)
            {
                return ColorProfileId.SRgb;
            }

            try
            {
                var profile = ColorEngine.LoadProfile(iccBytes);
                if (profile.ColorSpace != ColorSpaceClass.Rgb)
                {
                    return ColorProfileId.SRgb;
                }
                return _runtime.Color.EnsureRegistered(profile).Id;
            }
            catch (Exception ex) when (ex is FileFormatException)
            {
                return ColorProfileId.SRgb;
            }
        }
```

`EnsureRegistered` registers a parsed profile exactly as `RegisterProfile` does (`ColorEngine.cs`, `_loaded.GetOrAdd`). If the file does not already import `Darkraise.Imaging.Color`, add `using Darkraise.Imaging.Color;`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core BuiltInCodecOpenTests`
Expected: PASS: both new rows, and `OpenAsync_APng_CarriesItsProfileExifAndXmp` still registers its RGB profile.

Run: `tools/test.sh --project core Imaging.Tests.Color`, then `tools/test.sh --project win32ui SystemCodecOpenTests`
Expected: both PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Formats/DocumentManager.Open.cs tests/Darkraise.Tests/Imaging/Formats/BuiltInCodecOpenTests.cs
git add src/Darkraise/Imaging/Formats/DocumentManager.Open.cs tests/Darkraise.Tests/Imaging/Formats/BuiltInCodecOpenTests.cs
git commit -m "fix(imaging): open non-RGB tagged files as sRGB"
```

### Task 27: tools/warnings.sh accepts repository-relative prefixes

**Files:**
- Modify: `tools/warnings.sh:9` (help line), `:36` (after the project check)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 29

**Triage:** CR-29

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

Closeout row 29: the script strips each warning's path up to `src/<project>/` and then matches the prefixes against what is left, so a repository-relative prefix such as `src/Darkraise/Imaging/` matches nothing and the run reports `total: 0`, which reads as clean. Each prefix now has a leading `src/<project>/` (and `./`) removed first, so both forms name the same files.

- [ ] **Step 1: Add a deliberate warning, and show the gap**

Core builds clean (Assumptions), so the check needs a warning to find. In `src/Darkraise/Imaging/Formats/IoErrors.cs`, add this line directly after `internal static class IoErrors` and its `{`:

```csharp
    private static int _deliberateWarning;
```

It raises CS0169 (a private field that is never used). `tools/warnings.sh` builds with `-p:TreatWarningsAsErrors=false`, so the warning is listed instead of failing the build. Then:

```bash
tools/warnings.sh core Imaging/Formats/ | tail -1
tools/warnings.sh core src/Darkraise/Imaging/Formats/ | tail -1
```

Expected: the first prints `total: 1` (the CS0169 line above it names `Imaging/Formats/IoErrors.cs`); the second prints `total: 0` (the gap). Keep the field until Step 3 is done.

- [ ] **Step 2: Normalise the prefixes**

In `tools/warnings.sh`, replace the help line:

```bash
#   tools/warnings.sh core Text/Epub/ Games/          only files under these prefixes (relative to the project)
```

with:

```bash
#   tools/warnings.sh core Text/Epub/ Games/          only files under these prefixes (relative to the project, or src/<project>/...)
```

and directly after the line:

```bash
[ $EXCEPT -eq 1 ] && [ -z "$PREFIXES" ] && bad_arguments "--except needs at least one path prefix"
```

insert:

```bash
# Warnings are matched by their path inside the project, so a repository-relative prefix (src/<project>/...) loses
# that part first; without it, such a prefix matched nothing and the run read as clean.
NORMALISED=""
for prefix in $PREFIXES; do
  prefix=${prefix//\\//}
  prefix=${prefix#./}
  NORMALISED="$NORMALISED ${prefix#"src/$NAME/"}"
done
PREFIXES=$NORMALISED
```

`src/Darkraise.Win32UI/...` keeps its prefix under `core`, because it does not start with `src/Darkraise/`.

- [ ] **Step 3: Verify**

```bash
bash -n tools/warnings.sh && echo SYNTAX-OK
tools/warnings.sh core Imaging/Formats/ | tail -1
tools/warnings.sh core src/Darkraise/Imaging/Formats/ | tail -1
tools/warnings.sh core ./src/Darkraise/Imaging/Formats/ | tail -1
tools/warnings.sh core --except src/Darkraise/Imaging/ | tail -1
```

Expected: `SYNTAX-OK`, then `total: 1` three times, then `total: 0` (the `--except` form now excludes the warning's folder too).

Remove the `_deliberateWarning` line from `IoErrors.cs`; `git diff --stat src` prints nothing, and `tools/warnings.sh core | tail -1` prints `total: 0`.

- [ ] **Step 4: Commit**

```bash
git add tools/warnings.sh
git commit -m "fix(tools): accept repo-relative warning prefixes"
```

### Task 28: Rewrap the CHANGELOG, move the benchmark bullet and record the fixes

**Files:**
- Modify: `CHANGELOG.md` (the `[Unreleased]` Added and Fixed sections)

**Interfaces:**
- Consumes: `TextBackendUnavailableException` (Contracts, Task 3)
- Produces: nothing

**Triage:** XP-22, XP-135-m1, XP-135-m2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

Five lines run past 130 columns or past their neighbours (XP-22, XP-135-m1); the benchmark rows bullet sits mid-list under Added instead of next to the benchmark harness bullet it extends (XP-135-m2). The plan's public changes get their entries: the typed text refusal and the port's documented throw (Tasks 3 and 4), EDQUOT (Task 1), `Coord.ToString` (Task 8), non-RGB embedded profiles (Task 26), and the point-text alignment if Task 25 fixed it. `CHANGELOG.md` has CRLF line endings; keep them. Find each passage by its text, since other plans may have added entries above it.

- [ ] **Step 1: Rewrap and move**

Replace:

```markdown
- `Darkraise.Imaging.Testing`: image comparison, tolerance tables, asset registers and a deterministic fake text backend for imaging tests, portable (`net10.0`)
  (not packed).
```

with:

```markdown
- `Darkraise.Imaging.Testing`: image comparison, tolerance tables, asset registers and a deterministic fake text
  backend for imaging tests, portable (`net10.0`) (not packed).
```

Delete this bullet (it moves below):

```markdown
- Benchmark rows `export.estimate.ms` (the size estimate's latency), `open.png24` and `export.png24` (a 24 MP PNG
  through the engine's own codec), gated on the reference machine.
```

Replace:

```markdown
- `Darkraise.Win32UI.Diagnostics.CrashDump` (in `Darkraise.Win32UI`): local minidumps of this process through a helper copy of the
  executable (`TryWriteSelf`, `TryRunHelper` for the helper's own `Main`) or of another process
  (`TryWriteFor`), retrying `ERROR_PARTIAL_COPY`. Moved from darkfoto.
```

with:

```markdown
- `Darkraise.Win32UI.Diagnostics.CrashDump` (in `Darkraise.Win32UI`): local minidumps of this process through a
  helper copy of the executable (`TryWriteSelf`, `TryRunHelper` for the helper's own `Main`) or of another process
  (`TryWriteFor`), retrying `ERROR_PARTIAL_COPY`. Moved from darkfoto.
```

Replace:

```markdown
- `Darkraise.Imaging.Benchmarks` (not packed): the engine's benchmark harness and its nineteen rows with
  their targets, moved from darkfoto (three more rows are added below), and `tools/bench-imaging.sh` to run them. `BenchmarkTargets.Load`
  reads several targets files, so a host measures the engine's rows beside its own.
```

with:

```markdown
- `Darkraise.Imaging.Benchmarks` (not packed): the engine's benchmark harness and its nineteen rows with
  their targets, moved from darkfoto, and `tools/bench-imaging.sh` to run them. `BenchmarkTargets.Load`
  reads several targets files, so a host measures the engine's rows beside its own.
- Benchmark rows `export.estimate.ms` (the size estimate's latency), `open.png24` and `export.png24` (a 24 MP PNG
  through the engine's own codec), gated on the reference machine.
```

Replace:

```markdown
- `Darkraise.Text.Ini` (and `.Core`) and `Darkraise.Text.Structured` (and `.Models`, `.Builders`): lookups that can miss and members that can be absent
  are now annotated nullable. `Block.Children` is now an empty list instead of null.
```

with:

```markdown
- `Darkraise.Text.Ini` (and `.Core`) and `Darkraise.Text.Structured` (and `.Models`, `.Builders`): lookups that
  can miss and members that can be absent are now annotated nullable. `Block.Children` is now an empty list
  instead of null.
```

Replace:

```markdown
- `Darkraise.Imaging`: a JPEG export stamps EXIF orientation 1 whenever it carries a metadata carrier or the
  document holds stored EXIF or XMP, under any metadata policy, as a TIFF export already did; a document reopened from a `.dfp` exported the
  source's rotation over pixels that were already turned upright. The `eXIf` block of a PNG source is stored
  on the document, but WIC does not accept its TIFF-header form, so a JPEG export does not carry it.
```

with:

```markdown
- `Darkraise.Imaging`: a JPEG export stamps EXIF orientation 1 whenever it carries a metadata carrier or the
  document holds stored EXIF or XMP, under any metadata policy, as a TIFF export already did; a document
  reopened from a `.dfp` exported the source's rotation over pixels that were already turned upright. The
  `eXIf` block of a PNG source is stored on the document, but WIC does not accept its TIFF-header form, so a
  JPEG export does not carry it.
```

- [ ] **Step 2: Record the plan's changes**

Directly before the line `### Changed` (the first one, which ends the `[Unreleased]` Added list), insert, after the last Added bullet:

```markdown
- `Darkraise.Imaging.Text.TextBackendUnavailableException`: what `Document.BeginTextEdit` throws when
  `EngineOptions.Text` is null. It derives from `NotSupportedException`, so a host that catches that keeps working;
  the editor now recognises the refusal by this type instead of by its message, and
  `IDocumentTextPort.BeginPointText` and `BeginParagraphText` are documented to throw it.

```

so that one blank line separates the new bullet from `### Changed`. Directly after the line `### Fixed` and its blank line, insert as the first three bullets:

```markdown
- `Darkraise.Imaging`: on Linux and macOS a save that fails because the user's disk quota is exhausted (EDQUOT)
  reports the disk-full error, as one that runs out of space already did, instead of a generic IO failure.
- `Darkraise.Win32UI.Automation`: `Coord.ToString` writes its fraction and reverse forms in the invariant culture,
  so `0.50f` reads the same under every locale.
- `Darkraise.Imaging`: a file whose embedded profile is CMYK or Gray (a CMYK JPEG, for one) opens as an sRGB
  document instead of one tagged with a profile no document may have.
```

and, only if `git log --format=%s master..HEAD` lists `fix(imaging): align point text about its anchor` (Task 25 found the defect), add as a fourth bullet:

```markdown
- `Darkraise.Win32UI`: the DirectWrite text backend places centred and right-aligned point text about its anchor,
  where it was drawn half or all of a 1,000,000 px box away.
```

- [ ] **Step 3: Check the widths and the line endings**

```bash
tr -d '\r' < CHANGELOG.md | awk 'length > 130 { print NR ": " length }'; echo "wide: exit $?"
file CHANGELOG.md
rg -n "three more rows are added below" CHANGELOG.md; echo "moved: exit $?"
```

Expected: the width check prints no line before `wide: exit 0`; `file` still says `with CRLF line terminators`; `moved: exit 1`.

- [ ] **Step 4: Commit**

```bash
git add CHANGELOG.md
git commit -m "docs(changelog): rewrap and record closeout fixes"
```

### Task 29: Close the Part C register rows

**Files:**
- Modify: `docs/superpowers/registers/2026-10-18-framework-closeout.md` (the Covers line; rows 4, 11, 13 to 21, 26 to 29)
- Modify: `docs/superpowers/registers/2026-10-05-imaging-programme.md` (rows 45, 50)
- Modify: `docs/superpowers/registers/2026-10-08-imaging-step4.md` (rows 6, 7)
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (rows 20 to 23, 34, 35, 41, 42, 44, 47, 50, 51, 55, 56, 59 to 62, 72 to 75, 92, 94 to 96, 102, 113 to 115, 117 to 136, 138, 142, 157)
- Create (git-ignored, not committed): `.superpowers/tmp/plan5-close.sh`, `.superpowers/tmp/plan5-items.tsv`, `.superpowers/tmp/plan5-commits.txt`

**Interfaces:**
- Consumes: every earlier task's `**Triage:**` line and its commit subject (Contracts, Task 29's inputs).
- Produces: nothing

**Items:** 4, 14, 16, 19, 20, 21, 27

**Triage:** none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

First the suites and the warnings are checked (closeout register row 4's acceptance: "each defect red then green; core suite green"). Then the script below reads this plan file (the one file under `docs/superpowers/plans/` whose first line starts `# Closeout plan 5`), takes each task's `**Triage:**` line and its `git commit -m "<subject>"` line, and looks the subject up in `git log --format='%h %s' master..HEAD`. Each item ID is matched to the commit of the task whose Triage line names it, and every item with code must have one before anything is written. It moves the closeout register's per-item record out of the Covers cell (row 21), then writes each row's outcome by appending to its existing note, so plan 2's records and the old rulings stay. Close items carry the triage note's reason as their ruling (spec section 4); out-of-scope items keep their state with a note naming the closeout spec (spec section 1).

- [ ] **Step 1: Run every suite and check for new warnings**

Run in the background (with a Monitor until it exits; it takes several minutes):

```bash
tools/test.sh --project all -c Release --timeout 3600
```

If the LFS corpus is not checked out (`git lfs ls-files` marks its files with `-` rather than `*`), add `--exclude-trait Category=Corpus` and say so in the report (spec section 14, item 2).

Expected: `core: passed`, `win32ui: passed`, `editor: passed`, `exit 0`. Skipped tests are named (Task 6): the reference-machine-only timing tests skip by name with their machine reason, and `AWriteToAFullDevice_ClassifiesAsDiskFull` skips with `this OS has no /dev/full`. If any suite fails, stop and report it.

Then:

```bash
tools/warnings.sh core Imaging/Formats/IoErrors.cs Imaging/Text/TextBackendUnavailableException.cs Imaging/Documents/Document.cs Imaging/Formats/Ingest/TileRasterSink.cs Imaging/Formats/Dfp/Crc32.cs Imaging/Formats/Png/PngEncoder.cs Imaging/Recovery/SessionLock.cs Text/Html/XPath/Expressions/FunctionCallExpression.cs Settings/SettingsStore.cs Imaging/Formats/DocumentManager.Open.cs
tools/warnings.sh win32ui Automation/Types/Coord.cs Imaging/Text/TextLayoutBuilder.cs
git diff -U0 master..HEAD -- src | rg '^@@'
```

Expected: any warning listed points at a line that the `git diff` hunks show this plan did not add or change (a warning the strict level already raised on master). A warning on a line this plan added is new: stop and report it.

- [ ] **Step 2: Write the close-out script**

Create `.superpowers/tmp/plan5-close.sh` with exactly this content (the quoted heredoc delimiter keeps every `$` literal until the script runs):

```bash
mkdir -p .superpowers/tmp
cat > .superpowers/tmp/plan5-close.sh <<'SCRIPT'
#!/usr/bin/env bash
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
PLAN=$(rg -l '^# Closeout plan 5' docs/superpowers/plans)
[ "$(printf '%s\n' "$PLAN" | wc -l)" -eq 1 ] || { echo "expected one plan file, got: $PLAN" >&2; exit 1; }
D=$(date +%F)
SPEC=docs/superpowers/specs/2026-10-18-framework-closeout-design.md
MAP=.superpowers/tmp/plan5-items.tsv
COMMITS=.superpowers/tmp/plan5-commits.txt
CLOSEOUT=docs/superpowers/registers/2026-10-18-framework-closeout.md
IPREG=docs/superpowers/registers/2026-10-05-imaging-programme.md
IS4REG=docs/superpowers/registers/2026-10-08-imaging-step4.md
XPREG=docs/superpowers/registers/2026-10-09-cross-platform.md

# 1. Item ID -> commit of the task whose **Triage:** line names it.
git log --format='%h %s' master..HEAD > "$COMMITS"
: > "$MAP"
items=""
while IFS= read -r line; do
  line=${line%$'\r'}
  case "$line" in
    '### Task '*) items="" ;;
    '**Triage:**'*) items=$(grep -oE '[A-Z][A-Z0-9]*(-[A-Za-z0-9]+)+' <<<"$line" | tr '\n' ' ' || true) ;;
    *'git commit -m "'*)
      subject=${line#*git commit -m \"}
      subject=${subject%%\"*}
      hash=$(awk -v s="$subject" 'substr($0, index($0, " ") + 1) == s { print $1; exit }' "$COMMITS")
      for id in $items; do printf '%s\t%s\n' "$id" "${hash:-MISSING}" >> "$MAP"; done
      ;;
  esac
done < "$PLAN"

# h ID [ID...]: the commits of the tasks naming any of these IDs, comma-separated. Task 25 has two alternative
# commit lines, and the one not taken has no commit, so a subject that is not in the log is skipped here.
h() { awk -F'\t' -v ids=" $* " 'index(ids, " " $1 " ") && $2 != "MISSING" && !seen[$2]++ { out = out (out == "" ? "" : ", ") $2 } END { print out }' "$MAP"; }

# 2. Every Part C item with code must have a commit; stop before writing anything otherwise.
missing=0
for id in XP-59 IS4-6 XP-35-2 XP-21-1 XP-119-m1 XP-157-1 XP-92-1 CR-13 CR-15 CR-17 CR-18 \
  XP-50-3 XP-120-m2 XP-120-m1 XP-128-m2 XP-118-m1 XP-122-m1 XP-122-m2 XP-51-3 XP-34-2 XP-50-2 \
  XP-42 XP-35-1 XP-72 XP-138-1 XP-92-3 XP-55 XP-121-m2 XP-126-m2 XP-129-m1 XP-95-2 XP-95-5 \
  CR-26 CR-28 CR-29 XP-22 XP-135-m1 XP-135-m2; do
  got=$(h "$id")
  [ -n "$got" ] || { echo "no commit for: $id" >&2; missing=1; }
done
[ "$(h CR-26 | tr ',' '\n' | wc -l)" -eq 1 ] || { echo "CR-26 should have exactly one commit, the fix or the pin" >&2; missing=1; }
# Row 27 moves to the follow-on spec's row, which the controller adds; it is found by its item text, not its number.
ICCROW=$(awk -F'|' '{ i = $3; gsub(/^[ \t]+/, "", i) } index(i, "Follow-on spec: export ICC profile embedding") == 1 { r = $2; gsub(/[ \t]/, "", r); print r; exit }' "$CLOSEOUT")
[ -n "$ICCROW" ] || { echo "no closeout row whose item starts 'Follow-on spec: export ICC profile embedding'; ask the controller to add it" >&2; missing=1; }
[ "$(h XP-35-2 | tr ',' '\n' | wc -l)" -eq 2 ] || { echo "XP-35-2 should map to the commits of Tasks 3 and 4" >&2; missing=1; }
[ "$missing" -eq 0 ] || exit 1
# Plan 2's notes already say "left to closeout plan 5", so the guard looks for this plan's own record.
if grep -qF "closeout plan 5 ($PLAN)" "$XPREG"; then echo "the cross-platform register already carries plan 5 closings" >&2; exit 1; fi

# note_of FILE ROW: the row's current note. close FILE ROW STATE TEXT [register args]: appends this plan's record.
note_of() { awk -F'|' -v id="$2" '{ c = $2; gsub(/^[ \t]+|[ \t]+$/, "", c) } c == id { n = $7; gsub(/^[ \t]+|[ \t]+$/, "", n); print n; exit }' "$1"; }
close() {
  local file=$1 row=$2 state=$3 text=$4 old
  shift 4
  old=$(note_of "$file" "$row")
  if [ -n "$old" ] && [ "$old" != "-" ]; then old="$old; "; else old=""; fi
  bash "$REG" set "$file" "$row" "$state" --note "${old}closeout plan 5 ($PLAN), $D: $text" "$@"
}
OUT="out of scope for the framework closeout ($SPEC, section 1): darkfoto work, for a darkfoto session"

# 3. Closeout row 21: the Covers line names only the spec; the per-item record gets its own line.
if grep -q '^\*\*Covers:\*\* docs/superpowers/specs/2026-10-18-framework-closeout-design.md; per-item record ' "$CLOSEOUT"; then
  sed -i 's#^\*\*Covers:\*\* docs/superpowers/specs/2026-10-18-framework-closeout-design.md; per-item record \(.*\)$#**Covers:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md\n**Per-item record:** \1#' "$CLOSEOUT"
fi
bash "$REG" check "$CLOSEOUT"

# 4. The closeout register.
close "$CLOSEOUT" 4 done "Part C closed: defects XP-59 EDQUOT read as disk full ($(h XP-59)), IS4-6 the benchmark runner refuses an unknown flag ($(h IS4-6)), XP-35-2 the typed TextBackendUnavailableException matched by type in the editor ($(h XP-35-2)); fixes XP-21-1 the portable job's timeout ($(h XP-21-1)) and XP-119-m1 tools/test.sh refusing a trailing empty suite ($(h XP-119-m1)); test gaps and tidy as written into each source row of the imaging-programme, imaging-step4 and cross-platform registers; XP-95-1 and XP-95-4 stay deferred on cross-platform row 95 with their blockers" --assigned "$PLAN"
close "$CLOSEOUT" 13 done "fixed: a dispatch that throws takes its job back, so the buffer returns to the pool and the next shown frame is measured ($(h CR-13))" --assigned "$PLAN"
close "$CLOSEOUT" 14 n/a "closed: spec 8 requires the catch-and-drop, no failing measurement has been observed, and a counter or Debug.Fail would have no reader; the next shown frame measures again" --assigned "$PLAN"
close "$CLOSEOUT" 15 done "fixed: the test disposes its pump in a finally block ($(h CR-15))" --assigned "$PLAN"
close "$CLOSEOUT" 16 n/a "closed: production reuses a warm pool the same way, because the pump rents each frame's copy from ArrayPool<byte>.Shared and returns it after the run, and the budget is four times the measured 0.16 ms" --assigned "$PLAN"
close "$CLOSEOUT" 17 done "fixed: a run that disposes its own worker returns without the 2 s join ($(h CR-17))" --assigned "$PLAN"
close "$CLOSEOUT" 18 done "fixed: the test requires a read brand where x86 CPUID exists and the fallback unknown elsewhere, shown red against a forced fallback ($(h CR-18))" --assigned "$PLAN"
close "$CLOSEOUT" 19 n/a "closed: the two HardwareFingerprint.Current() calls serve the one gated test that reads both (FrameAnalysisTimingTests), one CPUID read and one GC memory query, and caching them has no effect a test could observe" --assigned "$PLAN"
close "$CLOSEOUT" 20 n/a "closed as moot: ApplyFrame no longer publishes analysis; PublishAnalysis is the pump's delivery callback, which arrives after the upload" --assigned "$PLAN"
close "$CLOSEOUT" 21 done "fixed in this register's header: the Covers line holds only the spec path and the per-item record has its own line, so register check reads one path and reports no error" --assigned "$PLAN"
if grep -qx 'fix(imaging): align point text about its anchor' <(cut -d' ' -f2- "$COMMITS"); then
  close "$CLOSEOUT" 26 done "fixed: the defect was real, centred and right-aligned point text started about 500,000 and 1,000,000 px from its anchor because point text was laid out in a 1,000,000 px box; point text now gets a zero-width box with wrapping off, so DirectWrite aligns each line about the anchor, pinned by PointText_IsAlignedAboutItsAnchor ($(h CR-26))" --assigned "$PLAN"
else
  close "$CLOSEOUT" 26 n/a "closed, not reproduced: PointText_IsAlignedAboutItsAnchor passed for left, centred and right point text on master, so DirectWrite already places them about the anchor; the test stays as a pin ($(h CR-26))" --assigned "$PLAN"
fi
close "$CLOSEOUT" 27 deferred "moved to closeout row $ICCROW (the follow-on spec for export ICC profile embedding); ruled a defect, not by design, subject to owner confirmation: the engine's requirement FR-COLR-03 and its colour design (darkfoto docs/design/03-color-management.md, Export policy) say every export that can carry ICC embeds the profile, sRGB included, and no framework spec ruled otherwise; the managed JPEG/TIFF spec lists it as an adjacent finding. Not fixed in the closeout because the fix needs a design of its own: the built-in sRGB, Adobe RGB compatible and Display P3 profiles carry no ICC bytes to embed (ColorProfile.IccBytes is empty for built-ins), the backend seam has no field for a profile (IImageCodecBackend.EncodeJpeg, EncodeTiff, MetadataCarry), WIC's encode-side colour-context interop is placeholder slots (IWICColorContext.InitializeFromMemory, IWICBitmapFrameEncode.SetColorContexts), the PNG encoder writes no iCCP, and every export golden would be re-recorded; the next step is that spec" --assigned "closeout register row $ICCROW"
close "$CLOSEOUT" 28 done "fixed: the code path was as suspected, ResolveEmbeddedProfile registered any profile IccProfileReader parses, CMYK and Gray included; an open now applies ProfileCommandRules' rule, so a CMYK or Gray embedded profile leaves the document sRGB, pinned by OpenAsync_AFileTaggedWithANonRgbProfile_OpensAsSRgb ($(h CR-28))" --assigned "$PLAN"
close "$CLOSEOUT" 29 done "fixed: tools/warnings.sh drops a leading src/<project>/ (and ./) from each prefix, so a repository-relative prefix names the same files as a project-relative one, checked on a folder with warnings ($(h CR-29))" --assigned "$PLAN"
close "$CLOSEOUT" 11 open "Part C's share written: imaging-programme rows 45 and 50, imaging-step4 rows 6 and 7, cross-platform rows 20 to 23, 34, 35, 41, 42, 44, 47, 50, 51, 55, 56, 59 to 62, 72 to 75, 92, 94 to 96, 102, 113 to 115, 117 to 136, 138, 142 and 157; the other plans still write theirs"

# 5. The imaging-programme register.
close "$IPREG" 45 n/a "IP-45 closed: D-MA5 rejected encoding on the codec plug-in seam as approach B because no host needs it (YAGNI); the modder encodes through IExportPort.FlattenToRgba8Async and DfpSaveOptions.WriteFlattened"
close "$IPREG" 50 deferred "IP-50-1 and IP-50-2 closed, process notes with no code effect; IP-50-3 closed, a one-off csharpier file lock; IP-50-5 closed, fixed in 9ab66147; IP-50-4 stays, darkfoto's untracked .superpowers/brainstorm and handoff folders are darkfoto's working tree, $OUT"

# 6. The imaging-step4 register.
close "$IS4REG" 6 done "IS4-6 fixed: imaging-bench refuses an argument that starts with -- and is not --force-gate, prints the usage and exits 2, so a mistyped --gate no longer turns gating off silently; the flag names stay, since renaming is cross-repo ($(h IS4-6))"
close "$IS4REG" 7 n/a "IS4-7 closed: Program.Main is a thin wrapper; the harness it calls is covered by BenchmarkHarnessRowsTests and ImagingBenchmarksTests, its argument reading now by HarnessArgumentsTests ($(h IS4-6)), and Main was exercised live"

# 7. The cross-platform register.
close "$XPREG" 20 n/a "XP-20-2 closed: csharpier's reformatting of 78 lines in 16 moved files is the formatter's own output, with no behaviour change; with XP-20-1 closed by closeout plan 2, nothing is left"
close "$XPREG" 21 done "XP-21-1 fixed: the portable job has timeout-minutes and its test step passes --timeout like ci.yml and publish.yml ($(h XP-21-1)); XP-21-2 closed: no actionlint on this machine is a machine tooling fact, not repository work"
close "$XPREG" 22 done "XP-22 fixed: the CHANGELOG CrashDump bullet and every line past 130 columns are rewrapped ($(h XP-22))"
close "$XPREG" 23 n/a "XP-23-1 closed: a process note, the controller re-verified every claim; XP-23-2 closed: a process note"
close "$XPREG" 34 done "XP-34-2 fixed: TileRasterSink rents its band buffer on the first row that needs the copy, so the WIC fast path rents none, pinned by a test ($(h XP-34-2)); XP-34-3 closed: a measurement note, the gated open.jpeg24 row passes"
close "$XPREG" 35 deferred "XP-35-1: _disposed stays, because darkfoto's DocumentSurfacePortsTests reads it by reflection, and a comment now says so ($(h XP-35-1)); XP-35-2 fixed: the engine refuses text editing without a backend with TextBackendUnavailableException, a NotSupportedException, and the editor's TypeToolController and DocumentTextPort match the type, not the message text ($(h XP-35-2)); XP-35-3 stays, darkfoto's WithNativeCodecs() naming is $OUT"
close "$XPREG" 41 n/a "XP-41 closed: masking the low 16 bits is plan contract C3, and no IOException HResult outside the 0x8007 facility lands on 0x20, 0x21, 0x27 or 0x70 in practice"
close "$XPREG" 42 done "XP-42 fixed: the SessionLock // block points to the remarks for Linux and macOS ($(h XP-42))"
close "$XPREG" 44 n/a "XP-44 closed: plan-mandated and pinned by a test; the WIC parity run found no repository file that differs"
close "$XPREG" 47 n/a "XP-47 closed: sink.Begin enforces DocumentLimits (32,768 per axis, 200M pixels) before the arithmetic runs, and PngDecoder.DecodeInterlaced allocates with checked(...)"
close "$XPREG" 50 done "XP-50-1 closed: the bytes depend on the runtime's zlib by nature, as the plan header records; XP-50-2 fixed: WriteChunk computes the CRC over type and data without copying them ($(h XP-50-2)); XP-50-3 fixed: the Bgra16 round trip asserts its size ($(h XP-50-3))"
close "$XPREG" 51 done "XP-51-3 fixed: Difference compares the EXIF orientation and the metadata blocks WIC can read; what WIC reads from a PNG's eXIf and XMP is recorded in the comment on PngWicParityTests.Difference ($(h XP-51-3))"
close "$XPREG" 55 done "XP-55 fixed: the test is named for what it tests, a lossless file decoded through WIC ($(h XP-55))"
close "$XPREG" 56 n/a "XP-56 closed: every project is strict now; rows 91 and 106 record 0 non-sample warnings and the 13 AOT warnings removed"
close "$XPREG" 59 done "XP-59 fixed: IoErrors.Classify reads EDQUOT (122 on Linux, 69 on macOS and the BSDs) as disk full, pinned in IoErrorsTests ($(h XP-59))"
close "$XPREG" 60 n/a "XP-60 closed: the core job passed on macos-latest in run 38390384240 (row 37)"
close "$XPREG" 61 n/a "XP-61 closed: ruled YAGNI on 2026-10-13, no consumer needs PNG eXIf carried into a JPEG or TIFF export"
close "$XPREG" 62 n/a "XP-62-1 and XP-62-2 closed: process notes with no code effect"
close "$XPREG" 72 done "XP-72 fixed: EvaluateNot returns bool like EvaluateBoolean ($(h XP-72))"
close "$XPREG" 73 n/a "XP-73 closed: a recorded tooling gotcha with a known workaround (csharpier --ignore-path with an empty file)"
close "$XPREG" 74 n/a "XP-74 closed: a process note"
close "$XPREG" 75 n/a "XP-75 closed as ruled: owner ruling 2026-10-10, the xUnit1051 suppression stays because the tests are short ($SPEC, section 1)"
close "$XPREG" 92 done "XP-92-1 fixed: Coord.ToString writes its fraction and reverse forms in the invariant culture, pinned under de-DE ($(h XP-92-1)); XP-92-3 fixed: the tests carry the current type names ($(h XP-92-3)); XP-92-7 closed: RegistryHelperCultureTests needs no Collection, since TestCulture.RunUnderGerman sets only the current thread's culture and the test uses a fresh GUID registry key"
close "$XPREG" 94 n/a "XP-94 closed: self-healed, tests/assets/verification/tolerances.json is on origin/master (a4b1e1f2)"
close "$XPREG" 95 deferred "XP-95-2 fixed: PortableAttribute and its uses are deleted, since its claim about the portable job was no longer true ($(h XP-95-2)); XP-95-5 fixed: the editor tests read TestRecoveryRoot.Variable directly ($(h XP-95-5)); XP-95-3 closed: Win32UI has no other architecture-test folder to move WindowsImagingAssemblyTests next to; XP-95-1 deferred: Darkraise.Imaging.Testing.RectI is public and darkfoto's dfverify uses it through ImageCompareResult, so the rename needs a darkfoto change in the same step ($SPEC, section 1); XP-95-4 deferred: the two .dcp files are Adobe's profile, whose redistribution terms are unconfirmed (corpus/dcp/README.md), and moving them from LFS into ordinary git history would block the replacement the README requires without a history rewrite; the blocker is the owner confirming the terms or supplying a redistributable profile"
close "$XPREG" 96 deferred "$OUT"
close "$XPREG" 102 deferred "$OUT"
close "$XPREG" 113 n/a "XP-113-m1 and XP-113-d2 closed, fixed by row 83 (32cb77e, 58b4689); XP-113-d1 closed: a one-off cleanup of stale output"
close "$XPREG" 114 n/a "XP-114-m1 closed: QuestBytes is a test-only MemoryStream helper, nothing leaks; XP-114-d1 closed: fixed in Task 3"
close "$XPREG" 115 n/a "XP-115-m1 closed: fixed by row 83"
close "$XPREG" 117 n/a "XP-117-m1 closed: PngRowConverter is internal, every caller passes a header width of at least 1, and its loops do nothing for a negative width; XP-117-d1 closed: a process note"
close "$XPREG" 118 done "XP-118-m1 fixed: the after-dispose fact covers Rasterize ($(h XP-118-m1)); XP-118-m3 closed: row 106 moved the samples to RunAot; XP-118-d1 closed: a process note"
close "$XPREG" 119 done "XP-119-m1 fixed: tools/test.sh refuses a trailing empty suite name as it refuses one inside the list ($(h XP-119-m1)); XP-119-d1 closed: restored in the fix round"
close "$XPREG" 120 done "XP-120-m1 fixed: a complete zlib stream with a wrong Adler-32 over intact data is no profile, pinned by a test whose commit body records which layer rejects it ($(h XP-120-m1)); XP-120-m2 fixed: the PNG and DIB encoder refusal tests assert ParamName ($(h XP-120-m2)); XP-120-p1 closed: the LFS corpus holds no PNG, so the parity walk covers every PNG in the repository"
close "$XPREG" 121 done "XP-121-m2 fixed: Wic.ContainerFormatJpeg is no longer fully qualified ($(h XP-121-m2)); XP-121-m1 and XP-121-p1 closed: process notes; XP-121-p2 closed: the filter text matches the real namespace"
close "$XPREG" 122 done "XP-122-m1 fixed: the self-dispose test asserts the body did not fail ($(h XP-122-m1)); XP-122-m2 closed: ExitScript_AfterDispose_DoesNotThrow_AndStillReportsTheExit went red against two deliberate faults, both reverted, recorded in the body of $(h XP-122-m2); XP-122-m3a, XP-122-m3b, XP-122-m3c and XP-122-d1 closed: fixed by rows 107 and 108; XP-122-d2 closed: the Thread is justified, because xUnit1031 is an error"
close "$XPREG" 123 n/a "XP-123-m1 closed: a process note"
close "$XPREG" 124 n/a "XP-124-p1 closed: a process note, the wave check built the tree"
close "$XPREG" 125 n/a "XP-125-m1, XP-125-p1 and XP-125-p2 closed: process notes, the sweep's Task 28 suite run repeated the PNG bytes and the ruling found no orphan; XP-125-m2 closed: whitespace only; XP-125-d1 closed: a duplicate of XP-51-3"
close "$XPREG" 126 done "XP-126-m2 fixed: TextBackendThreadingTests names Primitives.RectI through a using alias ($(h XP-126-m2)); XP-126-m1, XP-126-p1, XP-126-d1 and XP-126-d2 closed: process notes and a confirmation"
close "$XPREG" 127 n/a "XP-127-m1 and XP-127-p1 closed: process notes, the target gates only on the reference machine; XP-127-m2 closed: whitespace only; XP-127-m3 closed: LastEstimateBytes is { get; private set; }, read only by BenchmarkHarnessRowsTests; XP-127-p2 closed: settled by the ruling"
close "$XPREG" 128 done "XP-128-m2 fixed: the preview test checks every pixel outside the painted corner ($(h XP-128-m2)); XP-128-m1 closed: an exact-equality assertion on the 16-bit export cannot pass vacuously; XP-128-p1 closed: confirmed against TestDocs.TwoLayerRgb8; XP-128-p2 closed: a process note"
close "$XPREG" 129 done "XP-129-m1 fixed: AssertRect sits with the other helpers ($(h XP-129-m1)); XP-129-m2 closed: a harmless strengthening; XP-129-p1 closed: a process note; XP-129-d1 closed: handled by comparing at precision 9"
close "$XPREG" 130 n/a "XP-130-m1 and XP-130-p2 closed: fixed by row 110; XP-130-m2 and XP-130-p1 closed: process notes; XP-130-d1 closed: fixed by row 106"
close "$XPREG" 131 n/a "XP-131-m1 closed: brief-mandated, mirrors the sibling rows; XP-131-m2 closed: benchmark-only, the engine's DisposeAsync releases the document; XP-131-m3 closed: a process note; XP-131-p1 closed: the ruling found no gap; XP-131-p2 closed: a one-line JSON change if wrong"
close "$XPREG" 132 n/a "XP-132-m1 closed: a process note; XP-132-p1 closed: the workflows have run since"
close "$XPREG" 133 n/a "XP-133-m1 and XP-133-m2 closed: process notes"
close "$XPREG" 134 n/a "XP-134-m1 closed: a process note (darkfoto task); XP-134-m2 closed: the controller found no leftover process; XP-134-p1 closed: the ruling found no gap"
close "$XPREG" 135 done "XP-135-m1 fixed: no CHANGELOG line runs past 130 columns; XP-135-m2 fixed: the benchmark rows bullet sits under the benchmark harness bullet ($(h XP-135-m1 XP-135-m2)); XP-135-m3 and XP-135-p1 closed: process notes, the sweep's Task 28 re-checked them"
close "$XPREG" 136 n/a "XP-136-m1 closed: row 111 is done (spec 7)"
close "$XPREG" 138 done "XP-138-1 fixed: the ResolvedPath summary says reading it loads the store ($(h XP-138-1)); XP-138-2 closed: _resolvedPath is written before _document is published and .NET gives reference stores release semantics, ARM64 included, so a Volatile.Read would document the intent but fixes nothing observed"
close "$XPREG" 142 n/a "XP-142 closed as ruled: owner ruling 2026-10-13, stop after the speed fix ($SPEC, section 1)"
close "$XPREG" 157 done "XP-157-1 fixed: tools/test.sh names each skipped test with its reason, and the parked attach-and-remove test runs again as a weak-reference check ($(h XP-157-1))"
echo "plan 5 close-out written"
SCRIPT
bash -n .superpowers/tmp/plan5-close.sh && echo SYNTAX-OK
```

Expected: `SYNTAX-OK`.

- [ ] **Step 3: Run it**

```bash
bash .superpowers/tmp/plan5-close.sh
```

Expected: the closeout register's check prints `register: 0 errors` (the Covers fix), and the last line is `plan 5 close-out written`. If it stops with `no commit for: <ID>`, read `.superpowers/tmp/plan5-items.tsv` and the plan: either the task naming that ID has a different commit subject in the log than its `git commit -m` line (find the real commit with `git log --format='%h %s' master..HEAD`, report it, and stop), or no task names it (report BLOCKED with the ID). If it stops after it began writing (any other error), run `git checkout -- docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-05-imaging-programme.md docs/superpowers/registers/2026-10-08-imaging-step4.md docs/superpowers/registers/2026-10-09-cross-platform.md` before running it again.

- [ ] **Step 4: Verify**

```bash
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
rg -n 'MISSING' docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-05-imaging-programme.md docs/superpowers/registers/2026-10-08-imaging-step4.md docs/superpowers/registers/2026-10-09-cross-platform.md
for r in 2026-10-18-framework-closeout 2026-10-05-imaging-programme 2026-10-08-imaging-step4 2026-10-09-cross-platform; do bash "$REG" check "docs/superpowers/registers/$r.md"; done
rg -n '^\*\*(Covers|Per-item record):\*\*' docs/superpowers/registers/2026-10-18-framework-closeout.md
rg -n '^\| (4|11|1[3-9]|2[01]|2[6-9]) \|' docs/superpowers/registers/2026-10-18-framework-closeout.md
rg -cF 'closeout plan 5 (docs/superpowers/plans/2026-10-19-closeout-engine-core.md)' docs/superpowers/registers/2026-10-09-cross-platform.md
```

Expected:
- the `MISSING` search prints nothing; each of the four checks prints `register: 0 errors`;
- the closeout register has `**Covers:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md` and, on the next line, `**Per-item record:** docs/superpowers/notes/2026-10-18-framework-closeout-triage.md`;
- closeout rows 4, 13, 15, 17, 18, 21, 28 and 29 read `done`, rows 14, 16, 19 and 20 read `n/a`, row 26 reads `done` if Task 25 found the defect and `n/a` otherwise, each with Assigned set to the plan path; row 27 reads `deferred`, Assigned `closeout register row <N>` (the follow-on spec row) and a ruling marked subject to owner confirmation; row 11 reads `open` and its note ends with Part C's share;
- the cross-platform count is 53 (one line per row the script closed there); rows 35, 95, 96 and 102 still read `deferred`, and rows 20, 34, 92, 118, 136 and 157 keep plan 2's record before the plan 5 one.

- [ ] **Step 5: Commit**

```bash
git add -f docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-05-imaging-programme.md docs/superpowers/registers/2026-10-08-imaging-step4.md docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(registers): close closeout plan 5 rows"
```
